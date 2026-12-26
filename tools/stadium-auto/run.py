#!/usr/bin/env python3
"""県の決勝球場の3Dモデルを、依頼文づくりから data/stadiums/ への取り込みまで自動で通す。

    python3 tools/stadium-auto/run.py yamagata                     # 新しく作る（1球場15〜30分）
    python3 tools/stadium-auto/run.py akita --chat <チャットのURL>  # 既にあるチャットの最新のファイルから続ける
    python3 tools/stadium-auto/run.py akita --note "屋根を低く"     # 前回のチャットに手直しを頼んで取り込み直す

流れ: 依頼文（prompt.template.md ＋ features/<県>.md ＋ data/stadiums.yaml の寸法）
  → claude.ai の「デザイン」で作らせる（chat.js）→ 測る（check.py）→ NG はその行をそのまま手直しに出す（最大 --retries 回）
  → tools/stadium-import.py で変換 → Blender で絵を描く（out/stadium/auto/<県>/sheet.png）

人がやること: 最初の1回のログイン（`node tools/stadium-auto/chat.js login`）と、sheet.png を見て OK かを決めること。
OK が出たら wire.py で登録する（README.md）。
"""
import argparse
import json
import math
import os
import re
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
PREF_JA = dict(zip(
    "aomori iwate miyagi akita yamagata fukushima ibaraki tochigi gunma saitama chiba tokyo kanagawa niigata toyama "
    "ishikawa fukui yamanashi nagano gifu shizuoka aichi mie shiga kyoto osaka hyogo nara wakayama tottori shimane "
    "okayama hiroshima yamaguchi tokushima kagawa ehime kochi fukuoka saga nagasaki kumamoto oita miyazaki kagoshima "
    "okinawa".split(),
    "青森 岩手 宮城 秋田 山形 福島 茨城 栃木 群馬 埼玉 千葉 東京 神奈川 新潟 富山 石川 福井 山梨 長野 岐阜 静岡 愛知 三重 滋賀 "
    "京都 大阪 兵庫 奈良 和歌山 鳥取 島根 岡山 広島 山口 徳島 香川 愛媛 高知 福岡 佐賀 長崎 熊本 大分 宮崎 鹿児島 沖縄".split()))


def venue(pref):
    """data/stadiums.yaml の <県>_final を読む（1項目1行の書き方だけを読む）。"""
    text = open(os.path.join(ROOT, "data", "stadiums.yaml"), encoding="utf-8").read()
    m = re.search(r"^  - id: %s_final\n((?:    .*\n)+)" % re.escape(pref), text, re.M)
    if not m:
        sys.exit(f"data/stadiums.yaml に {pref}_final が無い")
    d = {k: v.split("#")[0].strip() for k, v in re.findall(r"^    (\w+): *(.*)$", m.group(1), re.M)}
    left = float(d["left"])
    return dict(name=d["name"], left=left, right=float(d.get("right", left)), center=float(d["center"]),
                fence=float(d.get("fence_height", 3.0)))


def build_prompt(pref, v, fence):
    feat = os.path.join(HERE, "features", pref + ".md")
    if not os.path.exists(feat):
        sys.exit(f"球場の特徴のファイルが無い: {feat}\n先に実物を調べて書く（features/akita.md が見本。出典も残す）")
    features = re.sub(r"<!--.*?-->\s*", "", open(feat, encoding="utf-8").read(), flags=re.S).strip()
    l, r, c = v["left"], v["right"], v["center"]
    if l == r:
        formula = f"r(θ) = {l:g} + {c - l:g}·cos(2θ)"
    else:
        formula = f"左右別の式（θ≦0 のレフト側は r(θ) = {l:g} + {c - l:g}·cos(2θ)、θ≧0 のライト側は r(θ) = {r:g} + {c - r:g}·cos(2θ)）"
    at = lambda deg, w: w + (c - w) * math.cos(math.radians(2 * deg))
    checks = "、".join(f"θ={d:+g}° で {at(d, l if d < 0 else r):.2f}m" for d in (-45, -30, -22.5, 0, 22.5, 30, 45))
    out = open(os.path.join(HERE, "prompt.template.md"), encoding="utf-8").read()
    for k, val in dict(NAME=v["name"], PREF=PREF_JA[pref], MODEL=pref, FENCE_FORMULA=formula, FENCE_CHECKS=checks,
                       FENCE_H=f"{fence:g}", FEATURES=features).items():
        out = out.replace("{{%s}}" % k, val)
    if "{{" in out:
        sys.exit("依頼文に埋め残しがある")
    return out


STATE = None   # main が決める。chat.js が失敗しても、チャットの URL が分かっていれば残す


def chat(*args):
    p = subprocess.run(["node", os.path.join(HERE, "chat.js"), *args], stdout=subprocess.PIPE, text=True)
    if p.returncode:
        urls = [l for l in p.stdout.splitlines() if re.match(r"https://claude\.ai/chat/", l)]
        if STATE and urls and args[0] == "new":
            write(STATE, json.dumps(dict(chat=urls[0])))
            print("チャット（失敗したが送信済み）:", urls[0], flush=True)
        sys.exit(p.returncode)
    return p.stdout.strip().splitlines()[-1]


