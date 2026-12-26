#!/usr/bin/env python3
"""文字の大きさが指定値で14px未満の所を探す（issue #2836・UI原則「文字は最低14px」）。

  python3 tools/check-ui-font-size.py     # 1か所でもあれば一覧を出して終了コード1
見る所: USS の font-size／USS の文字サイズの変数（--fs-… など）／C# の直書き `fontSize = N`。
見ない所: デバッグ表示・エディタ拡張・テスト・試合の2D俯瞰（デバッグのトグル）。
例外（ALLOWED）を足すときはオーナーの決定を添える。
"""
import pathlib
import re
import sys

ASSETS = pathlib.Path(__file__).resolve().parent.parent / "Assets"
FLOOR = 14.0
# 学年札の「年」＝12px（主役は数字のほう）
ALLOWED = {".grade-chip--sm .grade-chip__u", ".grade-chip--md .grade-chip__u"}
RULE = re.compile(r"([^{}]+)\{([^{}]*)\}")
SIZE = re.compile(r"font-size\s*:\s*([0-9.]+)\s*px")
TOKEN = re.compile(r"(--(?:[a-z0-9]+-)*fs(?:-[a-z0-9]+)*)\s*:\s*([0-9.]+)\s*px")
CODE = re.compile(r"\bfontSize\s*=\s*([0-9]+(?:\.[0-9]+)?)f?\s*[;*]")


def uss(text):
    text = re.sub(r"/\*.*?\*/", "", text, flags=re.S)
    bad = [f"{name}: {v}px" for name, v in TOKEN.findall(text) if float(v) < FLOOR]
    for sel, body in RULE.findall(text):
        names = [" ".join(s.split()) for s in sel.split(",")]
        if all(n in ALLOWED for n in names):
            continue
        bad += [f"{', '.join(names)}: font-size {v}px" for v in SIZE.findall(body) if float(v) < FLOOR]
    return bad


def cs(text):
    return [f"fontSize = {v}" for v in CODE.findall(text) if float(v) < FLOOR]


def scan(root=None):
    root = root or ASSETS
    hits = []
    for f in sorted(root.rglob("*.uss")):
        hits += [(str(f.relative_to(root)), h) for h in uss(f.read_text(encoding="utf-8"))]
    for f in sorted(root.rglob("*.cs")):
        rel = f.relative_to(root)
        if {"Debug", "Editor"} & set(rel.parts) or rel.name == "Match2DPlaybackElement.cs":
            continue
        hits += [(str(rel), h) for h in cs(f.read_text(encoding="utf-8", errors="replace"))]
    return hits


if __name__ == "__main__":
    found = scan()
    for f, h in found:
        print(f"{f}: {h}")
    print(f"14px未満の文字 {len(found)} か所")
    sys.exit(1 if found else 0)
