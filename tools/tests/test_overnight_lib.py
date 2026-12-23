"""tools/overnight-lib.sh: 作業を消さないこと（issue #2708）・main の赤を見逃さないこと（issue #2710）。"""
import json
import os
import shutil
import subprocess
import tempfile
import unittest

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
LIB = os.path.join(ROOT, "tools", "overnight-lib.sh")
BRANCH = "issue/7-agent"


def git(cwd, *args):
    return subprocess.run(("git",) + args, cwd=cwd, check=True, capture_output=True, text=True).stdout.strip()


def write(path, text="x\n"):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w") as f:
        f.write(text)


class LeftoverTests(unittest.TestCase):
    def setUp(self):
        self.tmp = os.path.realpath(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.tmp)
        self.origin = os.path.join(self.tmp, "origin.git")
        self.repo = os.path.join(self.tmp, "repo")
        self.wt = os.path.join(self.tmp, "wt", "issue-7")
        subprocess.run(["git", "init", "-q", "--bare", "-b", "main", self.origin], check=True)
        subprocess.run(["git", "clone", "-q", self.origin, self.repo], check=True, capture_output=True)
        git(self.repo, "config", "user.email", "t@example.com")
        git(self.repo, "config", "user.name", "t")
        write(os.path.join(self.repo, ".gitignore"), "ignored/\n")
        write(os.path.join(self.repo, "a.txt"))
        git(self.repo, "add", "-A")
        git(self.repo, "commit", "-q", "-m", "first")
        git(self.repo, "push", "-q", "origin", "HEAD:main")
        # 検査で必ず止まる pre-push（コンパイルの通らない途中の作業にあたる）
        write(os.path.join(self.repo, ".git", "hooks", "pre-push"), "#!/bin/sh\nexit 1\n")
        os.chmod(os.path.join(self.repo, ".git", "hooks", "pre-push"), 0o755)

    def worktree(self, branch=BRANCH):
        git(self.repo, "worktree", "add", "-q", self.wt, "-b", branch)

    def clear(self):
        script = f'''set -u; GEN_FILES="gen.dll :(glob)gen/**/*.yaml"; . "{LIB}"
clear_local_leftovers "{self.repo}" "{self.wt}" "{BRANCH}" "{self.tmp}/log"'''
        r = subprocess.run(["bash", "-c", script], capture_output=True, text=True)
        return r.returncode, r.stdout.strip()

    def remote_file(self, branch, path):
        return subprocess.run(["git", "show", f"refs/heads/{branch}:{path}"], cwd=self.origin,
                              capture_output=True, text=True).returncode == 0

    def test_uncommitted_work_is_pushed_before_removal(self):
        self.worktree()
        write(os.path.join(self.wt, "new.txt"))
        write(os.path.join(self.wt, "gen", "x.yaml"))   # 生成物は退避に入れない
        rc, prev = self.clear()
        self.assertEqual(rc, 0, prev)
        self.assertTrue(prev.startswith(BRANCH + "-prev-"), prev)
        self.assertTrue(self.remote_file(prev, "new.txt"))
        self.assertFalse(self.remote_file(prev, "gen/x.yaml"))
        self.assertFalse(os.path.exists(self.wt))

    def test_unpushed_commits_are_pushed_before_removal(self):
        self.worktree()
        write(os.path.join(self.wt, "done.txt"))
        git(self.wt, "add", "-A")
        git(self.wt, "commit", "-q", "-m", "work")
        rc, prev = self.clear()
        self.assertEqual(rc, 0, prev)
        self.assertTrue(self.remote_file(prev, "done.txt"))
        self.assertFalse(os.path.exists(self.wt))

    def test_branch_whose_worktree_is_already_gone_is_pushed(self):
        self.worktree()
        write(os.path.join(self.wt, "done.txt"))
        git(self.wt, "add", "-A")
        git(self.wt, "commit", "-q", "-m", "work")
        shutil.rmtree(self.wt)
        rc, prev = self.clear()
        self.assertEqual(rc, 0, prev)
        self.assertTrue(self.remote_file(prev, "done.txt"))

    def test_manual_work_on_another_branch_is_left_alone(self):
        self.worktree("my-own-branch")
        write(os.path.join(self.wt, "mine.txt"))
        rc, why = self.clear()
        self.assertEqual(rc, 1)
        self.assertIn("my-own-branch", why)
        self.assertTrue(os.path.exists(os.path.join(self.wt, "mine.txt")))

    def test_failed_push_keeps_everything(self):
        self.worktree()
        write(os.path.join(self.wt, "new.txt"))
        git(self.repo, "remote", "set-url", "origin", os.path.join(self.tmp, "nowhere.git"))
        rc, why = self.clear()
        self.assertEqual(rc, 1)
        self.assertIn("push", why)
        self.assertTrue(os.path.exists(os.path.join(self.wt, "new.txt")))
        self.assertIn(BRANCH, git(self.repo, "branch", "--list", BRANCH))

    def test_failed_commit_keeps_the_worktree(self):
        self.worktree()
        write(os.path.join(self.wt, "new.txt"))
        lock = git(self.wt, "rev-parse", "--git-path", "index.lock")
        write(os.path.join(self.wt, lock), "")   # ほかの git が使っている印＝コミットできない
        rc, _ = self.clear()
        self.assertEqual(rc, 1)
        self.assertTrue(os.path.exists(os.path.join(self.wt, "new.txt")))

    def test_locked_worktree_is_left_alone(self):
        self.worktree()
        write(os.path.join(self.wt, "new.txt"))
        git(self.repo, "worktree", "lock", self.wt)
        rc, why = self.clear()
        self.assertEqual(rc, 1)
        self.assertIn("lock", why)
        self.assertTrue(os.path.exists(os.path.join(self.wt, "new.txt")))

    def test_nothing_left_is_cleaned_up_silently(self):
        self.worktree()
        write(os.path.join(self.wt, "ignored", "cache.bin"))
        rc, prev = self.clear()
        self.assertEqual((rc, prev), (0, ""))
        self.assertFalse(os.path.exists(self.wt))
        self.assertEqual(git(self.repo, "branch", "--list", BRANCH), "")

    def test_no_worktree_and_no_branch_is_fine(self):
        self.assertEqual(self.clear(), (0, ""))


