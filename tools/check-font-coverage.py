#!/usr/bin/env python3
"""使っている字が、焼いたフォント（Assets/UI/Fonts/Generated/*.asset）に全部入っているかを Editor なしで調べる（issue #2307）。

ブラウザ版は足りない字を OS のフォントで代わりに描けず □ になる（Editor と Mac は代わりに描くので見ても気づけない）。
同じ検査の Unity 版は Assets/Editor/Tests/FontCoverageTests.cs（EditMode）だが、Unity CI はライセンス未登録で回っていない。
これは同じ規則を写した検査で、unity-ci（Assets・engine・data の変更で起動）と pre-push から回す。

使う字の集め方は Assets/Editor/FontAssetBuilder.cs の ProductionCharacterSet() と同じ:
  - ASCII 印字可能・ひらがな＋カタカナ全域・FontAssetBuilder.cs の Add("...") に書いた字
  - data/ の YAML の非 ASCII 文字すべて（コメント行は除く。空白・制御・絵文字＝サロゲートは拾わない）
  - 実行時コードの文字列（Assets の C# の "..."・UXML の text/label/tooltip。Editor/・*Shooter・*Probe・*Verifier・行コメントは除く）
  - engine/KokoSim.Engine の C# の文字列（画面に出る語がここにもある。行コメントは除く。obj/・bin/ は除く＝issue #2358）
元の書体（TTF）に字形が無い字（記号・絵文字）は焼けないので対象外（fontTools で TTF の cmap を引く）。
ただし書体ごとに「使っているのに字形が無い字」を警告で一覧する（明朝・ドットは記号の字形が少ない。どの書体で出しているかは人が見る）。

赤くなったら Unity の「KokoSim/Fonts/本番用の SDF を生成（採用書体・全語彙）」を回して焼き直す。

使い方: python3 tools/check-font-coverage.py [リポジトリの根]   終了コード 0＝欠けなし／1＝欠けあり（焼き直しが要る）／2＝実行できない（fontTools が無い・例外）
"""
import os
import re
import sys

FONTS = [
    "NotoSansJP-Regular", "NotoSansJP-Medium", "NotoSansJP-Bold",
    "ShipporiMinchoB1-Bold", "ShipporiMinchoB1-ExtraBold", "DotGothic16-Regular", "ZenMaruGothic-Black",
]
# 本文の書体。画面のコードに書いた字は、この書体に字形が無ければ必ず □ になる（FontCoverageTests と同じ）。
BODY_FONT = "NotoSansJP-Regular"
# 投球回の内部の印。画面では「整数＋小さな 1/3」に組み直す（FontCoverageTests と同じ除外）。
INTERNAL_MARKS = {"⅓", "⅔"}


LITERAL = re.compile(r'"((?:[^"\\]|\\.)*)"')


def is_text_char(c):
    o = ord(c)
    return o > 0x7E and not c.isspace() and not (0xD800 <= o <= 0xDFFF) and o <= 0xFFFF


def take(found, s, where):
    for c in s:
        if is_text_char(c):
            found.setdefault(c, []).append(where)


def scan_cs_literals(path, found, rel):
    """C# の文字列リテラルにある非 ASCII 文字を集める（行コメントは除く）。found は 字 → [場所…]。"""
    with open(path, encoding="utf-8", errors="replace") as fh:
        for no, line in enumerate(fh, 1):
            t = line.lstrip()
            if t.startswith("//"):
                continue
            cut = t.find(" //")
            if cut >= 0:
                t = t[:cut]
            for m in LITERAL.finditer(t):
                take(found, m.group(1), f"{rel}:{no}")


def ui_text_found(root):
    """FontAssetBuilder.UiTextCharacters と同じ規則で、実行時コードの文字列にある非 ASCII 文字を集める（字 → 場所）。"""
    found = {}
    assets = os.path.join(root, "Assets")
    for dirpath, _, files in os.walk(assets):
        for f in files:
            p = os.path.join(dirpath, f).replace("\\", "/")
            rel = os.path.relpath(p, root).replace("\\", "/")
            if f.endswith(".cs"):
                if "/Editor/" in "/" + rel or f.endswith(("Shooter.cs", "Probe.cs", "Verifier.cs")):
                    continue
                scan_cs_literals(p, found, rel)
            elif f.endswith(".uxml"):
                with open(p, encoding="utf-8", errors="replace") as fh:
                    for m in re.finditer(r'(?:text|label|tooltip)="([^"]*)"', fh.read()):
                        take(found, m.group(1), rel)
    return found


