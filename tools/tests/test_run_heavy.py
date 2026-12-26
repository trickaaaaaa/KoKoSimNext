"""tools/run-heavy.sh・run-fast-tests.sh の試験。偽の dotnet で、渡す絞り込みと、同時に1本だけの約束を確かめる（issue #2383・#2712）。"""
import os
import re
import shutil
import subprocess
import tempfile
import unittest

TOOLS = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))


def selects(expression, name):
    """絞り込みの式がその名前のテストを選ぶか（名前の部分一致だけ。Category は全部通す）。"""
    e = re.sub(r"FullyQualifiedName(!?)~([\w.]+)", lambda m: repr((m.group(2) in name) != bool(m.group(1))), expression)
    e = re.sub(r"Category!=\w+", "True", e)
    return eval(e.replace("&", " and ").replace("|", " or "), {"__builtins__": {}})


class RunHeavyTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.tmp, True)
        self.lock = os.path.join(self.tmp, "lock")
        fake = os.path.join(self.tmp, "dotnet")
        with open(fake, "w") as f:
            f.write('#!/bin/bash\nprintf "%s\\n" "$@"\nexit ${FAKE_RC:-0}\n')
        os.chmod(fake, 0o755)
        self.env = dict(os.environ, DOTNET=fake, TEST_LOCK_DIR=self.lock, TEST_LOCK_WAIT="0")

    def run_heavy(self, *args, **env):
        return self.run_tool("run-heavy.sh", *args, **env)

    def run_tool(self, script, *args, **env):
        r = subprocess.run(["bash", os.path.join(TOOLS, script), *args], env=dict(self.env, **env), capture_output=True, text=True, timeout=30)
        lines = r.stdout.splitlines()
        return r.returncode, lines[lines.index("--filter") + 1] if "--filter" in lines else None

    def test_everything_or_only_the_named_classes(self):
        self.assertEqual(self.run_heavy(), (0, "Category=Heavy"))
        self.assertEqual(self.run_heavy("AbilityLadderTests"), (0, "Category=Heavy&(FullyQualifiedName~AbilityLadderTests)"))
        self.assertEqual(self.run_heavy("A.B", "C"), (0, "Category=Heavy&(FullyQualifiedName~A.B|FullyQualifiedName~C)"))

    def test_the_exit_code_of_the_tests_is_kept_and_the_lock_released(self):
        self.assertEqual(self.run_heavy(FAKE_RC="1")[0], 1)
        self.assertFalse(os.path.exists(self.lock))

    def test_a_filter_expression_is_refused(self):
        self.assertEqual(self.run_heavy("Category!=Heavy"), (2, None))
        self.assertFalse(os.path.exists(self.lock))

    def test_only_one_runs_at_a_time(self):
        os.makedirs(self.lock)
        with open(os.path.join(self.lock, "owner"), "w") as f:
            f.write(str(os.getpid()))   # 生きている持ち主
        self.assertEqual(self.run_heavy(), (75, None))
        self.assertEqual(self.run_tool("run-fast-tests.sh", "1"), (75, None), "日常のテストも同じ順番を待つ")

    def held_lock(self, owner=None, started=None, age=0):
        os.makedirs(self.lock)
        for name, body in (("owner", owner), ("started", started)):
            if body is not None:
                with open(os.path.join(self.lock, name), "w") as f:
                    f.write(body)
        if age:
            t = os.path.getmtime(self.lock) - age
            os.utime(self.lock, (t, t))

    def test_a_lock_without_an_owner_is_released_after_the_grace_period(self):
        self.held_lock(age=60)
        self.assertEqual(self.run_heavy()[0], 0)
        self.assertFalse(os.path.exists(self.lock))

    def test_a_fresh_lock_without_an_owner_is_waited_for(self):
        self.held_lock()   # 作った直後＝番号を書く前かもしれない
        self.assertEqual(self.run_heavy(), (75, None))
        self.assertTrue(os.path.exists(self.lock))

    def test_a_reused_pid_with_another_start_time_is_released(self):
        self.held_lock(owner=str(os.getpid()), started="Thu Jan  1 00:00:00 1970")
        self.assertEqual(self.run_heavy()[0], 0)

    def test_a_live_owner_with_the_same_start_time_keeps_the_lock(self):
        started = subprocess.run(["ps", "-o", "lstart=", "-p", str(os.getpid())], capture_output=True, text=True).stdout.rstrip("\n")
        self.held_lock(owner=str(os.getpid()), started=started)
        self.assertEqual(self.run_heavy(), (75, None))

    def test_a_lock_taken_over_by_someone_else_is_not_removed_at_the_end(self):
        thief = os.path.join(os.path.dirname(self.lock), "thief")   # 走っている間に、別の人が取り直した状態を作る
        with open(thief, "w") as f:
            f.write(f"#!/bin/sh\necho 1 > '{self.lock}/owner'\n")
        os.chmod(thief, 0o755)
        self.run_heavy(DOTNET=thief)
        self.assertTrue(os.path.isdir(self.lock))

    def test_a_dead_owner_is_released(self):
        p = subprocess.Popen(["true"])
        p.wait()
        self.held_lock(owner=str(p.pid))
        self.assertEqual(self.run_heavy()[0], 0)
        self.assertFalse(os.path.exists(self.lock))

    def test_the_two_halves_make_the_whole_daily_loop(self):
        daily = "Category!=Heavy&Category!=Perf"
        self.assertEqual(self.run_tool("run-fast-tests.sh"), (0, daily))
        halves = [self.run_tool("run-fast-tests.sh", n)[1] for n in ("1", "2")]
        for f in halves:
            self.assertTrue(f.startswith(daily + "&"))
        for name in ("Match.Game.X", "Match.Timeline.X", "Match.TimelineLike.X", "Match.X", "Nation.X", "Balance.MatchupGrid.X", "MatchX.Y"):
            hits = [selects(f, "KokoSim.Engine.Tests." + name) for f in halves]
            self.assertEqual(sorted(hits), [False, True], f"{name} は前半と後半のちょうど一方に入る")
        self.assertEqual(self.run_tool("run-fast-tests.sh", "3"), (2, None))

    def test_another_checkout_can_be_tested(self):
        other = os.path.join(self.tmp, "other")
        os.makedirs(os.path.join(other, "engine"))
        with open(os.path.join(self.tmp, "dotnet"), "w") as f:
            f.write("#!/bin/bash\npwd > \"$OUT\"\n")
        out = os.path.join(self.tmp, "pwd.txt")
        self.run_tool("run-fast-tests.sh", TEST_ROOT=other, OUT=out)
        with open(out) as f:
            self.assertEqual(os.path.realpath(f.read().strip()), os.path.realpath(other))

    def run_timing(self, fake_body=None, **env):
        """test-timing.sh を回す。fake_body があれば偽の dotnet をそれに差し替える。"""
        if fake_body is not None:
            with open(os.path.join(self.tmp, "dotnet"), "w") as f:
                f.write(fake_body)
        return subprocess.run(["bash", os.path.join(TOOLS, "test-timing.sh")], env=dict(self.env, **env), capture_output=True, text=True, timeout=30)

    def test_timing_waits_for_the_lock(self):
        os.makedirs(self.lock)
        with open(os.path.join(self.lock, "owner"), "w") as f:
            f.write(str(os.getpid()))
        self.assertEqual(self.run_timing().returncode, 75)

    def test_timing_shows_the_output_when_the_build_fails(self):
        r = self.run_timing('#!/bin/bash\necho "error CS1002: ; expected"\nexit 1\n')
        self.assertEqual(r.returncode, 1)
        self.assertIn("error CS1002", r.stderr)
        self.assertFalse(os.path.exists(self.lock))

    def test_timing_sums_up_a_red_run_and_passes_the_logger_through(self):
        fake = (
            '#!/bin/bash\n'
            'while [ $# -gt 0 ]; do [ "$1" = --results-directory ] && d="$2"; shift; done\n'
            'cat > "$d/timing.trx" <<X\n'
            '<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010"><Results>'
            '<UnitTestResult testId="1" testName="A.t" duration="00:00:01.5"/></Results>'
            '<TestDefinitions><UnitTest id="1"><TestMethod className="N.A"/></UnitTest></TestDefinitions></TestRun>\n'
            'X\nexit 1\n'
        )
        r = self.run_timing(fake)
        self.assertEqual(r.returncode, 0, r.stderr)
        self.assertIn("A", r.stdout)


if __name__ == "__main__":
    unittest.main()
