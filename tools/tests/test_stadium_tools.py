"""tools/stadium-import.py・tools/stadium-auto/{batch,run}.py の試験（issue #3004 の項目2〜5）。"""
import glob
import importlib.util
import json
import os
import shutil
import subprocess
import sys
import tempfile
import unittest
from unittest import mock

TOOLS = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))


def load(name, path):
    s = importlib.util.spec_from_file_location(name, path)
    m = importlib.util.module_from_spec(s)
    s.loader.exec_module(m)
    return m


si = load("stadium_import", os.path.join(TOOLS, "stadium-import.py"))
batch = load("stadium_batch", os.path.join(TOOLS, "stadium-auto", "batch.py"))
run = load("stadium_run", os.path.join(TOOLS, "stadium-auto", "run.py"))


def write(path, text):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w") as f:
        f.write(text)


class HomePlate(unittest.TestCase):
    """全球場のホームベースが五角形（投手側が平ら・捕手側がとがる。issue #3553）"""

    H = 0.215
    SHAPE = {(-H, H), (H, H), (H, 0.0), (0.0, -H), (-H, 0.0)}

    def test_every_stadium(self):
        objs = sorted(glob.glob(os.path.join(TOOLS, "..", "data", "stadiums", "*.obj")))
        self.assertGreater(len(objs), 40)
        for path in objs:
            with self.subTest(os.path.basename(path)):
                V, groups, _ = si.parse_obj(path)
                faces = [f for _, f in groups["home_plate"]]
                self.assertEqual({(V[i][0], V[i][2]) for f in faces for i in f}, self.SHAPE)
                area = 0.0
                for a, b, c in faces:
                    (ax, _, az), (bx, _, bz), (cx, _, cz) = V[a], V[b], V[c]
                    up = (bz - az) * (cx - ax) - (bx - ax) * (cz - az)
                    self.assertGreater(up, 0.0, "裏返しの面がある（上から見えない）")
                    area += up / 2.0
                self.assertAlmostEqual(area, 0.43 * 0.43 * 0.75, places=6)   # 重なりも穴も無い


class MtlTransparency(unittest.TestCase):
    def parse(self, body):
        with tempfile.TemporaryDirectory() as d:
            write(os.path.join(d, "a.mtl"), body)
            return si.parse_mtl(os.path.join(d, "a.mtl"))

    def test_tr_alone_means_translucent(self):
        self.assertAlmostEqual(self.parse("newmtl net\nKd 1 1 1\nTr 0.6\n")["net"]["d"], 0.4)

    def test_d_wins_over_tr_in_either_order(self):
        self.assertEqual(self.parse("newmtl m\nd 1.0\nTr 0.6\n")["m"]["d"], 1.0)
        self.assertEqual(self.parse("newmtl m\nTr 0.6\nd 1.0\n")["m"]["d"], 1.0)

    def test_neither_is_opaque_and_tr_does_not_leak_to_next_material(self):
        m = self.parse("newmtl a\nTr 0.6\nnewmtl b\nKd 1 0 0\n")
        self.assertEqual(m["b"]["d"], 1.0)


class FacesWithoutMaterial(unittest.TestCase):
    OBJ = "v 0 0 0\nv 1 0 0\nv 0 0 1\no home_plate\nf 1 2 3\no turf_base\nf 1 2 3\nusemtl grass\nf 1 2 3\n"

    def test_counts_by_group(self):
        with tempfile.TemporaryDirectory() as d:
            write(os.path.join(d, "a.obj"), self.OBJ)
            _, groups, _ = si.parse_obj(os.path.join(d, "a.obj"))
        self.assertEqual(si.faces_without_material(groups), {"home_plate": 1, "turf_base": 1})

    def test_import_stops_with_the_group_names(self):
        with tempfile.TemporaryDirectory() as d:
            write(os.path.join(d, "a.obj"), "v 0 0 0\nv 1 0 0\nv 0 0 1\no turf_base\nf 1 2 3\nusemtl g\no home_plate\nf 1 2 3\n")
            r = subprocess.run([sys.executable, "-I", os.path.join(TOOLS, "stadium-import.py"), os.path.join(d, "a.obj"),
                                os.path.join(d, "out"), "--wing", "90", "--center", "120"], capture_output=True, text=True)
        self.assertEqual(r.returncode, 1)
        self.assertIn("turf_base 1枚", r.stderr)
        self.assertNotIn("NoneType", r.stderr)