def engine_text_found(root):
    """engine/KokoSim.Engine の C# の文字列にある非 ASCII 文字（字 → 場所）。FontAssetBuilder.EngineTextCharacters と同じ規則。"""
    found = {}
    base = os.path.join(root, "engine", "KokoSim.Engine")
    for dirpath, dirs, files in os.walk(base):
        dirs[:] = [d for d in dirs if d not in ("obj", "bin")]
        for f in files:
            if f.endswith(".cs"):
                p = os.path.join(dirpath, f)
                scan_cs_literals(p, found, os.path.relpath(p, root).replace("\\", "/"))
    return found


def yaml_text_found(root):
    """data/ の YAML の非 ASCII 文字（字 → 場所）。コメント行（先頭が # ）は除く。"""
    found = {}
    data = os.path.join(root, "data")
    for dirpath, _, files in os.walk(data):
        for f in files:
            if f.endswith(".yaml"):
                p = os.path.join(dirpath, f)
                rel = os.path.relpath(p, root).replace("\\", "/")
                with open(p, encoding="utf-8", errors="replace") as fh:
                    for no, line in enumerate(fh, 1):
                        if line.lstrip().startswith("#"):
                            continue
                        take(found, line, f"{rel}:{no}")
    return found


def production_character_set(root):
    chars = set(chr(c) for c in range(0x20, 0x7F))            # ASCII 印字可能
    chars |= set(chr(c) for c in range(0x3040, 0x3100))       # ひらがな＋カタカナ全域
    with open(os.path.join(root, "Assets/Editor/FontAssetBuilder.cs"), encoding="utf-8") as fh:
        for m in re.finditer(r'Add\("((?:[^"\\]|\\.)*)"\)', fh.read()):
            chars |= set(m.group(1))                           # 記号・全角数字・検証用の固定文言
    chars |= set(yaml_text_found(root))
    chars |= set(ui_text_found(root))
    chars |= set(engine_text_found(root))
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


def locate(found, c, limit=2):
    return " / ".join(found.get(c, [])[:limit])


def main(argv=None):
    argv = sys.argv[1:] if argv is None else argv
    root = os.path.abspath(argv[0] if argv else os.path.join(os.path.dirname(__file__), ".."))
    try:
        from fontTools.ttLib import TTFont
    except ImportError:
        print("check-font-coverage: fontTools が無い（pip3 install fonttools）", file=sys.stderr)
        return 2

    required = production_character_set(root)
    ui_found = ui_text_found(root)
    where = {}
    for found in (ui_found, engine_text_found(root), yaml_text_found(root)):
        for c, locs in found.items():
            where.setdefault(c, []).extend(locs)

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
            for c in missing[:20]:
                print(f"    {c}(U+{ord(c):04X}) {locate(where, c)}")
        else:
            print(f"✓ {font}: 欠けなし（焼き済み {len(baked)} 字）")
        # 書体に字形が無い字は焼けない。その書体で出していれば □ になる（どの書体で出すかはここでは分からない＝警告だけ）。
        no_glyph = sorted(c for c in required if ord(c) not in cmap and c in where)
        if no_glyph and font != BODY_FONT:
            print(f"  ⚠ {font}: 使っているが字形が無い字が {len(no_glyph)} 字（この書体で出している所があれば □）: {''.join(no_glyph[:100])}")
            for c in no_glyph[:12]:
                print(f"      {c}(U+{ord(c):04X}) {locate(where, c, 1)}")

    body = TTFont(os.path.join(root, "Assets/UI/Fonts", BODY_FONT + ".ttf"), lazy=True).getBestCmap()
    no_glyph = sorted(c for c in set(ui_found) - INTERNAL_MARKS if ord(c) not in body)
    if no_glyph:
        ok = False
        print("✗ 画面のコードに、本文の書体に字形が無い字がある（ブラウザ版で必ず □ になる。別の字か絵にする）: "
              + " ".join(f"{c}(U+{ord(c):04X})" for c in no_glyph))

    if not ok:
        print("→ Unity の「KokoSim/Fonts/本番用の SDF を生成（採用書体・全語彙）」で焼き直す（issue #2307）")
        return 1
    return 0


def run():
    try:
        return main()
    except Exception as e:  # 例外を終了コード1（字が無い）と取り違えない
        print(f"check-font-coverage: 実行できない（{type(e).__name__}: {e}）", file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(run())
