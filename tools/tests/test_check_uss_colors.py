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

    def test_color_ok_marker_skips_line(self):
        import tempfile
        d = pathlib.Path(tempfile.mkdtemp()); (d / "a.uss").write_text(
            ".a { color: #1D1B18; } /* uss-color-ok: 別の役割 */\n.b { color: #1D1B18; }\n", encoding="utf-8")
        old = M.UI, M.ROOT
        M.UI, M.ROOT = d, d
        try:
            hits = M.scan({"#1d1b18": ["--tb-ink"]})
        finally:
            M.UI, M.ROOT = old
        self.assertEqual([h[1] for h in hits], [2])


if __name__ == "__main__":
    unittest.main()
