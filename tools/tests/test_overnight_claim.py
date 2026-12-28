"""手の空いたワーカーが、ほかの終わりを待たずに次の issue を取る（issue #3408）。

tools/overnight-agent.sh を偽の gh / claude で実際に起動する（GitHub にも claude にも触らない）。
issues.tsv を書き換えて「作業中に issue が増える」ようすを作る。hold-N があれば、その issue の claude は消すまで終わらない。
"""
import os
import signal
import time
import unittest

import test_overnight_stop as base

alive, script = base.alive, base.script

GH = r'''#!/bin/bash
echo "gh $*" >> "$FAKE/calls.log"
case "$1 $2" in
  "issue list") case "$*" in *"--limit 1000"*)
      [ -f "$FAKE/GHFAIL" ] && exit 1
      cat "$FAKE/issues.tsv" ;; esac ;;
  "issue view") case "$*" in *"--json state"*) echo OPEN ;; esac ;;
  *) ;;
esac
'''

CLAUDE = r'''#!/bin/bash
n="$(basename "$PWD")"; n="${n#issue-}"
echo "$n" >> "$FAKE/starts.log"
echo "work $n" > work.txt
while [ -f "$FAKE/hold-$n" ]; do sleep 0.3; done
exit 0
'''

# 見直しの待ち（sleep 2）の PID を記録してから本物へ引き継ぐ
SLEEP = r'''#!/bin/bash
[ "$1" = "2" ] && echo "$$" >> "$FAKE/sleep.pids"
exec /bin/sleep "$@"
'''