def write(path, text):
    with open(path, "w", encoding="utf-8") as fh:
        fh.write(text)
    return path


def sheet(obj, out):
    """取り込んだあとの球場を4つの構図で描いて1枚に並べる。"""
    log = subprocess.run(["blender", "--background", "--python", os.path.join(ROOT, "tools", "stadium-preview.py"),
                          "--", obj, os.path.join(out, "shot"), "1280"], stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True).stdout
    from PIL import Image
    w, h = 900, 506
    img = Image.new("RGB", (w * 2, h * 2))
    for i, k in enumerate(("wide", "iso", "duelwide", "duel")):
        f = os.path.join(out, f"shot-{k}.png")
        if f"wrote {f}" not in log:
            sys.exit("プレビューを描けない:\n" + log[-1500:])
        img.paste(Image.open(f).convert("RGB").resize((w, h)), (i % 2 * w, i // 2 * h))
    path = os.path.join(out, "sheet.png")
    img.save(path)
    return path


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("pref", help="県の英名（data/stadiums.yaml の <県>_final の <県>）")
    ap.add_argument("--chat", help="既にあるチャットのURL（作らずに最新のファイルから続ける）")
    ap.add_argument("--note", help="前回のチャット（または --chat）に出す手直しの内容")
    ap.add_argument("--retries", type=int, default=2, help="検査で落ちたときに手直しを頼む回数")
    ap.add_argument("--minutes", type=int, default=40, help="1回の応答を待つ上限")
    ap.add_argument("--fence-h", type=float, help="モデルのフェンス高（省略時は yaml の値、無ければ 3.0）")
    ap.add_argument("--sheet-only", action="store_true", help="取り込み済みの球場の確認用の絵（sheet.png）だけを描き直す")
    ap.add_argument("--prompt-only", action="store_true", help="依頼文を書き出すだけ")
    a = ap.parse_args()
    v = venue(a.pref)
    fence = a.fence_h or v["fence"]
    out = os.path.join(ROOT, "out", "stadium", "auto", a.pref)
    os.makedirs(out, exist_ok=True)
    state = os.path.join(out, "state.json")
    global STATE
    STATE = state

    if a.sheet_only:
        base = os.path.join(ROOT, "data", "stadiums", a.pref)
        print("絵:", sheet(base + ".obj", out))
        return

    url = a.chat
    if a.note and not url:
        if not os.path.exists(state):
            sys.exit("前回のチャットが分からない。--chat で URL を渡す")
        url = json.load(open(state))["chat"]
    if not url or a.prompt_only:
        prompt = write(os.path.join(out, "prompt.md"), build_prompt(a.pref, v, fence))
        print("依頼文:", prompt, flush=True)
        if a.prompt_only:
            return
        url = chat("new", prompt)
    write(state, json.dumps(dict(chat=url)))
    print("チャット:", url, flush=True)
    keep = "\n\n書いていない所の形・寸法・部位の名前・色は変えず、同じファイル名の OBJ と MTL を書き出し直してください。質問はせず最後まで進めてください。\n"
    if a.note:
        chat("reply", url, write(os.path.join(out, "revise.md"), a.note + keep))

    obj = os.path.join(out, f"{a.pref}-stadium.obj")
    for n in range(a.retries + 1):
        chat("wait", url, str(a.minutes * 60))
        chat("fetch", url, a.pref, out)
        r = subprocess.run([sys.executable, "-I", os.path.join(HERE, "check.py"), obj, *(str(x) for x in (v["left"], v["right"], v["center"], fence))],
                           stdout=subprocess.PIPE, text=True)
        print(r.stdout, flush=True)
        if r.returncode == 0:
            break
        ng = [l[2:].strip() for l in r.stdout.splitlines() if l.startswith("NG")]
        if not ng or n == a.retries:
            sys.exit("検査に通らなかった。チャットを見て --note で直す")
        chat("reply", url, write(os.path.join(out, "revise.md"),
             "書き出された OBJ を測ったところ、次の項目が指定と違いました。直してください。\n\n" + "\n".join("- " + l for l in ng) + keep))

    base = os.path.join(ROOT, "data", "stadiums", a.pref)
    size = ["--wing", f"{v['left']:g}"] if v["left"] == v["right"] else ["--left", f"{v['left']:g}", "--right", f"{v['right']:g}"]
    subprocess.run([sys.executable, "-I", os.path.join(ROOT, "tools", "stadium-import.py"), obj, base, *size,
                    "--center", f"{v['center']:g}", "--mtl-color", "srgb"], check=True)
    print("絵:", sheet(base + ".obj", out))
    print(f"残り: {out}/sheet.png を見てもらい、OK なら python3 tools/stadium-auto/wire.py {a.pref}")


if __name__ == "__main__":
    main()
