"""検証用 Unity の切り替え（tools/verify-checkout.sh・verify-editor.py）で、シーンの確認の窓に捕まらないこと。

シーンのファイルが外で変わると Editor が「読み直すか」の窓を出し、答えるまで何も受け付けない（2026-12-24）。
"""
import importlib.util
import os
import shutil
import subprocess
import tempfile
import unittest
from unittest import mock

TOOLS = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..")
_s = importlib.util.spec_from_file_location("verify_editor", os.path.join(TOOLS, "verify-editor.py"))
mod = importlib.util.module_from_spec(_s)
_s.loader.exec_module(mod)

UNITY = "/Applications/Unity/Hub/Editor/6000.3.9f1/Unity.app/Contents/MacOS/Unity"


class FakeMcp:
    def __init__(self, ok=True):
        self.ok, self.codes = ok, []

    def init(self):
        pass

    def tool(self, name, args, timeout=30):
        self.codes.append(args.get("code", ""))
        return {"success": self.ok, "data": {"result": "released"}}


class DialogTests(unittest.TestCase):
    PS = "\n".join([
        "  10 %s -projectpath /x/Game -useHub" % UNITY,
        "  11 %s -adb2 -batchMode -projectPath /x/Game-verify" % UNITY,
        "  12 %s -projectpath /x/Game-verify -useHub" % UNITY,
    ])

    def look(self, stack):
        asked = []
        r = mod.dialog_is_open("/x/Game-verify", ps=lambda: self.PS, sample=lambda pid: asked.append(pid) or stack)
        return r, asked

    def test_finds_the_dialog_of_the_verify_editor_only(self):
        self.assertEqual(self.look("... -[NSAlert runModal] ..."), (True, ["12"]))
        self.assertEqual(self.look("... nextEventMatchingMask ..."), (False, ["12"]))

    def test_no_editor_means_no_dialog(self):
        self.assertFalse(mod.dialog_is_open("/x/Other-verify", ps=lambda: self.PS, sample=lambda pid: "runModal"))


class ReleaseSceneTests(unittest.TestCase):
    def run_release(self, state, iid, dialog=False, ok=True):
        m = FakeMcp(ok)
        with mock.patch.object(mod, "probe", return_value=(state, iid)), \
                mock.patch.object(mod, "dialog_is_open", return_value=dialog):
            return mod.release_scene(m), m.codes

    def test_opens_an_empty_scene_when_idle(self):
        rc, codes = self.run_release("待機中", "v@1")
        self.assertEqual(rc, 0)
        self.assertIn("NewScene", codes[0])

    def test_refuses_while_playing_or_not_answering(self):
        self.assertEqual(self.run_release("Play 中", "v@1"), (1, []))
        self.assertEqual(self.run_release("応答待ち（?）", None), (1, []))
        self.assertEqual(self.run_release("待機中", "v@1", ok=False)[0], 1)

    def test_goes_on_when_the_editor_is_not_running_but_not_when_a_dialog_is_open(self):
        self.assertEqual(self.run_release("verify のプラグインが未接続", None), (0, []))
        self.assertEqual(self.run_release("verify のプラグインが未接続", None, dialog=True), (1, []))


class CheckoutTests(unittest.TestCase):
    """本物の verify-checkout.sh を、小さなリポジトリと偽の verify-editor.py で動かす。"""

    def setUp(self):
        self.dir = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.dir)
        self.main, self.verify = os.path.join(self.dir, "Game"), os.path.join(self.dir, "Game-verify")
        os.makedirs(os.path.join(self.main, "Assets"))
        self.git(self.main, "init", "-q", "-b", "main")
        self.commit("a.cs", "1", "base")
        self.commit("a.cs", "2", "code-only")
        self.commit("Main.unity", "1", "scene")
        self.git(self.main, "worktree", "add", "-q", "--detach", self.verify, "base")
        self.tools = os.path.join(self.dir, "tools")
        os.makedirs(self.tools)
        shutil.copy(os.path.join(TOOLS, "verify-checkout.sh"), self.tools)

    def git(self, cwd, *args):
        return subprocess.run(["git", "-c", "user.name=t", "-c", "user.email=t@example.com", *args], cwd=cwd,
                              check=True, capture_output=True, text=True).stdout.strip()

    def commit(self, name, body, tag):
        with open(os.path.join(self.main, "Assets", name), "w") as f:
            f.write(body)
        self.git(self.main, "add", "-A")
        self.git(self.main, "commit", "-q", "-m", tag)
        self.git(self.main, "tag", tag)

    def checkout(self, ref, release_rc):
        log = os.path.join(self.dir, "calls")
        if os.path.exists(log):
            os.remove(log)
        with open(os.path.join(self.tools, "verify-editor.py"), "w") as f:
            f.write("import sys\nopen(%r, 'a').write(sys.argv[1])\nsys.exit(%d)\n" % (log, release_rc))
        r = subprocess.run(["bash", os.path.join(self.tools, "verify-checkout.sh"), ref], capture_output=True, text=True,
                           env=dict(os.environ, VERIFY_DIR=self.verify))
        calls = ""
        if os.path.exists(log):
            with open(log) as f:
                calls = f.read()
        return r.returncode, calls, self.git(self.verify, "rev-parse", "HEAD") == self.git(self.main, "rev-parse", ref)

    def test_a_scene_change_releases_the_scene_first(self):
        self.assertEqual(self.checkout("scene", 0), (0, "release-scene", True))

    def test_stops_when_the_scene_cannot_be_released(self):
        self.assertEqual(self.checkout("scene", 1), (1, "release-scene", False))

    def test_a_code_only_change_does_not_touch_the_editor(self):
        self.assertEqual(self.checkout("code-only", 1), (0, "", True))


if __name__ == "__main__":
    unittest.main()
