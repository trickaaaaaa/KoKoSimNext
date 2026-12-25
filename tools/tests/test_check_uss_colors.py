import importlib.util, pathlib, unittest

SPEC = importlib.util.spec_from_file_location(
    "check_uss_colors", pathlib.Path(__file__).resolve().parent.parent / "check-uss-colors.py")
M = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(M)


class CheckUssColorsTests(unittest.TestCase):
    def test_norm_expands_short_hex_and_lowercases(self):
        self.assertEqual(M.norm("#FFF"), "#ffffff")
        self.assertEqual(M.norm("rgba(1, 2, 3, 0.5)"), "rgba(1,2,3,0.5)")

    def test_no_hardcoded_color_with_a_matching_token(self):
        # 同じ値のトークンがあるのに直書きしている行が 0（issue #2651・UI原則⑤）
        hits = [h for h in M.scan(M.token_map()) if h[3]]
        self.assertEqual(hits, [], "\n".join(f"{f}:{i}: {c} -> {t}" for f, i, c, t in hits))


if __name__ == "__main__":
    unittest.main()
