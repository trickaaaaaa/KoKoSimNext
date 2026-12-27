#!/usr/bin/env python3
"""tokens.uss などで定義した USS 変数のうち、どこからも参照されないものを列挙する（issue #3030）。
使い方: python3 tools/find-unused-uss-vars.py [--fail]   参照ゼロがあれば --fail で終了コード1。
参照とみなすもの: Assets 配下の uss/uxml/cs/tss/asset 内の `var(--名前)`、または文字列としての `--名前`（C# の CustomStyleProperty など）。
コメント内の名前と定義だけの行（`--名前: 値;`）は数えない。
"""
import re, sys, pathlib

root = pathlib.Path(__file__).resolve().parent.parent
assets = root / "Assets"
exts = {".uss", ".uxml", ".cs", ".tss", ".asset"}
files = [p for p in assets.rglob("*") if p.suffix in exts and "Plugins" not in p.parts]
def strip_comments(p, t):
    """コメント内の名前は参照に数えない（USS は /* */、C# は // と /* */、UXML は <!-- -->）。"""
    t = re.sub(r"/\*.*?\*/", "", t, flags=re.S)
    if p.suffix == ".cs":
        t = re.sub(r"(?m)//.*$", "", t)
    if p.suffix == ".uxml":
        t = re.sub(r"<!--.*?-->", "", t, flags=re.S)
    return t

texts = {p: strip_comments(p, p.read_text(encoding="utf-8", errors="ignore")) for p in files}

defn = re.compile(r"(--[A-Za-z0-9_-]+)\s*:")
tokens = root / "Assets/UI/tokens.uss"
defined = []
for m in defn.finditer(texts[tokens]):
    if m.group(1) not in defined:
        defined.append(m.group(1))

unused = []
for name in defined:
    pat = re.compile(re.escape(name) + r"(?![A-Za-z0-9_-])(?!\s*:)")
    if not any(pat.search(t) for t in texts.values()):
        unused.append(name)

print(f"定義 {len(defined)} 個のうち参照ゼロ {len(unused)} 個")
for n in unused:
    print("  " + n)
sys.exit(1 if unused and "--fail" in sys.argv else 0)
