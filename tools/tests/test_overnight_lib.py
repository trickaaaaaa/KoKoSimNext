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


class KeepShotsTests(unittest.TestCase):
    def keep(self, repo, wt):
        subprocess.run(["bash", "-c", '. "$1"; keep_shots "$2" "$3"', "_", LIB, repo, wt], check=True)

    def test_shots_survive_the_cleanup_and_other_issues_are_kept(self):
        tmp = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, tmp)
        repo, wt = os.path.join(tmp, "repo"), os.path.join(tmp, "wt")
        write(os.path.join(repo, "out/overnight/shots/issue-1/a.png"), "前の夜")
        write(os.path.join(wt, "out/overnight/shots/issue-7/video/f0.png"), "動画")
        self.keep(repo, wt)
        with open(os.path.join(repo, "out/overnight/shots/issue-7/video/f0.png")) as f:
            self.assertEqual(f.read(), "動画")
        self.assertTrue(os.path.exists(os.path.join(repo, "out/overnight/shots/issue-1/a.png")))

    def test_nothing_to_keep_is_not_an_error(self):
        tmp = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, tmp)
        self.keep(tmp, os.path.join(tmp, "wt"))
        self.assertEqual(os.listdir(tmp), [])

    def test_both_cleanups_keep_the_shots_first(self):
        """worktree を消す所（着手前の掃除・1件の後片付け）は、どちらも消す直前に写す。"""
        for name in ("overnight-lib.sh", "overnight-agent.sh"):
            with open(os.path.join(ROOT, "tools", name)) as f:
                lines = f.read().splitlines()
            removes = [i for i, line in enumerate(lines) if 'worktree remove --force "$wt"' in line]
            self.assertTrue(removes, name)
            for i in removes:
                self.assertIn("keep_shots", lines[i - 1], f"{name}:{i + 1}")


class LockTests(unittest.TestCase):
    def test_two_workers_never_hold_the_lock_together(self):
        """mkdir が排他にならない環境でも、同時に足した数を取りこぼさない（issue #3085）。

        Ubuntu 26.04 の mkdir（uutils）は、同時に実行すると両方に成功を返す。いつも成功する mkdir で同じことを起こす。"""
        tmp = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, tmp)
        run = subprocess.run(["bash", "-c", r'''. "$1"; cd "$2"
sleep() { command sleep 0.01; }
mkdir() { command mkdir -p "$@"; }
for t in $(seq 1 15); do
  echo 0 > count
  for w in 1 2 3; do ( self_pid; lock "$PWD/l"; c="$(cat count)"; echo $((c+1)) > count; unlock "$PWD/l" ) & done
  wait; cat count
done
[ -e l ] && echo "ロックが残った"
( exit 0 ) & dead=$!; wait; echo "$dead" > l
lock "$PWD/l"; [ "$(cat l)" = "$$" ] && echo "死んだ持ち主から回収した"
echo 1 > l; unlock "$PWD/l"; [ "$(cat l)" = 1 ] && echo "他人のロックは消さない"
''', "_", LIB, tmp], capture_output=True, text=True, timeout=60)
        self.assertEqual(run.stdout.split("\n"), ["3"] * 15 + ["死んだ持ち主から回収した", "他人のロックは消さない", ""], run.stderr)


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
    def red(self, *runs):   # (番号, 状態, 結果, きっかけ[, 試行回数])
        rows = [{"databaseId": r[0], "status": r[1], "conclusion": r[2], "event": r[3],
                 "attempt": r[4] if len(r) > 4 else 1} for r in runs]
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

    def test_a_red_run_stays_red_while_it_is_rerun(self):
        """再実行（試行2回目）が終わるまでは赤のまま。1つ前の緑を最新とみなさない（issue #2916）。"""
        green = (1, "completed", "success", "push")
        for status in ("queued", "in_progress"):
            self.assertEqual(self.red((2, status, "", "push", 2), green), "2")
            # 毎日の全 Heavy の再実行中は、後の push が緑でも赤のまま
            self.assertEqual(self.red((3, "completed", "success", "push"), (2, status, "", "schedule", 2), green), "2")
        self.assertIsNone(self.red((2, "completed", "success", "push", 2), green))
        self.assertIsNone(self.red((3, "completed", "success", "push"), (2, "completed", "success", "schedule", 2), green))
        self.assertIsNone(self.red((2, "in_progress", "", "push"), green), "1回目の実行中は赤とみなさない")

    def test_pull_request_runs_are_ignored(self):
        self.assertIsNone(self.red((1, "completed", "failure", "pull_request")))


