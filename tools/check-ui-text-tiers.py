#!/usr/bin/env python3
"""文字の色が「黒（--tx-1）」と「脇役の灰色（--tx-2）」以外の灰色になっている所を探す（issue #3445・文字の強弱）。

  python3 tools/check-ui-text-tiers.py    # 1か所でもあれば一覧を出して終了コード1

文字は3段: 主役＝太字・黒／本文＝中太・黒／脇役＝標準・灰色。薄い灰色は白地で 4.5:1 に届かないので、文字には使わない。
見る所: USS の `color: var(--…)`。薄い灰色（LIGHT）と、画面ごとの別名（ALIAS）を数える。
ALLOWED: 薄くしてよいもの（使えない項目・データが足りない値・絵の記号）。足すときは理由を添える。
"""
import pathlib
import re
import sys

UI = pathlib.Path(__file__).resolve().parent.parent / "Assets" / "UI"
LIGHT = {"tx-3", "day-tx-3", "color-faint", "sbk-mute", "sbk-mute-soft", "hm-tx-3", "hm-tx-4", "pa-mute", "pa-faint", "mr-muted"}
ALIAS = {"color-muted", "day-tx-2", "sbk-sub", "sbk-info", "hm-tx-2", "hm-tx-label", "ms-tx-2", "ms-tx-3", "pa-sub", "pa-label"}
RULE = re.compile(r"([^{}]+)\{([^{}]*)\}")
COLOR = re.compile(r"(?<![-\w])color\s*:\s*var\(--([a-z0-9-]+)\)")

ALLOWED = [re.compile(p) for p in (
    r"--dim\b", r"\.pa-dim ", r"--thin ",                       # データが足りない値（選手分析）
    r":disabled( \.sx-btn__t)?$", r"--used \.sx-brow__name$", r"--out$", r"--off( \.tcard__name)?$", r"__btn--full",   # 使えない項目
    r"__x$", r"__del$", r"-arrow$", r"__icon$", r"-star$",      # 絵の記号（×・矢印・星）
    r"--empty$",                                                 # 空のマス
)]


def uss(text):
    """薄い灰色・別名を文字の色に使っている所（セレクタ: 変数）。"""
    text = re.sub(r"/\*.*?\*/", "", text, flags=re.S)
    bad = []
    for sel, body in RULE.findall(text):
        name = " ".join(sel.split())
        for v in COLOR.findall(body):
            if v in ALIAS or (v in LIGHT and not all(any(a.search(s.strip()) for a in ALLOWED) for s in name.split(","))):
                bad.append(f"{name}: --{v}")
    return bad


def scan(root=None):
    root = root or UI
    return {str(f.relative_to(root)): uss(f.read_text(encoding="utf-8")) for f in sorted(root.rglob("*.uss"))}


if __name__ == "__main__":
    result = {f: bad for f, bad in scan().items() if bad}
    for f, bad in result.items():
        print(f"{f}: {len(bad)} か所")
        for b in bad:
            print(f"  {b}")
    print(f"黒と脇役の灰色のほかの灰色 {sum(map(len, result.values()))} か所")
    sys.exit(1 if result else 0)
