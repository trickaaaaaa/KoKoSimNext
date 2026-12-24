"""tools/overnight-agent.sh を偽の gh / claude で実際に起動し、止め方と作業の残し方を確かめる（issue #2707・#2708）。

GitHub にも claude にも触らない。リポジトリも一時フォルダの中に作る。
"""
import os
import shutil
import signal
import subprocess
import tempfile
import time
import unittest

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
FILES = ("overnight-agent.sh", "overnight-lib.sh", "needs-heavy.sh", "prune-worktrees.sh", "run-fast-tests.sh", "test-lock.sh",
         "overnight-prompt.template.md", "overnight-review-prompt.template.md")

GH = r'''#!/bin/bash
echo "gh $*" >> "$FAKE/calls.log"
case "$1 $2" in
  "issue list") case "$*" in *"--limit 1000"*) printf '1\tfirst\t0\n2\tsecond\t0\n' ;; esac ;;   # 処理対象の一覧だけ
  "issue view") case "$*" in *"--json state"*) echo OPEN ;; esac ;;
  *) ;;
esac
'''

# 作業を書きかけたまま長く動く claude。孫（sleep）も持つ。QUICK があればすぐ終わる
CLAUDE = r'''#!/bin/bash
printf '%s\n' "$*" > "$FAKE/prompt-$(basename "$PWD").txt"
echo "half done $(basename "$PWD")" > work.txt   # issue ごとに違う中身（同じだと同一のコミットになる）
[ -f "$FAKE/QUICK" ] && exit 0
sleep 600 &
echo "$$ $!" >> "$FAKE/claude.pids"
wait
'''


def git(cwd, *args):
    return subprocess.run(("git",) + args, cwd=cwd, check=True, capture_output=True, text=True).stdout.strip()


def alive(pid):
    r = subprocess.run(["ps", "-p", str(pid), "-o", "stat="], capture_output=True, text=True)
    return r.returncode == 0 and not r.stdout.strip().startswith("Z")


def script(path, text):
    with open(path, "w") as f:
        f.write(text)
    os.chmod(path, 0o755)


