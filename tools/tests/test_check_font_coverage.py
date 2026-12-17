#!/usr/bin/env python3
"""tools/check-font-coverage.py の集め方を固定する（issue #2358）。

使い方: python3 -m unittest discover -s tools/tests -v   （fontTools が要る＝pip3 install fonttools）
実フォント（Assets/UI/Fonts）を見るので、焼き直しが済んでいない状態では緑にならない。
"""
import importlib.util
import os
import shutil
import tempfile
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", ".."))

spec = importlib.util.spec_from_file_location("check_font_coverage", os.path.join(REPO, "tools", "check-font-coverage.py"))
cfc = importlib.util.module_from_spec(spec)
spec.loader.exec_module(cfc)

# どの書体にも字形があるが、焼いていない字（data/・Assets・engine のどこにも無い）。
UNBAKED = "鬱"


class FontCoverageCollectionTests(unittest.TestCase):
    def setUp(self):
        self.root = tempfile.mkdtemp()
        # 実フォントと画面のコードは本物を使う（読むだけ）。data/ と engine/ だけ差し替える。
        os.symlink(os.path.join(REPO, "Assets"), os.path.join(self.root, "Assets"))
        os.makedirs(os.path.join(self.root, "data"))
        os.makedirs(os.path.join(self.root, "engine", "KokoSim.Engine", "Sub"))

    def tearDown(self):
        shutil.rmtree(self.root)

    def write(self, rel, text):
        with open(os.path.join(self.root, rel), "w", encoding="utf-8") as fh:
            fh.write(text)

    def check(self):
        return cfc.main([self.root])

    def test_clean_root_is_green(self):
        self.assertEqual(0, self.check())

    def test_character_only_in_engine_string_turns_red(self):
        self.write("engine/KokoSim.Engine/Sub/Names.cs", f'class A {{ string S = "{UNBAKED}"; }}\n')
        self.assertEqual(1, self.check())

    def test_engine_line_comment_is_ignored(self):
        self.write("engine/KokoSim.Engine/Sub/Names.cs", f'// "{UNBAKED}"\nclass A {{ int X; /* x */ }} // "{UNBAKED}"\n')
        self.assertEqual(0, self.check())

    def test_engine_obj_directory_is_ignored(self):
        os.makedirs(os.path.join(self.root, "engine", "KokoSim.Engine", "obj"))
        self.write("engine/KokoSim.Engine/obj/Gen.cs", f'class A {{ string S = "{UNBAKED}"; }}\n')
        self.assertEqual(0, self.check())

    def test_symbol_in_yaml_value_turns_red(self):
        # 漢字・かな・CJK 記号・全角形の外の字（※ など）も拾う
        self.write("data/x.yaml", f"name: {UNBAKED}\n")
        self.assertEqual(1, self.check())

    def test_yaml_comment_line_is_ignored(self):
        self.write("data/x.yaml", f"# {UNBAKED}\n   # {UNBAKED}\nname: abc\n")
        self.assertEqual(0, self.check())

    def test_collectors_report_where_a_character_is(self):
        self.write("engine/KokoSim.Engine/Sub/Names.cs", f'class A {{\n  string S = "{UNBAKED}";\n}}\n')
        found = cfc.engine_text_found(self.root)
        self.assertEqual(["engine/KokoSim.Engine/Sub/Names.cs:2"], found[UNBAKED])

    def test_unexpected_exception_is_exit_code_2_not_1(self):
        # 実行できない（例外）と、字が無い（1）を取り違えない。pre-push が文言を分ける
        original = cfc.main
        cfc.main = lambda argv=None: 1 / 0
        try:
            self.assertEqual(2, cfc.run())
        finally:
            cfc.main = original


if __name__ == "__main__":
    unittest.main()
