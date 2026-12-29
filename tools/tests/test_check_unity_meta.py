"""tools/check-unity-meta.py: .meta の付け忘れと残り（issue #2720）、識別番号（guid）の重なりを見つけること。"""
import os
import shutil
import subprocess
import sys
import tempfile
import unittest

TOOL = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "check-unity-meta.py")


class UnityMetaTests(unittest.TestCase):
    def check(self, *files, guids=None):
        repo = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, repo)
        subprocess.run(["git", "init", "-q", repo], check=True)
        with open(os.path.join(repo, ".gitignore"), "w") as f:
            f.write("/Assets/Gen/*.yaml\nAssets/Local.meta\n")
        for p in files:
            os.makedirs(os.path.dirname(os.path.join(repo, p)), exist_ok=True)
            with open(os.path.join(repo, p), "w") as f:
                if p in (guids or {}):
                    f.write("fileFormatVersion: 2\nguid: %s\nMonoImporter:\n" % guids[p])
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

    def test_metas_sharing_a_guid_fail(self):
        files = [f + e for f in ("Assets/a.cs", "Assets/b.cs", "Assets/c.uss") for e in ("", ".meta")]
        one, two = "f02fd6154d3d24388b7bde7bb7828fb1", "bb7bbd1dcefbf4a3c968b35a11db3289"
        code, out = self.check(*files, guids={"Assets/a.cs.meta": one, "Assets/b.cs.meta": two, "Assets/c.uss.meta": one})
        self.assertEqual(code, 1, out)
        self.assertIn("  %s: Assets/a.cs.meta, Assets/c.uss.meta\n" % one, out)
        self.assertNotIn(two, out)

        code, out = self.check(*files, guids={"Assets/a.cs.meta": one, "Assets/b.cs.meta": two,
                                              "Assets/c.uss.meta": one[::-1]})
        self.assertEqual(code, 0, out)


if __name__ == "__main__":
    unittest.main()