class MainCiTests(unittest.TestCase):
    def red(self, *runs):
        rows = [{"databaseId": n, "status": s, "conclusion": c, "attempt": 1, "event": e} for n, s, c, e in runs]
        r = subprocess.run(["bash", "-c", f'. "{LIB}"; main_ci_red'], input=json.dumps(rows),
                           capture_output=True, text=True)
        return r.stdout.split()[0] if r.returncode == 0 else None

    def test_last_finished_run_decides(self):
        self.assertIsNone(self.red())
        self.assertIsNone(self.red((1, "completed", "success", "push")))
        self.assertEqual(self.red((1, "completed", "failure", "push")), "1")
        self.assertIsNone(self.red((2, "completed", "success", "push"), (1, "completed", "failure", "push")))

    def test_running_and_cancelled_runs_do_not_hide_a_failure(self):
        self.assertEqual(self.red((3, "in_progress", "", "push"), (2, "completed", "cancelled", "push"),
                                  (1, "completed", "failure", "push")), "1")

    def test_nightly_failure_stays_until_a_full_run_is_green(self):
        nightly = (1, "completed", "failure", "schedule")
        self.assertEqual(self.red((2, "completed", "success", "push"), nightly), "1")
        self.assertIsNone(self.red((2, "completed", "success", "workflow_dispatch"), nightly))
        self.assertIsNone(self.red((3, "completed", "success", "push"), (2, "completed", "success", "schedule"), nightly))

    def test_pull_request_runs_are_ignored(self):
        self.assertIsNone(self.red((1, "completed", "failure", "pull_request")))


