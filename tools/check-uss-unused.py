#!/usr/bin/env python3
"""使われていない USS のクラスを洗い出す検査（issue #2650）。

USS の `.name` セレクタのうち、UXML の class・C# / 他ファイルの文字列に一度も現れないものを列挙する。
文字列連結で作る名前（"grade--" + g など）は、C# の文字列リテラルが `-` か `_` で終わるとき
その接頭辞を持つクラスを使用中とみなして落とす。
使い方: python3 tools/check-uss-unused.py [--list]   終了コード0=未使用なし／1=あり
"""
import re, sys, pathlib, collections
root = pathlib.Path(__file__).resolve().parent.parent
ASSETS = root / "Assets"
uss_files = [p for p in ASSETS.rglob("*.uss") if "Packages" not in p.parts and "Tests" not in p.parts]
sel_re = re.compile(r'\.(-?[A-Za-z_][A-Za-z0-9_-]*)')
def strip_comments(t): return re.sub(r'/\*.*?\*/', '', t, flags=re.S)
defined = collections.defaultdict(set)
for p in uss_files:
    t = strip_comments(p.read_text(encoding="utf-8"))
    # セレクタ部（{ の前）だけ。数値 (0.5) を拾わないよう selector 部のみ対象
    for m in re.finditer(r'([^{}]+)\{', t):
        for c in sel_re.findall(m.group(1)):
            defined[c].add(p.name)
text_files = [p for p in ASSETS.rglob("*") if p.suffix in (".uxml", ".cs", ".yaml", ".json", ".txt") and "Packages" not in p.parts]
text_files += [p for p in (root / "data").rglob("*.yaml")]
def strip_other(p):
    """コメントだけに名前が出るものを使用中と数えない（C# の // /* */・UXML の <!-- -->・YAML の # 行）。"""
    t = p.read_text(encoding="utf-8", errors="ignore")
    if p.suffix == ".cs":
        t = re.sub(r'/\*.*?\*/', '', t, flags=re.S)
        t = re.sub(r'(?m)^\s*//.*$|(?<=[;{}\s])//\s.*$', '', t)
    elif p.suffix == ".uxml":
        t = re.sub(r'<!--.*?-->', '', t, flags=re.S)
    elif p.suffix == ".yaml":
        t = re.sub(r'(?m)^\s*#.*$|\s#\s.*$', '', t)
    return t
blob = "\n".join(strip_other(p) for p in text_files)
tokens = set(re.findall(r'[A-Za-z_][A-Za-z0-9_-]*', blob))
prefixes = set(re.findall(r'"([A-Za-z_][A-Za-z0-9_-]*[-_])"', blob))
# 連結・補間で作る名前: "abc-" + x / "abc" + x / $"abc-{x}" の abc を接頭辞とみなす（C# のみ）
cs_blob = "\n".join(strip_other(p) for p in text_files if p.suffix == ".cs")
prefixes |= set(re.findall(r'"([A-Za-z_][A-Za-z0-9_-]*)"\s*\+', cs_blob))
prefixes |= set(re.findall(r'\$"[^"{]*?([A-Za-z_][A-Za-z0-9_-]*)\{', cs_blob))
# 接頭辞を配列で持ち、後ろに "-bar" 等を足す GameTelopView（種類ごとのクラス）
prefixes = {x for x in prefixes if len(x) >= 4 and re.search(r'[-_]', x)}
prefixes |= {"tl-pb-", "tl-gs-", "tl-tb-"}
# Unity 組み込みの要素のクラス（USS が上書きしているだけ）
BUILTIN = ("unity-",)
unused = []
for c in sorted(defined):
    if c.startswith(BUILTIN) or c in tokens: continue
    if any(c.startswith(pf) for pf in prefixes): continue
    unused.append(c)
if "--list" in sys.argv or unused:
    for c in unused: print(c, ",".join(sorted(defined[c])))
print(f"未使用のクラス: {len(unused)} / 定義 {len(defined)}", file=sys.stderr)
sys.exit(1 if unused else 0)
