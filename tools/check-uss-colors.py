#!/usr/bin/env python3
"""USS の色の直書きを数える（issue #2651・UI原則⑤）。

tokens.uss に同じ値の変数があるのに var(--…) を通さず色を書いている行を探す。
  python3 tools/check-uss-colors.py            # 同じ値のトークンがある直書き＝0 でなければ終了コード1
  python3 tools/check-uss-colors.py --all      # 固有の色（トークン無し）も一覧に出す（終了コードは変えない）
変数の定義（--x: …。行の途中も含む）・コメント・url() は数えない。tokens.uss は定義の置き場なので対象外。
.sbk 内で値が変わる変数があるので、替える先は値でなく役割で選ぶこと。
役割が違うのに値がたまたまトークンと同じ固有の色は、その行に /* uss-color-ok: 理由 */ と書けば数えない（借用を避けるため）。
2か所以上で使う固有の色は tokens.uss に役割の名前を付ける。
"""
import re, sys, pathlib

ROOT = pathlib.Path(__file__).resolve().parent.parent
UI = ROOT / "Assets" / "UI"
COLOR = re.compile(r"#[0-9A-Fa-f]{8}\b|#[0-9A-Fa-f]{6}\b|#[0-9A-Fa-f]{3,4}\b|rgba?\([^)]*\)")

def norm(c):
    c = c.strip().lower()
    if c.startswith("#"):
        h = c[1:]
        if len(h) in (3, 4):
            h = "".join(ch * 2 for ch in h)
        return "#" + h
    return re.sub(r"\s+", "", c)

def strip_comments(text):
    return re.sub(r"/\*.*?\*/", lambda m: re.sub(r"[^\n]", " ", m.group(0)), text, flags=re.S)

def token_map():
    text = strip_comments((UI / "tokens.uss").read_text(encoding="utf-8"))
    m = {}
    for name, val in re.findall(r"(--[a-z0-9-]+)\s*:\s*([^;]+);", text):
        v = val.strip()
        if COLOR.fullmatch(v):
            m.setdefault(norm(v), []).append(name)
    return m

def scan(tokens):
    hits = []
    for f in sorted(UI.rglob("*.uss")):
        if f.name == "tokens.uss":
            continue
        raw = f.read_text(encoding="utf-8")
        raw_lines = raw.splitlines()
        text = strip_comments(raw)
        for i, line in enumerate(text.splitlines(), 1):
            if "uss-color-ok" in raw_lines[i - 1]:
                continue
            if re.match(r"\s*--[a-z0-9-]+\s*:", line):
                continue
            line2 = re.sub(r"url\([^)]*\)", "", line)
            # C# が CustomStyleProperty で読む値（--face-ring: #… など）は var() を通せるか保証が無いので数えない
            line2 = re.sub(r"--[a-z0-9-]+\s*:\s*[^;}]*", "", line2)
            for c in COLOR.findall(line2):
                n = norm(c)
                if n in ("#00000000", "rgba(0,0,0,0)"):
                    continue
                hits.append((f.relative_to(ROOT), i, c, tokens.get(n, [])))
    return hits

def main():
    hits = scan(token_map())
    with_token = [h for h in hits if h[3]]
    if "--all" in sys.argv:
        for f, i, c, t in hits:
            print(f"{f}:{i}: {c} {'-> ' + ' / '.join(t) if t else '(固有)'}")
    print(f"直書き {len(hits)} か所・同じ値のトークンがある {len(with_token)} か所")
    if with_token and "--all" not in sys.argv:
        for f, i, c, t in with_token:
            print(f"{f}:{i}: {c} -> {' / '.join(t)}")
        return 1
    return 0

if __name__ == "__main__":
    sys.exit(main())