class BatchSkipRules(unittest.TestCase):
    def setUp(self):
        self.root = tempfile.mkdtemp()
        p = mock.patch.object(batch, "ROOT", self.root)
        p.start()
        self.addCleanup(p.stop)
        batch.streak = 0
        write(os.path.join(self.root, "data", "stadiums.yaml"), "stadiums:\n  - id: akita_final\n    name: x\n    left: 90\n")

    def imported(self, pref):
        for ext in (".obj", ".mtl", ".seats.tsv"):
            write(os.path.join(self.root, "data", "stadiums", pref + ext), "")

    def calls(self, pref):
        with mock.patch.object(batch.subprocess, "run", return_value=mock.Mock(returncode=0)) as r:
            result = batch.one(pref)[1]
        return result, [c.args[0] for c in r.call_args_list]

    def test_obj_without_sheet_redraws_only_the_sheet(self):
        self.imported("akita")
        result, cmds = self.calls("akita")
        self.assertEqual(len(cmds), 1)
        self.assertIn("--sheet-only", cmds[0])
        self.assertNotIn("--chat", cmds[0])
        self.assertEqual(result, "完成")

    def test_partial_import_is_not_done(self):
        write(os.path.join(self.root, "data", "stadiums", "akita.obj"), "")
        _, cmds = self.calls("akita")
        self.assertEqual(len(cmds), 1)
        self.assertNotIn("--sheet-only", cmds[0])

    def test_obj_with_sheet_is_skipped(self):
        self.imported("akita")
        write(os.path.join(self.root, "out", "stadium", "auto", "akita", "sheet.png"), "")
        self.assertEqual(self.calls("akita"), ("済み", []))

    def test_registered_is_skipped_even_without_out(self):
        self.imported("akita")
        write(os.path.join(self.root, "data", "stadiums.yaml"), "stadiums:\n  - id: akita_final\n    name: x\n    model: akita\n")
        self.assertEqual(self.calls("akita"), ("済み", []))


class ChatUrlIsKept(unittest.TestCase):
    def test_failed_new_keeps_the_chat_url_in_state(self):
        with tempfile.TemporaryDirectory() as d:
            state = os.path.join(d, "state.json")
            out = "https://claude.ai/chat/abc\n"
            with mock.patch.object(run, "STATE", state), \
                    mock.patch.object(run.subprocess, "run", return_value=mock.Mock(returncode=1, stdout=out)):
                with self.assertRaises(SystemExit) as e:
                    run.chat("new", "prompt.md")
            self.assertEqual(e.exception.code, 1)
            self.assertEqual(json.load(open(state)), {"chat": "https://claude.ai/chat/abc"})

    def test_failure_without_a_url_writes_nothing(self):
        with tempfile.TemporaryDirectory() as d:
            state = os.path.join(d, "state.json")
            with mock.patch.object(run, "STATE", state), \
                    mock.patch.object(run.subprocess, "run", return_value=mock.Mock(returncode=3, stdout="")):
                with self.assertRaises(SystemExit):
                    run.chat("new", "prompt.md")
            self.assertFalse(os.path.exists(state))


# 偽の Chrome。入力欄に入る割合（FILL）で「送信の前の失敗」を、応答が始まらないことで「送信の後の失敗」を作る
FAKE_PLAYWRIGHT = """
let text = '';
const el = { waitFor: async () => {}, click: async () => {}, innerText: async () => text, first: () => el, getByRole: () => el };
const page = { url: () => 'https://claude.ai/chat/abc?x=1', goto: async () => {}, locator: () => el, waitForURL: async () => {},
  keyboard: { insertText: async t => { text = t.slice(0, t.length * Number(process.env.FILL)); } }, evaluate: async () => false };
exports.chromium = { connectOverCDP: async () => ({ contexts: () => [{ pages: () => [], newPage: async () => page }] }) };
"""


@unittest.skipUnless(shutil.which("node"), "node が無い")
class ChatJsPrintsUrlOnlyAfterSending(unittest.TestCase):
    def new(self, fill):
        with tempfile.TemporaryDirectory() as d:
            write(os.path.join(d, ".cache/kokosim-stadium-auto/node_modules/playwright-core/index.js"), FAKE_PLAYWRIGHT)
            write(os.path.join(d, "fast.js"), "const t = setTimeout; global.setTimeout = f => t(f, 0);\n")
            write(os.path.join(d, "prompt.md"), "依頼文" * 20)
            profile = os.path.join(d, ".cache", "kokosim-claude-design-profile")
            for name, line in (("lsof", "echo 1"), ("ps", f"echo '--user-data-dir={profile}'")):
                write(os.path.join(d, "bin", name), f"#!/bin/sh\n{line}\n")
                os.chmod(os.path.join(d, "bin", name), 0o755)
            env = dict(os.environ, HOME=d, FILL=fill, PATH=os.path.join(d, "bin") + os.pathsep + os.environ["PATH"])
            return subprocess.run([shutil.which("node"), "-r", os.path.join(d, "fast.js"), os.path.join(TOOLS, "stadium-auto", "chat.js"),
                                   "new", os.path.join(d, "prompt.md")], env=env, capture_output=True, text=True, timeout=30)

    def test_failure_before_sending_prints_no_url(self):
        r = self.new("0.1")
        self.assertEqual((r.returncode, r.stdout), (1, ""), r.stderr)
        self.assertIn("送信していない", r.stderr)

    def test_failure_after_sending_prints_the_url(self):
        r = self.new("1")
        self.assertEqual((r.returncode, r.stdout), (1, "https://claude.ai/chat/abc\n"), r.stderr)
        self.assertIn("応答が始まらない", r.stderr)


if __name__ == "__main__":
    unittest.main()
