import importlib.util
import pathlib
import unittest

SPEC = importlib.util.spec_from_file_location(
    "check_ui_text_tiers", pathlib.Path(__file__).resolve().parent.parent / "check-ui-text-tiers.py")
M = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(M)


class CheckUiTextTiersTests(unittest.TestCase):
    def test_the_repository_uses_only_the_two_text_colours(self):
        self.assertEqual({f: bad for f, bad in M.scan().items() if bad}, {})

    def test_faint_gray_and_per_screen_names_are_found(self):
        self.assertEqual(M.uss(".a { color: var(--tx-3); }"), [".a: --tx-3"])
        self.assertEqual(M.uss(".a { color: var(--color-muted); }"), [".a: --color-muted"])

    def test_black_secondary_and_other_properties_pass(self):
        self.assertEqual(M.uss(".a { color: var(--tx-1); } .b { color: var(--tx-2); } .c { background-color: var(--tx-3); }"), [])
        self.assertEqual(M.uss("/* .a { color: var(--tx-3); } */ .b { border-top-color: var(--color-faint); }"), [])

    def test_disabled_and_missing_data_may_be_faint_but_not_with_a_per_screen_name(self):
        self.assertEqual(M.uss(".b:disabled { color: var(--tx-3); } .pa-dim .v { color: var(--sbk-mute-soft); }"), [])
        self.assertEqual(M.uss(".pm-cta--off { color: var(--color-faint); }"), [])
        self.assertEqual(len(M.uss(".row--off .name { color: var(--color-faint); }")), 1)
        self.assertEqual(M.uss(".sx-btn:disabled .sx-btn__t { color: var(--sbk-mute-soft); } .sx-brow--used .sx-brow__name { color: var(--sbk-mute-soft); }"), [])
        self.assertEqual(len(M.uss(".b:disabled .name { color: var(--tx-3); }")), 1)
        self.assertEqual(len(M.uss(".b:disabled, .c { color: var(--tx-3); }")), 1)
        self.assertEqual(len(M.uss(".b:disabled { color: var(--sbk-sub); }")), 1)


if __name__ == "__main__":
    unittest.main()