# 本物の CI（PR #2454）のログの形。タブ区切りで、ジョブ・手順・時刻つきの行
CI_LOG = "\n".join("heavy (stadium-batted)\tTest\t2026-12-21T10:43:33.4942182Z " + x for x in (
    "[xUnit.net 00:01:51.63]     KokoSim.Engine.Tests.Balance.MatchupGridRegressionTests.MatchupGrid_StaysWithinTargetBands(seed: 42) [FAIL]",
    "[xUnit.net 00:01:51.63]       P35 vs B75 被打率 .430 が帯外",
    "[xUnit.net 00:01:51.63]       Stack Trace:",
    "[xUnit.net 00:01:51.63]         /home/runner/work/x.cs(48,0): at KokoSim.Engine.Tests.Balance",
    "[xUnit.net 00:01:51.63]       Output:",
    "[xUnit.net 00:01:51.63]         | P35 (125km/h) | 9 % |",
    "  Failed KokoSim.Engine.Tests.Balance.MatchupGridRegressionTests.MatchupGrid_StaysWithinTargetBands(seed: 42) [2 m]",
)) + "\n"

GH = r'''#!/bin/bash
echo "gh $*" >> "$FAKE/calls.log"
case "$*" in
  "run view"*"--log-failed"*) cat "$FAKE/ci.log" ;;
  "run view"*"--json url"*) echo "https://example.com/runs/77" ;;
  "run view"*"--json jobs"*) while [ $# -gt 1 ]; do [ "$1" = --jq ] && jq -r "$2" "$FAKE/jobs.json"; shift; done ;;
  "issue comment"*) [ -f "$FAKE/COMMENT_FAILS" ] && exit 1; exit 0 ;;
esac
'''


class HeavyRedTests(unittest.TestCase):
    """PR の CI が赤のとき、外れた検査を issue に書いて人に戻す（issue #2712）。gh は偽物。"""

    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.tmp, True)
        write(os.path.join(self.tmp, "gh"), GH)
        os.chmod(os.path.join(self.tmp, "gh"), 0o755)
        write(os.path.join(self.tmp, "ci.log"), CI_LOG)

    def hold(self, failed):
        jobs = [{"name": "fast", "conclusion": "success"}] + [{"name": n, "conclusion": "failure"} for n in failed]
        write(os.path.join(self.tmp, "jobs.json"), json.dumps({"jobs": jobs}))
        body = os.path.join(self.tmp, "body.md")
        r = subprocess.run(["bash", "-c", '. "$1"; hold_on_heavy_red 5 9 77 "$2"', "_", LIB, body],
                           env=dict(os.environ, FAKE=self.tmp, PATH=self.tmp + os.pathsep + os.environ["PATH"]),
                           capture_output=True, text=True)
        with open(os.path.join(self.tmp, "calls.log")) as f:
            calls = f.read()
        text = ""
        if os.path.exists(body):
            with open(body) as f:
                text = f.read()
        return r.returncode, calls, text

    def test_failed_tests_keep_the_reason_and_drop_the_noise(self):
        r = subprocess.run(["bash", "-c", '. "$1"; ci_failed_tests', "_", LIB], input=CI_LOG, capture_output=True, text=True)
        self.assertEqual(r.stdout, "- Balance.MatchupGridRegressionTests.MatchupGrid_StaysWithinTargetBands(seed: 42)\n"
                                   "    P35 vs B75 被打率 .430 が帯外\n")

    def test_heavy_only_failure_is_explained_and_returned_to_the_owner(self):
        rc, calls, text = self.hold(["heavy (stadium-batted)", "heavy (ability-1)"])
        self.assertEqual(rc, 0)
        self.assertIn("issue comment 5", calls)
        self.assertIn("issue edit 5 --add-label needs-human", calls)
        for part in ("PR #9", "P35 vs B75 被打率 .430 が帯外", "heavy (stadium-batted)、heavy (ability-1)", "https://example.com/runs/77"):
            self.assertIn(part, text)

    def test_other_failures_are_left_to_the_caller(self):
        for failed in (["heavy (rest)", "fast"], ["fast"], []):
            rc, calls, _ = self.hold(failed)
            self.assertEqual(rc, 1, failed)
            self.assertNotIn("issue ", calls)

    def test_comment_failure_does_not_hide_the_red_ci(self):
        write(os.path.join(self.tmp, "COMMENT_FAILS"), "")
        rc, calls, _ = self.hold(["heavy (rest)"])
        self.assertEqual(rc, 1)
        self.assertNotIn("needs-human", calls)


if __name__ == "__main__":
    unittest.main()