class ClaimTests(unittest.TestCase):
    setUp_base = base.StopTests.setUp
    start = base.StopTests.start
    path = base.StopTests.path
    read = base.StopTests.read
    wait_for = base.StopTests.wait_for
    summary = base.StopTests.summary

    def setUp(self):
        self.setUp_base()
        home_bin = os.path.join(self.tmp, "home", ".local", "bin")
        script(os.path.join(home_bin, "gh"), GH)
        script(os.path.join(home_bin, "sleep"), SLEEP)
        script(os.path.join(self.fake, "claude"), CLAUDE)
        self.env.update(REWATCH_INTERVAL="3")
        self.run_pid = None

    def claude_pids(self):
        return []

    def issues(self, *rows):
        """rows=(番号, unity か)。area:unity なら 1。"""
        with open(os.path.join(self.fake, "issues.tsv"), "w") as f:
            for n, u in rows:
                f.write(f"{n}\tissue {n}\t{u}\n")

    def hold(self, *ns):
        for n in ns:
            open(os.path.join(self.fake, f"hold-{n}"), "w").close()

    def release(self, *ns):
        for n in ns:
            os.remove(os.path.join(self.fake, f"hold-{n}"))

    def starts(self):
        try:
            with open(os.path.join(self.fake, "starts.log")) as f:
                return f.read().split()
        except FileNotFoundError:
            return []

    def go(self, **env):
        r = self.start(**env)
        self.assertEqual(r.returncode, 0, r.stderr)
        self.wait_for("本体の記録", lambda: self.read("current.pid").strip() != "")
        main = int(self.read("current.pid"))
        self.run_pid = main
        self.addCleanup(lambda: alive(main) and os.kill(main, signal.SIGKILL))
        return main

    def finish(self, main):
        self.wait_for("本体の終了", lambda: not alive(main), 60)

    def test_idle_engine_worker_takes_a_new_issue_without_waiting_for_the_screen_side(self):
        self.issues((10, 1), (1, 0))
        self.hold(10)
        main = self.go()
        self.wait_for("10 と 1 の着手", lambda: set(self.starts()) >= {"10", "1"})
        self.issues((10, 1), (1, 0), (2, 0))   # 画面側が作業中に engine の issue が増える
        self.wait_for("2 の着手（10 はまだ作業中）", lambda: "2" in self.starts())
        self.assertTrue(os.path.exists(os.path.join(self.fake, "hold-10")))
        self.release(10)
        self.finish(main)
        self.assertEqual(sorted(self.starts()), ["1", "10", "2"])

    def test_engine_worker_does_not_take_the_screen_side(self):
        self.issues((10, 1), (11, 1), (1, 0))
        self.hold(10)
        main = self.go()
        self.wait_for("10 と 1 の着手", lambda: set(self.starts()) >= {"10", "1"})
        time.sleep(8)   # engine 側は手が空いて、見直しを何度かする
        self.assertNotIn("11", self.starts(), "engine 側が画面側の issue を取った")
        self.release(10)
        self.finish(main)
        self.assertEqual(sorted(self.starts()), ["1", "10", "11"])

    def test_assigned_and_started_issues_are_not_taken_twice(self):
        # 3本: worker 0 は画面側、1 と 2 が engine 側。3 は worker 1 の割当（まだ着手前）。
        self.issues((10, 1), (1, 0), (2, 0), (3, 0), (4, 0))   # 1,3 → worker 1 / 2,4 → worker 2
        self.hold(10, 1, 4)
        main = self.go(ISSUE_WORKERS="3")
        self.wait_for("2 の着手", lambda: "2" in self.starts())
        time.sleep(6)
        # worker 2 は 2 を終え、4（自分の割当・hold）に進んでいる。worker 1 の 3 は、1 が終わるまで誰も取らない
        self.assertNotIn("3", self.starts())
        # 新着を同時に取り直しても、二重に着手しない
        self.release(4)
        self.issues((10, 1), (1, 0), (2, 0), (3, 0), (4, 0), (5, 0), (6, 0))
        self.wait_for("5 と 6 の着手", lambda: {"5", "6"} <= set(self.starts()))
        self.release(1, 10)
        self.finish(main)
        s = self.starts()
        self.assertEqual(sorted(s), sorted(set(s)), f"二重に着手した: {s}")
        self.assertEqual(sorted(s), ["1", "10", "2", "3", "4", "5", "6"])

    def test_kill_during_the_rewatch_wait_leaves_no_sleep(self):
        self.issues((10, 1), (1, 0))
        self.hold(10)
        main = self.go(REWATCH_INTERVAL="600")
        self.wait_for("見直しの待ち", lambda: os.path.exists(os.path.join(self.fake, "sleep.pids")), 40)
        os.kill(main, signal.SIGTERM)
        self.wait_for("本体の終了", lambda: not alive(main))
        with open(os.path.join(self.fake, "sleep.pids")) as f:
            pids = [int(p) for p in f.read().split()]
        time.sleep(1)
        for p in pids:
            self.assertFalse(alive(p), f"sleep {p} が残っている")

    def test_stop_ends_the_wait_and_the_run(self):
        self.issues((10, 1), (1, 0))
        self.hold(10)
        main = self.go(REWATCH_INTERVAL="600")
        self.wait_for("見直しの待ち", lambda: os.path.exists(os.path.join(self.fake, "sleep.pids")), 40)
        open(self.path("STOP"), "w").close()
        time.sleep(4)   # 待っている engine 側は STOP を見て抜ける。画面側はいまの issue を続ける
        self.release(10)
        self.finish(main)
        self.assertEqual(sorted(self.starts()), ["1", "10"])

    def test_max_issues_stops_the_refetch(self):
        self.issues((10, 1), (1, 0))
        self.hold(10)
        main = self.go(MAX_ISSUES="2")
        self.wait_for("10 と 1 の着手", lambda: set(self.starts()) >= {"10", "1"})
        self.issues((10, 1), (1, 0), (2, 0), (3, 0))
        time.sleep(6)
        self.assertEqual(sorted(self.starts()), ["1", "10"], "上限を超えて着手した")
        self.release(10)
        self.finish(main)
        self.assertEqual(sorted(self.starts()), ["1", "10"])
        self.assertIn("MAX_ISSUES", self.summary())

    def test_everyone_idle_and_nothing_new_ends(self):
        self.issues((1, 0), (2, 0))
        main = self.go()
        self.finish(main)
        self.assertEqual(sorted(self.starts()), ["1", "2"])

    def test_failed_fetch_is_not_taken_for_no_new_issues(self):
        self.issues((10, 1), (1, 0))
        self.hold(10)
        main = self.go()
        self.wait_for("10 と 1 の着手", lambda: set(self.starts()) >= {"10", "1"})
        open(os.path.join(self.fake, "GHFAIL"), "w").close()
        self.issues((10, 1), (1, 0), (2, 0))
        time.sleep(5)   # 取得に失敗している間は何も取らず、終わりもしない
        self.assertNotIn("2", self.starts())
        self.assertTrue(alive(main))
        os.remove(os.path.join(self.fake, "GHFAIL"))
        self.wait_for("2 の着手", lambda: "2" in self.starts(), 40)
        self.release(10)
        self.finish(main)


if __name__ == "__main__":
    unittest.main()
