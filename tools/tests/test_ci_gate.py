"""tools/ci-gate.sh: main への push で、打ち切られた変更の Heavy が抜けないこと（issue #2710）。"""
import json
import os
import shutil
import subprocess
import tempfile
import unittest

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))


def sh(cwd, *args):
    return subprocess.run(args, cwd=cwd, check=True, capture_output=True, text=True).stdout.strip()


class CiGateTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.tmp)
        self.repo = os.path.join(self.tmp, "repo")
        os.makedirs(os.path.join(self.repo, "tools"))
        for f in ("ci-gate.sh", "needs-heavy.sh"):
            shutil.copy(os.path.join(ROOT, "tools", f), os.path.join(self.repo, "tools", f))
        sh(self.repo, "git", "init", "-q", "-b", "main")
        sh(self.repo, "git", "config", "user.email", "t@example.com")
        sh(self.repo, "git", "config", "user.name", "t")
        self.green = self.commit("docs/a.md")
        self.runs = []

    def commit(self, path):
        full = os.path.join(self.repo, path)
        os.makedirs(os.path.dirname(full), exist_ok=True)
        with open(full, "a") as f:
            f.write("x\n")
        sh(self.repo, "git", "add", "-A")
        sh(self.repo, "git", "commit", "-q", "-m", path)
        return sh(self.repo, "git", "rev-parse", "HEAD")

    def gate(self, event, base="", **extra):
        bin_dir = os.path.join(self.tmp, "bin")
        os.makedirs(bin_dir, exist_ok=True)
        with open(os.path.join(self.tmp, "runs.json"), "w") as f:
            json.dump(self.runs, f)
        # 本物の gh と同じく、渡された --jq を一覧に掛けて返す
        with open(os.path.join(bin_dir, "gh"), "w") as f:
            f.write('#!/bin/bash\nwhile [ $# -gt 0 ]; do [ "$1" = --jq ] && q="$2"; shift; done\n'
                    f'jq -r "$q" "{self.tmp}/runs.json"\n')
        os.chmod(os.path.join(bin_dir, "gh"), 0o755)
        out = os.path.join(self.tmp, "out")
        open(out, "w").close()
        env = dict(os.environ, EVENT=event, PR_BASE=base, GITHUB_OUTPUT=out,
                   PATH=bin_dir + os.pathsep + os.environ["PATH"], **extra)
        r = subprocess.run(["bash", "tools/ci-gate.sh"], cwd=self.repo, env=env, capture_output=True, text=True)
        self.assertEqual(r.returncode, 0, r.stderr)
        with open(out) as f:
            return f.read().strip(), r.stdout

    def green_run(self, sha, event="push"):
        return {"headSha": sha, "event": event}

    def test_push_after_a_cancelled_heavy_still_needs_heavy(self):
        self.runs = [self.green_run(self.green)]
        self.commit("data/coefficients.yaml")   # この変更の実行は、終わる前に打ち切られた（緑の一覧に無い）
        self.commit("docs/b.md")                # 続けて入った軽い変更
        self.assertEqual(self.gate("push")[0], "run=true")

    def test_light_push_after_a_green_run_skips_heavy(self):
        sha = self.commit("data/coefficients.yaml")
        self.runs = [self.green_run(sha), self.green_run(self.green)]
        self.commit("docs/b.md")
        self.assertEqual(self.gate("push")[0], "run=false")

    def test_broken_judge_means_heavy(self):
        """「不要」と読むのは終了コード1だけ。判定が壊れたら回す側に倒す（issue #2730）。"""
        for body, want in (("exit 0", "true"), ("exit 1", "false"), ("exit 2", "true"), ("case x in", "true"), ("no-such-command", "true")):
            with open(os.path.join(self.repo, "tools", "needs-heavy.sh"), "w") as f:
                f.write(body + "\n")
            with self.subTest(body):
                self.assertEqual(self.gate("pull_request", self.green)[0], "run=" + want)

    def test_no_green_run_means_heavy(self):
        self.commit("docs/b.md")
        self.assertEqual(self.gate("push")[0], "run=true")

    def test_unknown_commit_means_heavy(self):
        self.runs = [self.green_run("1" * 40)]
        self.assertEqual(self.gate("push")[0], "run=true")

    def test_runs_of_pull_requests_are_not_a_base(self):
        heavy = self.commit("data/coefficients.yaml")
        self.runs = [self.green_run(heavy, "pull_request"), self.green_run(self.green)]
        self.commit("docs/b.md")
        self.assertEqual(self.gate("push")[0], "run=true")

    def test_pull_request_compares_with_its_base(self):
        base = self.commit("data/coefficients.yaml")
        self.commit("docs/b.md")
        self.assertEqual(self.gate("pull_request", base)[0], "run=false")
        self.assertEqual(self.gate("pull_request", self.green)[0], "run=true")

    def test_changing_the_gate_itself_runs_heavy(self):
        self.runs = [self.green_run(self.green)]
        self.commit("tools/ci-gate.sh")
        self.assertEqual(self.gate("push")[0], "run=true")

    def test_schedule_always_runs_heavy(self):
        self.assertEqual(self.gate("schedule")[0], "run=true")

    def test_night_pr_leaves_heavy_to_the_bundle(self):
        """夜間の個別 PR は Heavy を省く。まとめ PR・run-heavy ラベル付き・人の PR は今までどおり回す。"""
        self.commit("engine/KokoSim.Engine/Season/A.cs")
        def run(head, labels=""):
            return self.gate("pull_request", self.green, PR_HEAD=head, PR_LABELS=labels)[0]
        self.assertEqual(run("issue/12-agent"), "run=false")
        self.assertEqual(run("issue/12-agent", "bug,run-heavy"), "run=true")
        self.assertEqual(run("night-bundle/20261225-1"), "run=true")
        self.assertEqual(run("issue/12-agent-prev"), "run=true")
        self.assertEqual(run("fix/issue/12-agent"), "run=true")


if __name__ == "__main__":
    unittest.main()
