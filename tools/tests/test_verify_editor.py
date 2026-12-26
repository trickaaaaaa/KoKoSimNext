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
    """本物の verify-checkout.sh を、小さなリポジトリと偽の verify-editor.py・偽の engine 同期で動かす。"""

    FAKE_SYNC = ("#!/bin/bash\necho run >> \"$SYNC_LOG\"\n[ \"${FAKE_SYNC_RC:-0}\" = 0 ] || exit \"$FAKE_SYNC_RC\"\n"
                 "mkdir -p \"$1/Assets/Plugins/KokoSim\"; : > \"$1/Assets/Plugins/KokoSim/KokoSim.Engine.dll\"\n")

    def setUp(self):
        self.dir = tempfile.mkdtemp()
        self.addCleanup(shutil.rmtree, self.dir)
        self.main, self.verify = os.path.join(self.dir, "Game"), os.path.join(self.dir, "Game-verify")
        self.sync_log = os.path.join(self.dir, "sync.log")
        os.makedirs(os.path.join(self.main, "Assets"))
        self.git(self.main, "init", "-q", "-b", "main")
        for name, body in ((".gitignore", "*.dll\n"), ("tools/sync-engine-dll.sh", self.FAKE_SYNC),
                           ("engine/KokoSim.Engine/e.cs", "1"), ("data/d.yaml", "1"),
                           ("ProjectSettings/p.asset", "1"), ("Packages/m.json", "1")):
            self.put(name, body)
        for i in range(2000):
            self.put("Assets/many/long-file-name-for-the-leftover-list-%04d.txt" % i, "1")
        self.commit("a.cs", "1", "base")
        self.commit("a.cs", "2", "code-only")
        self.commit("Main.unity", "1", "scene")
        self.put("engine/KokoSim.Engine/e.cs", "2")
        self.commit("a.cs", "3", "engine")
        self.commit("a.cs", "4", "after-engine")
        self.git(self.main, "worktree", "add", "-q", "--detach", self.verify, "base")
        self.tools = os.path.join(self.dir, "tools")
        os.makedirs(self.tools)
        for f in ("verify-checkout.sh", "sync-engine-dll-if-changed.sh"):
            shutil.copy(os.path.join(TOOLS, f), self.tools)

    def git(self, cwd, *args):
        return subprocess.run(["git", "-c", "user.name=t", "-c", "user.email=t@example.com", *args], cwd=cwd,
                              check=True, capture_output=True, text=True).stdout.strip()

    def put(self, rel, body, root=None):
        path = os.path.join(root or self.main, rel)
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w") as f:
            f.write(body)

    def commit(self, name, body, tag):
        self.put(os.path.join("Assets", name), body)
        self.git(self.main, "add", "-A")
        self.git(self.main, "commit", "-q", "-m", tag)
        self.git(self.main, "tag", tag)

    def run_checkout(self, ref, release_rc=0, **env):
        log = os.path.join(self.dir, "calls")
        if os.path.exists(log):
            os.remove(log)
        with open(os.path.join(self.tools, "verify-editor.py"), "w") as f:
            f.write("import sys\nopen(%r, 'a').write(sys.argv[1])\nsys.exit(%d)\n" % (log, release_rc))
        r = subprocess.run(["bash", os.path.join(self.tools, "verify-checkout.sh"), ref], capture_output=True, text=True,
                           env=dict(os.environ, VERIFY_DIR=self.verify, SYNC_LOG=self.sync_log, **env))
        r.calls = open(log).read() if os.path.exists(log) else ""
        return r

    def syncs(self):
        return open(self.sync_log).read().count("run") if os.path.exists(self.sync_log) else 0

    def checkout(self, ref, release_rc):
        r = self.run_checkout(ref, release_rc)
        return r.returncode, r.calls, self.git(self.verify, "rev-parse", "HEAD") == self.git(self.main, "rev-parse", ref)

    def test_a_scene_change_releases_the_scene_first(self):
        self.assertEqual(self.checkout("scene", 0), (0, "release-scene", True))

    def test_stops_when_the_scene_cannot_be_released(self):
        self.assertEqual(self.checkout("scene", 1), (1, "release-scene", False))

    def test_a_code_only_change_does_not_touch_the_editor(self):
        self.assertEqual(self.checkout("code-only", 1), (0, "", True))

    def test_the_commit_date_and_subject_are_shown(self):
        r = self.run_checkout("code-only")
        self.assertIn("code-only", r.stdout.splitlines()[-1])

    def test_many_leftovers_are_discarded_and_the_first_20_are_shown(self):
        for i in range(2000):
            self.put("Assets/many/long-file-name-for-the-leftover-list-%04d.txt" % i, "x", root=self.verify)
        r = self.run_checkout("code-only")
        self.assertEqual(r.returncode, 0, r.stderr)
        self.assertIn("残り 2000 件", r.stdout)
        self.assertEqual(sum(l.startswith("  ") for l in r.stdout.splitlines()), 20)
        self.assertEqual(self.git(self.verify, "status", "--porcelain", "--", "Assets"), "")

    def remote(self):
        """origin を用意する。手元の origin/main は main の今の先頭。戻り値は origin に押し込む別の clone。"""
        bare = os.path.join(self.dir, "remote.git")
        self.git(self.dir, "clone", "-q", "--bare", self.main, bare)
        self.git(self.main, "remote", "add", "origin", bare)
        self.git(self.main, "fetch", "-q", "origin")
        other = os.path.join(self.dir, "other")
        self.git(self.dir, "clone", "-q", bare, other)
        return bare, other

    def test_origin_main_is_fetched_before_switching(self):
        _, other = self.remote()
        self.put("Assets/new.cs", "n", root=other)
        self.git(other, "add", "-A")
        self.git(other, "commit", "-q", "-m", "newer")
        self.git(other, "push", "-q", "origin", "main")
        self.assertNotEqual(self.git(self.main, "rev-parse", "origin/main"), self.git(other, "rev-parse", "HEAD"))
        r = self.run_checkout("origin/main")
        self.assertEqual(r.returncode, 0, r.stderr)
        self.assertEqual(self.git(self.verify, "rev-parse", "HEAD"), self.git(other, "rev-parse", "HEAD"))

    def test_an_unreachable_origin_warns_and_uses_the_local_ref(self):
        bare, _ = self.remote()
        self.git(self.main, "remote", "set-url", "origin", os.path.join(self.dir, "nowhere.git"))
        r = self.run_checkout("origin/main")
        self.assertEqual(r.returncode, 0, r.stderr)
        self.assertIn("古いかもしれない", r.stderr)
        self.assertEqual(self.git(self.verify, "rev-parse", "HEAD"), self.git(self.main, "rev-parse", "origin/main"))

    def test_a_failed_dll_sync_fails_the_switch_and_is_retried_by_a_switch_without_engine_changes(self):
        self.assertEqual(self.run_checkout("code-only").returncode, 0)
        self.assertEqual(self.syncs(), 1, "DLL がまだ無いので最初は作る")
        self.assertEqual(self.run_checkout("scene").returncode, 0)
        self.assertEqual(self.syncs(), 1, "engine/・data/ が同じ切り替えでは作り直さない")

        r = self.run_checkout("engine", FAKE_SYNC_RC="1")
        self.assertEqual(r.returncode, 1)
        self.assertIn("engine DLL", r.stderr)
        self.assertEqual(self.syncs(), 2)

        r = self.run_checkout("after-engine")   # engine/・data/ に差が無い切り替え。でも前回の作り直しが失敗している
        self.assertEqual(r.returncode, 0, r.stderr)
        self.assertEqual(self.syncs(), 3)
        self.assertEqual(self.run_checkout("after-engine").returncode, 0)
        self.assertEqual(self.syncs(), 3, "直った後は作り直さない")


if __name__ == "__main__":
    unittest.main()
