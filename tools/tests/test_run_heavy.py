"""tools/run-heavy.sh の試験。偽の dotnet で、渡す絞り込みと、同時に1本だけの約束を確かめる（issue #2383・#2712）。"""
import os
import shutil
import subprocess
import tempfile
import unittest

SCRIPT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "run-heavy.sh"))


class RunHeavyTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.tmp, True)
        self.lock = os.path.join(self.tmp, "lock")
        fake = os.path.join(self.tmp, "dotnet")
        with open(fake, "w") as f:
            f.write('#!/bin/bash\nprintf "%s\\n" "$@"\nexit ${FAKE_RC:-0}\n')
        os.chmod(fake, 0o755)
        self.env = dict(os.environ, DOTNET=fake, HEAVY_LOCK_DIR=self.lock, HEAVY_LOCK_WAIT="0")

    def run_heavy(self, *args, **env):
        r = subprocess.run(["bash", SCRIPT, *args], env=dict(self.env, **env), capture_output=True, text=True, timeout=30)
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


if __name__ == "__main__":
    unittest.main()
