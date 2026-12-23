#!/usr/bin/env python3
"""外野の芝生席に、観客が座る列を足す（<名前>.seats.tsv の末尾に *_lawn の行を書く）。

  python3 tools/stadium-lawn-seats.py data/stadiums/akita.obj [...]

stadium-import.py は平らな座面しか列にしない＝斜面の芝生席は無人になっていた。ここでは取り込み済みの OBJ から
外野スタンドの芝の面を拾い、本塁からの光線で前縁・後縁を測り、フェンスに沿った列（奥行き ROW_PITCH ごと）を並べる。
既にある列（座席・段）の近くには置かない。何度実行しても同じ結果（*_lawn の行は毎回作り直す）。
行は必ず末尾に足す＝既存の席の番号（DuelCrowdBaker の抽選の種）を動かさない。stadium-import.py も最後に呼ぶ。
"""
import collections
import math
import os
import re
import sys

GRASS = re.compile(r"lawn|grass|berm|turf|bank_g")
GROUPS = ("stand_outfield_left", "stand_outfield_right", "wing_berm")
STEP_DEG, SEGMENT = 0.5, 4          # 光線の刻みと、1行にまとめる本数（2°ごと）
FRONT_M, BACK_M = 0.9, 0.6          # 芝の前縁・後縁から空ける幅
ROW_PITCH = 1.35                    # 列の間隔（地面に座るので座席より広い）
CLEAR_M = 0.9                       # 既にある列からこの距離には置かない
TREAD, BACK_IN = 0.72, 0.22
JITTER_M = 0.40                     # 列の前後のばらけ（±）。揃うと縦横の筋に見える
SIT_DROP = 0.36                     # DuelCrowdBaker は踏面+0.40m に腰を置く＝踏面を下げて芝に座らせる


def grass_triangles(obj):
    V, tris, g, m = [], [], "", ""
    for l in open(obj):
        if l.startswith("v "):
            V.append(tuple(map(float, l.split()[1:4])))
        elif l.startswith("o "):
            g = l[2:].strip()
        elif l.startswith("usemtl "):
            m = l[7:].strip()
        elif l.startswith("f ") and g in GROUPS and GRASS.search(m):
            p = [V[int(t.split("/")[0]) - 1] for t in l.split()[1:4]]
            u = [p[1][k] - p[0][k] for k in range(3)]
            w = [p[2][k] - p[0][k] for k in range(3)]
            ny = u[2] * w[0] - u[0] * w[2]
            ln = math.sqrt((u[1] * w[2] - u[2] * w[1]) ** 2 + ny * ny + (u[0] * w[1] - u[1] * w[0]) ** 2)
            if ln > 1e-9 and ny / ln > 0.6:
                tris.append(p)
    return tris


def spans(tris):
    """方位（整数番号）→ [(距離0, 高さ0, 距離1, 高さ1)]（光線が芝の三角形を横切る区間）。"""
    out = collections.defaultdict(list)
    for p in tris:
        ths = [math.degrees(math.atan2(q[0], q[2])) for q in p]
        if max(ths) - min(ths) > 180:
            continue                        # 本塁の真後ろ（外野には無い）
        for s in range(math.ceil(min(ths) / STEP_DEG - 0.5), math.floor(max(ths) / STEP_DEG - 0.5) + 1):
            th = math.radians((s + 0.5) * STEP_DEG)
            dx, dz = math.sin(th), math.cos(th)
            hit = []
            for i in range(3):
                a, b = p[i], p[(i + 1) % 3]
                ca, cb = a[0] * dz - a[2] * dx, b[0] * dz - b[2] * dx     # 光線からの符号つき距離
                if (ca <= 0) != (cb <= 0):
                    f = ca / (ca - cb)
                    q = [a[k] + (b[k] - a[k]) * f for k in range(3)]
                    hit.append((q[0] * dx + q[2] * dz, q[1]))
            if len(hit) == 2 and abs(hit[0][0] - hit[1][0]) > 1e-4:
                h0, h1 = sorted(hit)
                out[s].append((*h0, *h1))
    return out