class CiWaitTests(unittest.TestCase):
    """CI を待つ間に gh が1回失敗しても、待ちを打ち切らない（issue #2915）。

    本体から関数だけを取り出し、gh と sleep を偽物にして呼ぶ。偽物からは呼び元の waited（待った秒数）が見える。
    """

    def wait(self, call, gh, **env):
        script = f"""set -u
eval "$(sed -n -e '/^wait_pr_ci()/,/^}}/p' -e '/^unity_ci_red()/,/^}}/p' "{ROOT}/tools/overnight-agent.sh")"
PR_CI_APPEAR_WAIT=300; PR_CI_WAIT=3600; PR_CI_POLL=30; UNITY_CI_WAIT=1800
sleep() {{ :; }}
gh() {{ {gh}
}}
{call}; rc=$?; echo "waited=${{waited:-}}" >&2; exit $rc"""
        r = subprocess.run(["bash", "-c", script], capture_output=True, text=True, timeout=60)
        return r.returncode, r.stdout.strip()

    # 20分で緑になる engine-ci。$waited が FAIL_AT の回だけ失敗する
    RUNS = """case "$1 $2" in
  "run view") %s ;;
  *) [ "$waited" = %d ] && return 1
     if [ "$waited" -lt 1200 ]; then echo "9 in_progress "; else echo "9 completed %s"; fi ;;
esac"""

    def test_one_failed_fetch_does_not_end_the_wait(self):
        for at in (120, 360):
            self.assertEqual(self.wait("wait_pr_ci abc", self.RUNS % ("echo 3", at, "success")), (0, ""), at)
        rc, why = self.wait("wait_pr_ci abc", self.RUNS % ("echo 3", 360, "failure"))
        self.assertEqual((rc, why), (1, "CI が赤（run 9）"))

    def test_one_failed_heavy_count_does_not_end_the_wait(self):
        view = '[ "$waited" = 1200 ] && return 1; echo 3'
        self.assertEqual(self.wait("wait_pr_ci abc", self.RUNS % (view, -1, "success")), (0, ""))
        rc, why = self.wait("wait_pr_ci abc", self.RUNS % ("echo 0", -1, "success"))
        self.assertEqual(rc, 2)
        self.assertIn("Heavy が走っていない", why)

    def test_the_wait_still_ends(self):
        """実行が現れなければ300秒、gh が失敗し続ける・CI が終わらないときは上限で打ち切る。"""
        self.assertEqual(self.wait("wait_pr_ci abc", '[ "$waited" -le 300 ] || echo "9 completed success"'),
                         (2, "CI が起動しない（300秒待った）"))
        self.assertEqual(self.wait("wait_pr_ci abc", "return 1")[0], 2)
        rc, why = self.wait("wait_pr_ci abc", 'echo "9 in_progress "')
        self.assertEqual((rc, why), (2, "CI が 3600秒で終わらない（run 9）"))

    def test_red_unity_ci_is_seen_after_a_failed_fetch(self):
        call = "unity_ci_red abc Assets/a.cs"
        self.assertEqual(self.wait(call, self.RUNS % (":", 360, "failure")), (0, "Unity 側の CI が赤（run 9）"))
        self.assertEqual(self.wait(call, self.RUNS % (":", 360, "success"))[0], 1)
        # 起動しなければ300秒で先へ進む（その後に赤が出ても見に行かない＝今までどおり）
        self.assertEqual(self.wait(call, '[ "$waited" -le 300 ] || echo "9 completed failure"')[0], 1)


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
