"""tools/check-unity-meta.py: .meta の付け忘れと残りを見つけること（issue #2720）。"""
import os
import shutil
import subprocess
import sys
import tempfile
import unittest

TOOL = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "check-unity-meta.py")


class UnityMetaTests(unittest.TestCase):
    def check(self, *files):
        repo = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, repo)
        subprocess.run(["git", "init", "-q", repo], check=True)
        with open(os.path.join(repo, ".gitignore"), "w") as f:
            f.write("/Assets/Gen/*.yaml\nAssets/Local.meta\n")
        for p in files:
            os.makedirs(os.path.dirname(os.path.join(repo, p)), exist_ok=True)
            open(os.path.join(repo, p), "w").close()
        subprocess.run(["git", "-C", repo, "add", "-A"], check=True)
        r = subprocess.run([sys.executable, TOOL, repo], capture_output=True, text=True)
        return r.returncode, r.stdout

    def test_complete_pairs_pass(self):
        code, out = self.check("Assets/A/x.cs", "Assets/A/x.cs.meta", "Assets/A.meta",
                               "Assets/A/.hidden", "Assets/Samples~/y.cs",      # Unity が読まない
                               "Assets/Gen.meta", "Assets/Gen/a.yaml.meta",     # 生成物の .meta だけを追跡
                               "Assets/Local/z.cs", "Assets/Local/z.cs.meta")   # フォルダの .meta は .gitignore 済み
        self.assertEqual(code, 0, out)

    def test_missing_and_leftover_metas_fail(self):
        code, out = self.check("Assets/A/x.cs", "Assets/A/gone.cs.meta")
        self.assertEqual(code, 1)
        for p in ("Assets/A.meta", "Assets/A/x.cs.meta", "Assets/A/gone.cs.meta"):
            self.assertIn("  " + p + "\n", out)


if __name__ == "__main__":
    unittest.main()
