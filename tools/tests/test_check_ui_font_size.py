import importlib.util
import pathlib
import tempfile
import unittest

SPEC = importlib.util.spec_from_file_location(
    "check_ui_font_size", pathlib.Path(__file__).resolve().parent.parent / "check-ui-font-size.py")
M = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(M)


class CheckUiFontSizeTests(unittest.TestCase):
    def test_the_repository_has_no_small_text(self):
        self.assertEqual(M.scan(), [])

    def test_small_text_is_found(self):
        self.assertEqual(M.uss(".a { font-size: 13px; }"), [".a: font-size 13px"])
        self.assertEqual(M.uss(":root { --sbk-fs-cap: 12px; }"), ["--sbk-fs-cap: 12px"])
        self.assertEqual(M.cs("x.style.fontSize = 13;"), ["fontSize = 13"])

    def test_fourteen_and_unrelated_values_pass(self):
        self.assertEqual(M.uss(".a { font-size: 14px; } /* font-size: 9px */ :root { --card-offset: 2px; --offs: 3px; }"), [])

    def test_exceptions_match_the_whole_selector(self):
        self.assertEqual(M.uss(".grade-chip--sm .grade-chip__u { font-size: 12px; }"), [])
        self.assertEqual(len(M.uss(".x .grade-chip--sm .grade-chip__u { font-size: 12px; }")), 1)
        self.assertEqual(len(M.uss(".grade-chip--sm .grade-chip__u, .b { font-size: 12px; }")), 1)

    def test_debug_and_editor_code_is_not_checked(self):
        d = pathlib.Path(tempfile.mkdtemp())
        for p in ("KokoSim/Debug/Hud.cs", "Editor/Tool.cs", "KokoSim/Match/Panel.cs"):
            (d / p).parent.mkdir(parents=True, exist_ok=True)
            (d / p).write_text("s.fontSize = 10;", encoding="utf-8")
        self.assertEqual([f for f, _ in M.scan(d)], ["KokoSim/Match/Panel.cs"])


if __name__ == "__main__":
    unittest.main()
