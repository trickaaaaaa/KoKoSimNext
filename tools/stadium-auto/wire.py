#!/usr/bin/env python3
"""絵の OK が出た県の球場を、ゲームで使うように登録する。

    python3 tools/stadium-auto/wire.py kumamoto okinawa

data/stadiums.yaml の <県>_final に `model:`（と、無ければ `fence_height: 3.0`）を足し、
C#既定 Stadium.SummerFinals を yaml の値から書き直す（不変条件#4 の一致を手で合わせない）。登録済みの県に使っても変わらない。
"""
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
YAML = os.path.join(ROOT, "data", "stadiums.yaml")
CS = os.path.join(ROOT, "engine", "KokoSim.Engine", "Match", "Field", "Stadium.cs")
OWN = {"kita_hokkaido", "minami_hokkaido", "miyagi", "higashi_tokyo", "nishi_tokyo", "tokyo", "kanagawa", "hiroshima"}   # 個別のプロパティを持つ県


def read(p):
    with open(p, encoding="utf-8") as fh:
        return fh.read()


def write(p, s):
    with open(p + ".tmp", "w", encoding="utf-8") as fh:
        fh.write(s)
    os.replace(p + ".tmp", p)


def main():
    ids = {n: int(i) for i, n in re.findall(r"\{ *id: *(\d+), *name: *(\w+)", read(os.path.join(ROOT, "data", "prefectures.yaml")))}
    y = read(YAML)
    for pref in sys.argv[1:]:
        if pref not in ids or pref in OWN:
            sys.exit(f"登録できない県: {pref}")
        for ext in (".obj", ".mtl", ".seats.tsv"):
            if not os.path.exists(os.path.join(ROOT, "data", "stadiums", pref + ext)):
                sys.exit(f"取り込んだモデルが無い: {pref}{ext}")
        m = re.search(r"^  - id: %s_final\n((?:    .*\n)+)" % pref, y, re.M)
        b = m.group(1)
        if "fence_height:" not in b:
            b = re.sub(r"(    center: .*\n)", r"\1    fence_height: 3.0   # 資料に記載なし\n", b)
        if "model:" not in b:
            b += f"    model: {pref}\n"
        y = y[:m.start(1)] + b + y[m.end(1):]
    write(YAML, y)

    rows = []
    for name, body in re.findall(r"^  - id: (\w+)_final\n((?:    .*\n)+)", y, re.M):
        if name.endswith("_autumn") or name in OWN or "model:" not in body:
            continue
        d = {k: v.split("#")[0].strip() for k, v in re.findall(r"^    (\w+): *(.*)$", body, re.M)}
        soil = f'"{d["soil"]}"' if d.get("soil") else "null"
        rows.append((ids[name], f'        [{ids[name]}] = SummerFinal("{name}_final", "{d["name"]}", "{d["model"]}", '
                     f'{float(d["left"]):g}, {float(d.get("right", d["left"])):g}, {float(d["center"]):g}, {float(d["fence_height"]):g}, {soil}),\n'))
    c = read(CS)
    n, k = re.subn(r"(SummerFinals \{ get; \} = new Dictionary<int, Stadium>\n    \{\n).*?(    \};)",
                   lambda m: m.group(1) + "".join(r for _, r in sorted(rows)) + m.group(2), c, flags=re.S)
    if k != 1:
        sys.exit("Stadium.SummerFinals が見つからない")
    write(CS, n)
    print(f"登録済み {len(rows)} 県: " + " ".join(sorted(re.search(r'"(\w+)_final"', r).group(1) for _, r in rows)))


if __name__ == "__main__":
    main()