class StopTests(unittest.TestCase):
    def setUp(self):
        self.tmp = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.tmp, True)
        self.origin, self.repo = os.path.join(self.tmp, "origin.git"), os.path.join(self.tmp, "repo")
        self.fake = os.path.join(self.tmp, "fake")
        home_bin = os.path.join(self.tmp, "home", ".local", "bin")   # 本体は $HOME/.local/bin を PATH の先頭に足す
        os.makedirs(self.fake)
        os.makedirs(home_bin)
        script(os.path.join(home_bin, "gh"), GH)
        script(os.path.join(self.fake, "claude"), CLAUDE)
        script(os.path.join(self.fake, "dotnet"), "#!/bin/bash\nexit 0\n")
        subprocess.run(["git", "init", "-q", "--bare", "-b", "main", self.origin], check=True)
        subprocess.run(["git", "clone", "-q", self.origin, self.repo], check=True, capture_output=True)
        git(self.repo, "config", "user.email", "t@example.com")
        git(self.repo, "config", "user.name", "t")
        os.makedirs(os.path.join(self.repo, "tools"))
        for f in FILES:
            shutil.copy(os.path.join(ROOT, "tools", f), os.path.join(self.repo, "tools", f))
        script(os.path.join(self.repo, "tools", "owner-issue-text.py"), "print('本文')\n")
        with open(os.path.join(self.repo, ".gitignore"), "w") as f:
            f.write("out/\n")
        git(self.repo, "add", "-A")
        git(self.repo, "commit", "-q", "-m", "first")
        git(self.repo, "push", "-q", "origin", "HEAD:main")
        self.env = dict(os.environ, HOME=os.path.join(self.tmp, "home"), FAKE=self.fake, ISSUE_WORKERS="2",
                        CLAUDE_BIN=os.path.join(self.fake, "claude"), DOTNET=os.path.join(self.fake, "dotnet"),
                        GIT_AUTHOR_NAME="t", GIT_AUTHOR_EMAIL="t@example.com",
                        GIT_COMMITTER_NAME="t", GIT_COMMITTER_EMAIL="t@example.com")
        for k in ("OVERNIGHT_DETACHED", "OVERNIGHT_CAFFEINATED", "FOREGROUND", "DRY_RUN"):
            self.env.pop(k, None)

    def start(self, **env):
        return subprocess.run(["bash", "tools/overnight-agent.sh"], cwd=self.repo, env=dict(self.env, **env),
                              capture_output=True, text=True, timeout=30)

    def path(self, *p):
        return os.path.join(self.repo, "out", "overnight", *p)

    def read(self, *p):
        try:
            with open(self.path(*p)) as f:
                return f.read()
        except FileNotFoundError:
            return ""

    def wait_for(self, what, cond, seconds=40):
        end = time.time() + seconds
        while time.time() < end:
            if cond():
                return
            time.sleep(0.2)
        self.fail(f"{what} を待ったが起きない\n--- current.log ---\n{self.read('current.log')}")

    def claude_pids(self):
        try:
            with open(os.path.join(self.fake, "claude.pids")) as f:
                return [int(p) for line in f for p in line.split()]
        except FileNotFoundError:
            return []

    def worktree(self, n):
        return os.path.join(self.tmp, "repo-worktrees", f"issue-{n}")

    def summary(self):
        runs = sorted(d for d in os.listdir(self.path()) if d[0].isdigit())
        return self.read(runs[-1], "SUMMARY.md")

    def test_kill_stops_everything_and_the_next_run_continues(self):
        r = self.start()
        self.assertEqual(r.returncode, 0, r.stderr)
        self.wait_for("2本の claude", lambda: len(self.claude_pids()) == 4)
        main = int(self.read("current.pid"))
        workers = [int(p) for p in self.read("current.workers").split()]
        self.addCleanup(lambda: [os.kill(p, signal.SIGKILL) for p in [main] + workers + self.claude_pids() if alive(p)])
        self.assertEqual(len(workers), 3)   # ワーカー2本とマージ係

        # 動いている間の二重起動は断られる（ワーカーだけが残っている場合も）
        again = self.start()
        self.assertEqual(again.returncode, 1)
        self.assertIn("まだ動いています", again.stderr)
        self.assertEqual(int(self.read("current.pid")), main, "断られた起動が記録を上書きした")

        os.kill(main, signal.SIGTERM)   # 案内どおりの止め方
        self.wait_for("本体の終了", lambda: not alive(main))
        for p in workers + self.claude_pids():
            self.assertFalse(alive(p), f"PID {p} が残っている")
        with open(os.path.join(self.fake, "calls.log")) as f:
            self.assertNotIn("pr merge", f.read())
        for n in (1, 2):   # 書きかけの作業は残る
            self.assertTrue(os.path.exists(os.path.join(self.worktree(n), "work.txt")))
            self.assertEqual(git(self.worktree(n), "status", "--porcelain"), "")
            self.assertIn("stopped by request", git(self.worktree(n), "log", "-1", "--format=%s"))
            self.assertIn(self.worktree(n), self.summary())
        self.assertIn("停止の指示を受けた", self.summary())

        # 次のランは、残った作業を退避してから続きを始める
        open(os.path.join(self.fake, "QUICK"), "w").close()
        self.assertEqual(self.start().returncode, 0)
        # 起動の直後は、記録を空にしてから書き直すまでの隙間がある
        self.wait_for("2回目の本体の記録", lambda: self.read("current.pid").strip() not in ("", str(main)))
        second = int(self.read("current.pid"))
        self.wait_for("2回目の終了", lambda: not alive(second))
        prev = [b for b in git(self.origin, "branch", "--format=%(refname:short)").split() if "-prev-" in b]
        self.assertEqual(sorted(b.split("-prev-")[0] for b in prev), ["issue/1-agent", "issue/2-agent"], self.summary())
        for b in prev:
            self.assertEqual(git(self.origin, "show", f"{b}:work.txt"), "half done issue-" + b[len("issue/")])
        with open(os.path.join(self.fake, "prompt-issue-1.txt")) as f:
            self.assertIn(next(b for b in prev if b.startswith("issue/1-")), f.read(), "続きの場所をセッションに伝えていない")

    def test_editmode_failure_on_main_becomes_an_issue(self):
        """全部の処理が終わった後に画面側のテストを回し、失敗したら issue を立てる（issue #2709）。"""
        open(os.path.join(self.fake, "QUICK"), "w").close()
        os.makedirs(os.path.join(self.tmp, "repo-verify"))
        tools = os.path.join(self.repo, "tools")
        script(os.path.join(tools, "verify-checkout.sh"), 'echo "checkout $1" >> "$FAKE/calls.log"\n')
        script(os.path.join(tools, "verify-editor.py"), "\n")
        script(os.path.join(tools, "run-editmode-tests.py"), """
import os, sys
out = sys.argv[sys.argv.index("--out") + 1]
os.makedirs(out)
open(os.path.join(out, "result.md"), "w").write("A.X が失敗")
print("5 本中 合格 4・失敗 1・スキップ 0（9 秒）")
sys.exit(1)
""")
        self.assertEqual(self.start().returncode, 0)
        main = int(self.read("current.pid"))
        self.wait_for("終了", lambda: not alive(main))
        with open(os.path.join(self.fake, "calls.log")) as f:
            calls = f.read()
        self.assertIn("checkout origin/main", calls)
        self.assertEqual(calls.count("gh issue create"), 1)
        self.assertIn("5 本中 合格 4・失敗 1", self.summary())

    def review_run(self, second):
        """1件だけの夜間を、1度目のレビューは差し戻し・2度目は second の判定で回す。"""
        script(os.path.join(self.tmp, "home", ".local", "bin", "gh"), r'''#!/bin/bash
echo "gh $*" >> "$FAKE/calls.log"
case "$1 $2" in
  "issue list") case "$*" in *"--limit 1000"*) printf '1\tfirst\t0\n' ;; esac ;;
  "issue view") case "$*" in *"--json state"*) echo OPEN ;; esac ;;
  "pr list") git -C "$FAKE/../origin.git" rev-parse -q --verify refs/heads/issue/1-agent >/dev/null && echo 7 ;;
esac
''')
        script(os.path.join(self.fake, "claude"), r'''#!/bin/bash
case "$*" in
  *--restricted*) n=$(($(cat "$FAKE/reviews" 2>/dev/null || echo 0) + 1)); echo $n > "$FAKE/reviews"
     if [ $n = 1 ]; then printf '指摘: 境界を見ていない\nVERDICT: BLOCK\n'; else printf 'VERDICT: %s\n' "$SECOND"; fi ;;
  *) n=$(($(cat "$FAKE/works" 2>/dev/null || echo 0) + 1)); echo $n > "$FAKE/works"; printf '%s\n' "$*" > "$FAKE/work-$n.txt"
     echo "try $n" > work.txt; git add work.txt; git commit -q -m "try $n"; git push -q origin HEAD ;;
esac
''')
        self.assertEqual(self.start(SECOND=second).returncode, 0)
        main = int(self.read("current.pid"))
        self.wait_for("終了", lambda: not alive(main))
        with open(os.path.join(self.fake, "calls.log")) as f:
            return f.read()

    def fake_file(self, name):
        with open(os.path.join(self.fake, name)) as f:
            return f.read()

    def test_blocked_review_is_reworked_once_then_merged(self):
        """差し戻されたら指摘を渡して1回だけやり直させ、通ればマージ工程へ進む（オーナー決定 2026-12-24）。"""
        calls = self.review_run("PASS")
        self.assertIn("1回だけやり直させる", self.summary())
        self.assertIn("レビュー通過。マージ待ちへ", self.summary())
        self.assertIn("指摘: 境界を見ていない", self.fake_file("work-2.txt"))
        self.assertIn("PR #7", self.fake_file("work-2.txt"))
        self.assertEqual((self.fake_file("works").strip(), self.fake_file("reviews").strip()), ("2", "2"))
        self.assertNotIn("差し戻しになりました", calls)

    def test_second_block_goes_to_the_morning(self):
        """2度目も差し戻しなら、それ以上はやり直さずに朝へ回す。"""
        calls = self.review_run("BLOCK")
        self.assertEqual((self.fake_file("works").strip(), self.fake_file("reviews").strip()), ("2", "2"))
        self.assertIn("差し戻し→needs-human", self.summary())
        self.assertIn("--add-label needs-human", calls)
        self.assertNotIn("pr merge", calls)

    def queue_run(self, **env):
        """2件を1本のワーカーで回す。レビューは必ず通り、マージは $FAKE/GO ができるまで main の CI を見る所で待つ。"""
        script(os.path.join(self.tmp, "home", ".local", "bin", "gh"), r'''#!/bin/bash
echo "gh $*" >> "$FAKE/calls.log"
O="$FAKE/../origin.git"
case "$1 $2" in
  "issue list") case "$*" in *"--limit 1000"*) printf '1\tfirst\t0\n2\tsecond\t0\n' ;; esac ;;
  "issue view") case "$*" in *"--json state"*) echo OPEN ;; esac ;;
  "run list") case "$*" in *"--branch main"*) touch "$FAKE/merging"; while [ ! -f "$FAKE/GO" ]; do sleep 0.1; done ;; esac ;;
  "pr list") n="${4#issue/}"; n="${n%-agent}"
     case "$*" in
       *"--state merged"*) cat "$FAKE/merged-$n" 2>/dev/null ;;
       *) [ -f "$FAKE/merged-$n" ] || { git -C "$O" rev-parse -q --verify "refs/heads/$4" >/dev/null && echo $((n + 10)); } ;;
     esac ;;
  "pr view") case "$*" in *"--json state"*) [ -f "$FAKE/merged-$(($3 - 10))" ] && echo MERGED || echo OPEN ;; esac ;;
  "pr merge") n=$(($3 - 10)); sha="$(git -C "$O" rev-parse "refs/heads/issue/$n-agent")"
     git -C "$O" merge-base --is-ancestor main "$sha" && git -C "$O" update-ref refs/heads/main "$sha" && echo "$sha" > "$FAKE/merged-$n" ;;
esac
exit 0
''')
        script(os.path.join(self.fake, "claude"), r'''#!/bin/bash
case "$*" in *--restricted*) echo 'VERDICT: PASS'; exit 0 ;; esac
n="$(basename "$PWD")"; touch "$FAKE/started-$n"
while [ -n "$HOLD_WORK" ] && [ ! -f "$FAKE/WORK" ]; do sleep 0.1; done
echo "$n" > "$n.txt"; git add "$n.txt"; git commit -q -m "$n"; git push -q origin HEAD
''')
        self.assertEqual(self.start(ISSUE_WORKERS="1", MERGE_POLL="1", **env).returncode, 0)
        self.wait_for("ワーカーの記録", lambda: len(self.read("current.workers").split()) == 2)
        main, pids = int(self.read("current.pid")), [int(p) for p in self.read("current.workers").split()]
        self.addCleanup(lambda: [os.kill(p, signal.SIGKILL) for p in [main] + pids if alive(p)])
        return main, pids

    def touched(self, name):
        return os.path.exists(os.path.join(self.fake, name))

    def touch(self, name):
        open(os.path.join(self.fake, name), "w").close()

    def queued(self):
        run = sorted(d for d in os.listdir(self.path()) if d[0].isdigit())[-1]
        return [f for f in os.listdir(self.path(run, "mergeq")) if f[0].isdigit()]

    def test_next_issue_starts_while_a_merge_waits(self):
        """マージが CI を待つ間にワーカーは次へ進み、STOP で止めても合格した分は入った順にマージして終わる。"""
        main, _ = self.queue_run()
        self.wait_for("1件目のマージ開始", lambda: self.touched("merging"))
        self.wait_for("待つ間に2件目も列へ", lambda: len(self.queued()) == 2)
        self.assertFalse(self.touched("merged-1"))
        open(self.path("STOP"), "w").close()
        self.touch("GO")
        self.wait_for("終了", lambda: not alive(main))
        out = self.summary()
        self.assertLess(out.index("✅ #1"), out.index("✅ #2"))
        # 2件目は1件目の入っていない main から始まったが、マージの前に載せ直されている
        for n in (1, 2):
            self.assertEqual(git(self.origin, "show", f"main:issue-{n}.txt"), f"issue-{n}")
            self.assertFalse(os.path.exists(self.worktree(n)), out)
        self.assertEqual(self.queued(), [])

    def test_kill_keeps_the_work_waiting_to_be_merged(self):
        """強制停止ではマージしない。マージの途中の1件も、列で待っていた1件も、作業を残して場所を書く。"""
        main, pids = self.queue_run()
        self.wait_for("2件とも列へ", lambda: self.touched("merging") and len(self.queued()) == 2)
        os.kill(main, signal.SIGTERM)
        self.touch("GO")   # gh の1手は終わりまで待つ作りなので、終わらせる
        self.wait_for("本体の終了", lambda: not alive(main))
        for p in pids:
            self.assertFalse(alive(p), f"PID {p} が残っている")
        self.assertNotIn("pr merge", self.fake_file("calls.log"))
        out = self.summary()
        self.assertIn("#1 停止の指示で中断した", out)
        self.assertIn("#2 second — マージ待ちのまま終わった", out)
        self.assertNotIn("#1 first — マージ待ちのまま終わった", out)
        for n in (1, 2):
            self.assertTrue(os.path.exists(os.path.join(self.worktree(n), f"issue-{n}.txt")))

    def test_no_new_issue_starts_when_the_merger_is_gone(self):
        """マージ係が落ちたら、マージできない PR を積み上げずに止まる。"""
        main, pids = self.queue_run(HOLD_WORK="1")
        self.wait_for("1件目の着手", lambda: self.touched("started-issue-1"))
        os.kill(pids[-1], signal.SIGKILL)
        self.touch("WORK")
        self.wait_for("終了", lambda: not alive(main))
        self.assertIn("マージ係が動いていない", self.summary())
        self.assertFalse(self.touched("started-issue-2"))

    def test_work_is_kept_when_the_final_push_fails(self):
        """セッションが途中で終わり、退避の push もできないとき、worktree を消さない。"""
        open(os.path.join(self.fake, "QUICK"), "w").close()
        script(os.path.join(self.origin, "hooks", "pre-receive"), "#!/bin/sh\nexit 1\n")
        self.assertEqual(self.start().returncode, 0)
        main = int(self.read("current.pid"))
        self.wait_for("終了", lambda: not alive(main))
        for n in (1, 2):
            self.assertTrue(os.path.exists(os.path.join(self.worktree(n), "work.txt")), self.summary())
        self.assertIn("worktree を消していない", self.summary())


if __name__ == "__main__":
    unittest.main()
