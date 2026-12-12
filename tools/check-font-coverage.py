#!/usr/bin/env python3
"""使っている字が、焼いたフォント（Assets/UI/Fonts/Generated/*.asset）に全部入っているかを Editor なしで調べる（issue #2307）。

ブラウザ版は足りない字を OS のフォントで代わりに描けず □ になる（Editor と Mac は代わりに描くので見ても気づけない）。
同じ検査の Unity 版は Assets/Editor/Tests/FontCoverageTests.cs（EditMode）だが、Unity CI はライセンス未登録で回っていない。
これは同じ規則を写した検査で、engine の CI・Assets の CI・pre-push から回す。

使う字の集め方は Assets/Editor/FontAssetBuilder.cs の ProductionCharacterSet() と同じ:
  - ASCII 印字可能・ひらがな＋カタカナ全域・FontAssetBuilder.cs の Add("...") に書いた字
  - data/ の YAML の漢字・かな・CJK 記号・全角形（コメントも拾う＝余計に焼くだけで害は無い）
  - 実行時コードの文字列（Assets の C# の "..."・UXML の text/label/tooltip。Editor/・*Shooter・*Probe・*Verifier・行コメントは除く）
元の書体（TTF）に字形が無い字（記号・絵文字）は焼けないので対象外（fontTools で TTF の cmap を引く）。

赤くなったら Unity の「KokoSim/Fonts/本番用の SDF を生成（採用書体・全語彙）」を回して焼き直す。

使い方: python3 tools/check-font-coverage.py [リポジトリの根]   終了コード 0＝欠けなし／1＝欠けあり／2＝実行できない
"""
import os
import re
import sys

FONTS = [
    "NotoSansJP-Regular", "NotoSansJP-Medium", "NotoSansJP-Bold",
    "ShipporiMinchoB1-Bold", "ShipporiMinchoB1-ExtraBold", "DotGothic16-Regular",
]
# 本文の書体。画面のコードに書いた字は、この書体に字形が無ければ必ず □ になる（FontCoverageTests と同じ）。
BODY_FONT = "NotoSansJP-Regular"
# 投球回の内部の印。画面では「整数＋小さな 1/3」に組み直す（FontCoverageTests と同じ除外）。
INTERNAL_MARKS = {"⅓", "⅔"}


def in_data_range(c):
    o = ord(c)
    return (0x4E00 <= o <= 0x9FFF) or (0x3040 <= o <= 0x30FF) or (0x3000 <= o <= 0x303F) or (0xFF00 <= o <= 0xFFEF)


def ui_text_characters(root):
    """FontAssetBuilder.UiTextCharacters と同じ規則で、実行時コードの文字列にある非 ASCII 文字を集める。"""
    chars = set()

    def take(s):
        for c in s:
            if ord(c) > 0x7E and not c.isspace() and not (0xD800 <= ord(c) <= 0xDFFF) and not (ord(c) < 0x20) \
                    and ord(c) <= 0xFFFF:
                chars.add(c)

    literal = re.compile(r'"((?:[^"\\]|\\.)*)"')
    assets = os.path.join(root, "Assets")
    for dirpath, _, files in os.walk(assets):
        for f in files:
            p = os.path.join(dirpath, f).replace("\\", "/")
            if f.endswith(".cs"):
                rel = "/" + os.path.relpath(p, root).replace("\\", "/")
                if "/Editor/" in rel or f.endswith(("Shooter.cs", "Probe.cs", "Verifier.cs")):
                    continue
                with open(p, encoding="utf-8", errors="replace") as fh:
                    for line in fh:
                        t = line.lstrip()
                        if t.startswith("//"):
                            continue
                        cut = t.find(" //")
                        if cut >= 0:
                            t = t[:cut]
                        for m in literal.finditer(t):
                            take(m.group(1))
            elif f.endswith(".uxml"):
                with open(p, encoding="utf-8", errors="replace") as fh:
                    for m in re.finditer(r'(?:text|label|tooltip)="([^"]*)"', fh.read()):
                        take(m.group(1))
    return chars


def production_character_set(root):
    chars = set(chr(c) for c in range(0x20, 0x7F))            # ASCII 印字可能
    chars |= set(chr(c) for c in range(0x3040, 0x3100))       # ひらがな＋カタカナ全域
    with open(os.path.join(root, "Assets/Editor/FontAssetBuilder.cs"), encoding="utf-8") as fh:
        for m in re.finditer(r'Add\("((?:[^"\\]|\\.)*)"\)', fh.read()):
            chars |= set(m.group(1))                           # 記号・全角数字・検証用の固定文言
    data = os.path.join(root, "data")
    for dirpath, _, files in os.walk(data):
        for f in files:
            if f.endswith(".yaml"):
                with open(os.path.join(dirpath, f), encoding="utf-8", errors="replace") as fh:
                    chars |= {c for c in fh.read() if in_data_range(c)}
    chars |= ui_text_characters(root)
    return {c for c in chars if not c.isspace()}


def baked_characters(asset_path):
    baked = set()
    with open(asset_path, encoding="utf-8", errors="replace") as fh:
        for line in fh:
            s = line.strip()
            if s.startswith("m_Unicode:"):
                try:
                    baked.add(chr(int(s.split(":", 1)[1])))
                except ValueError:
                    pass
    return baked


def main():
    root = os.path.abspath(sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(__file__), ".."))
    try:
        from fontTools.ttLib import TTFont
    except ImportError:
        print("check-font-coverage: fontTools が無い（pip install fonttools）", file=sys.stderr)
        return 2

    required = production_character_set(root)
    ok = True
    for font in FONTS:
        ttf = os.path.join(root, "Assets/UI/Fonts", font + ".ttf")
        asset = os.path.join(root, "Assets/UI/Fonts/Generated", font + ".asset")
        if not os.path.exists(ttf) or not os.path.exists(asset):
            print(f"✗ {font}: TTF か SDF が無い（{ttf} / {asset}）")
            ok = False
            continue
        cmap = TTFont(ttf, lazy=True).getBestCmap()
        baked = baked_characters(asset)
        missing = sorted(c for c in required if c not in baked and ord(c) in cmap)
        if missing:
            ok = False
            print(f"✗ {font}: 焼かれていない字が {len(missing)} 字（ブラウザ版で □ になる）: {''.join(missing[:200])}")
        else:
            print(f"✓ {font}: 欠けなし（焼き済み {len(baked)} 字）")

    body = TTFont(os.path.join(root, "Assets/UI/Fonts", BODY_FONT + ".ttf"), lazy=True).getBestCmap()
    no_glyph = sorted(c for c in ui_text_characters(root) - INTERNAL_MARKS if ord(c) not in body)
    if no_glyph:
        ok = False
        print("✗ 画面のコードに、本文の書体に字形が無い字がある（ブラウザ版で必ず □ になる。別の字か絵にする）: "
              + " ".join(f"{c}(U+{ord(c):04X})" for c in no_glyph))

    if not ok:
        print("→ Unity の「KokoSim/Fonts/本番用の SDF を生成（採用書体・全語彙）」で焼き直す（issue #2307）")
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