def height(sp, r):
    ys = [y0 + (y1 - y0) * (r - r0) / (r1 - r0) for r0, y0, r1, y1 in sp if r0 - 1e-3 <= r <= r1 + 1e-3]
    return max(ys) if ys else None


def existing(rows):
    out = collections.defaultdict(list)
    for r in rows:
        t0, t1, r0, r1, _, tread = map(float, r[1:7])
        for s in range(math.floor(math.degrees(t0) / STEP_DEG), math.ceil(math.degrees(t1) / STEP_DEG) + 1):
            back = (r0 + r1) / 2 + tread - BACK_IN      # 客が座る位置（広い段でも奥の1列だけ）
            out[s].append((back - 0.35, back))
    return out


def jitter(k, seg):
    """(列, 区間) から決まる −1..1（整数ハッシュ＝何度作っても同じ）。"""
    h = (k * 73856093 ^ (seg + 1000) * 19349663) & 0xFFFFFFFF
    h = ((h ^ (h >> 15)) * 0x2C1B3C6D) & 0xFFFFFFFF
    h = ((h ^ (h >> 12)) * 0x297A2D39) & 0xFFFFFFFF
    return ((h ^ (h >> 15)) & 0xFFFF) / 32767.5 - 1.0


def lawn_rows(obj, rows):
    sp, taken = spans(grass_triangles(obj)), existing(rows)
    out = []
    if not sp:
        return out
    front = {s: min(q[0] for q in v) for s, v in sp.items()}
    depth = max(max(q[2] for q in v) - front[s] for s, v in sp.items())
    for k in range(int(depth / ROW_PITCH) + 1):
        run = []

        def flush():
            if len(run) >= 2:
                th0, th1 = (math.radians((run[i][0] + 0.5 + d) * STEP_DEG) for i, d in ((0, -0.5), (-1, 0.5)))
                side = "stand_outfield_right" if th0 + th1 > 0 else "stand_outfield_left"
                y = sum(q[2] for q in run) / len(run)
                out.append("%s_lawn\t%.6f\t%.6f\t%.4f\t%.4f\t%.4f\t%.4f\t%d\t%.4f" % (
                    side, th0, th1, run[0][1] - TREAD + BACK_IN, run[-1][1] - TREAD + BACK_IN, y - SIT_DROP, TREAD, k, BACK_IN))
            run.clear()

        for s in range(min(sp), max(sp) + 1):
            r = front.get(s, 0) + FRONT_M + k * ROW_PITCH + JITTER_M * jitter(k, s // 2)
            y = height(sp[s], r) if s in front else None
            ok = (y is not None and height(sp[s], r + BACK_M) is not None
                  and not any(a - CLEAR_M < r < b + CLEAR_M for a, b in taken.get(s, ())))
            # 前縁が急に変わる所・高さが変わる所（通路や段の切れ目）では行を分ける
            if not ok or (run and (abs(r - run[-1][1]) > 1.2 or abs(y - run[-1][2]) > 0.45)):
                flush()
            if ok:
                run.append((s, r, y))
                if len(run) >= SEGMENT:
                    flush()
        flush()
    return out


def apply(obj):
    tsv = os.path.splitext(obj)[0] + ".seats.tsv"
    keep = [l.rstrip("\n") for l in open(tsv) if l.strip() and not l.split("\t")[0].endswith("_lawn")]
    rows = [l.split("\t") for l in keep if not l.startswith("#")]
    new = lawn_rows(obj, rows)
    with open(tsv, "w") as fh:
        fh.write("\n".join(keep + new) + "\n")
    return len(rows), new


if __name__ == "__main__":
    for f in sys.argv[1:]:
        old, new = apply(f)
        ppl = 0
        for l in new:
            r = l.split("\t")
            ppl += int((float(r[2]) - float(r[1])) * (float(r[3]) + 0.36) / 0.95) * 0.65
        print(f"{os.path.basename(f)[:-4]}: 既存 {old} 列 / 芝生 {len(new)} 列（満員で約 {ppl:.0f} 人）")
