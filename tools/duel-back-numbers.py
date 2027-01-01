#!/usr/bin/env python3
"""選手の背番号の数字の絵（0〜99 を 10×10 に並べた1枚）を作る。design-18 §3.6。

  python3 tools/duel-back-numbers.py Assets/KokoSim/Resources/DuelBackNumberDigits.png
  python3 tools/duel-back-numbers.py --preview out.png      # 布に載せた見本（1〜20 と、崩れやすい番号）

- 字の形は、角を斜めに落とした太いブロック体（高校野球の背番号の形。2027-01-02 オーナーがお手本を指定）。
  書体の画像は使わず、下の GLYPHS に図形の頂点として持つ
- 1マスは**番号まるごと**（1桁ずつ並べない）。桁の間隔を番号ごとに整えられる
- アルファの値は字の輪郭までの距離（SDF）。0.5 が輪郭。拡大しても縁がぼけず、縮めても崩れにくい
- 1マスは布の幅と同じ長さの正方形（布の縦はそれより少し短い）。シェーダ KokoSim/DuelStageProxyLambert と揃える
"""
import argparse

import numpy as np
from PIL import Image, ImageDraw
from scipy.ndimage import distance_transform_edt

CELL = 128          # 1マスの画素数
SS = 8              # この倍率で描いてから距離を測る
RANGE = 0.10        # 距離 ±RANGE/2（マスに対する割合）を 0..1 に写す
CLOTH = 0.925       # 布の縦（マスに対する割合）。DuelStageRig.BackClothSize の 縦÷幅
HEIGHT = 0.715      # 字の高さ（マスに対する割合）
WIDTH = 0.840       # 2桁の横幅の上限。収まらない番号（20 など）だけ、横を少し詰める
GAP = 11.0          # 桁の間（字の高さ 100 に対する長さ）

# 図形は、字の高さを 100 とした座標（右・下が正）。縦の線の太さ 21・横の線 18・落とす角 11
W = 62


def curve(a, c, b, n=24):
    """2次の曲線（a から b へ。c は引っぱる点）。"""
    return [((1 - t) ** 2 * a[0] + 2 * t * (1 - t) * c[0] + t * t * b[0],
             (1 - t) ** 2 * a[1] + 2 * t * (1 - t) * c[1] + t * t * b[1]) for t in np.linspace(0, 1, n)]


def turned(shape):
    """半回転（6 → 9）。"""
    w, solid, holes = shape

    def flip(pts):
        return [(w - x, 100 - y) for x, y in pts]
    return w, [flip(p) for p in solid], [flip(p) for p in holes]


SIX = (W, [[(0, 11), (11, 0), (51, 0), (62, 11), (62, 31), (41, 31), (41, 18), (21, 18), (21, 41), (51, 41), (62, 52),
            (62, 89), (51, 100), (11, 100), (0, 89)]],
       [[(21, 59), (41, 59), (41, 82), (21, 82)]])

# 数字 → (幅, 塗る図形, 抜く図形)
GLYPHS = {
    "0": (W, [[(11, 0), (51, 0), (62, 11), (62, 89), (51, 100), (11, 100), (0, 89), (0, 11)]],
          [[(21, 18), (41, 18), (41, 82), (21, 82)]]),
    # 左上の肩は、角を丸くえぐる
    "1": (42, [[(10.5, 0), (32, 0), (32, 80), (42, 80), (42, 100), (0, 100), (0, 80), (10.5, 80), (10.5, 25), (0, 25)]
               + [(11 * np.cos(t), 11 * np.sin(t)) for t in np.linspace(np.pi / 2, 0, 24)]], []),
    "2": (W, [[(0, 34), (0, 11), (11, 0), (51, 0), (62, 11), (62, 43), (21, 75), (21, 82), (62, 82), (62, 100), (0, 100),
               (0, 68), (41, 36), (41, 18), (21, 18), (21, 34)]], []),
    "3": (W, [[(0, 31), (0, 11), (11, 0), (51, 0), (62, 11), (62, 41), (52, 50.5), (62, 60), (62, 89), (51, 100), (11, 100),
               (0, 89), (0, 69), (21, 69), (21, 82), (41, 82), (41, 65), (36, 60), (21, 60), (21, 41), (36, 41), (41, 36),
               (41, 18), (21, 18), (21, 31)]], []),
    "4": (68, [[(34, 0), (56, 0), (56, 53), (68, 53), (68, 72), (56, 72), (56, 81), (66, 81), (66, 100), (25, 100), (25, 81),
                (35, 81), (35, 72), (0, 72), (0, 43)]],
          [[(35, 28), (35, 53), (20, 53), (20, 48)]]),
    "5": (W, [[(0, 0), (62, 0), (62, 18), (21, 18), (21, 36), (51, 36), (62, 47), (62, 89), (51, 100), (11, 100), (0, 89),
               (0, 70), (21, 70), (21, 82), (41, 82), (41, 55), (21, 55), (21, 60), (0, 60)]], []),
    "6": SIX,
    "7": (64, [[(0, 32), (0, 0), (64, 0)] + curve((64, 37), (42, 54), (42, 100)) + curve((15, 100), (16, 58), (43, 35))
               + [(43, 18), (21, 18), (21, 32)]], []),
    "8": (W, [[(11, 0), (51, 0), (62, 11), (62, 40), (52, 50), (62, 60), (62, 89), (51, 100), (11, 100), (0, 89), (0, 60),
               (10, 50), (0, 40), (0, 11)]],
          [[(21, 18), (41, 18), (41, 34), (31, 42), (21, 34)], [(31, 58), (41, 66), (41, 82), (21, 82), (21, 66)]]),
    "9": turned(SIX),
}


def number_mask(n):
    """番号 n を1マスに置いた絵（SS 倍・0/1）。"""
    size = CELL * SS
    shapes = [GLYPHS[c] for c in str(n)]
    unit = HEIGHT * size / 100.0
    total = sum(s[0] for s in shapes) + GAP * (len(shapes) - 1)
    squeeze = min(1.0, WIDTH * size / (total * unit))
    im = Image.new("L", (size, size), 0)
    dr = ImageDraw.Draw(im)
    x = (size - total * unit * squeeze) / 2.0
    y = (size - HEIGHT * size) / 2.0
    for w, solid, holes in shapes:
        for pts, fill in [(p, 255) for p in solid] + [(p, 0) for p in holes]:
            dr.polygon([(x + px * unit * squeeze, y + py * unit) for px, py in pts], fill=fill)
        x += (w + GAP) * unit * squeeze
    return np.asarray(im) > 127


def sdf(mask):
    """輪郭までの距離を 0..1 に写して、1マスの大きさへ縮める。"""
    d = (distance_transform_edt(mask) - distance_transform_edt(~mask)) / (CELL * SS)   # 正＝字の中（マスに対する割合）
    return np.clip(d / RANGE + 0.5, 0.0, 1.0).reshape(CELL, SS, CELL, SS).mean(axis=(1, 3))


def preview(out):
    show = list(range(1, 21)) + [22, 28, 44, 47, 77, 88, 99, 24]
    cols, s = 7, 200
    h = int(s * CLOTH)
    sheet = Image.new("RGB", (cols * (s + 16) + 16, ((len(show) + cols - 1) // cols) * (h + 16) + 16), (205, 200, 186))
    for i, n in enumerate(show):
        v = np.asarray(Image.fromarray((sdf(number_mask(n)) * 255).astype(np.uint8)).resize((s, s), Image.BICUBIC)) / 255.0
        cover = np.clip((v - 0.5) * RANGE * s + 0.5, 0, 1)[(s - h) // 2:(s - h) // 2 + h]
        sheet.paste(Image.fromarray((250 * (1 - cover) + 12 * cover).astype(np.uint8)).convert("RGB"),
                    (16 + (i % cols) * (s + 16), 16 + (i // cols) * (h + 16)))
    sheet.save(out)
    print(out, sheet.size)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("out")
    ap.add_argument("--preview", action="store_true")
    a = ap.parse_args()
    if a.preview:
        preview(a.out)
        return
    atlas = np.zeros((CELL * 10, CELL * 10))
    for n in range(100):
        r, c = divmod(n, 10)
        atlas[r * CELL:(r + 1) * CELL, c * CELL:(c + 1) * CELL] = sdf(number_mask(n))
    # 距離はアルファに持つ。色に持つと、取り込みのときに明るさの変換がかかって輪郭の位置がずれる（数字が細る）
    alpha = Image.fromarray((atlas * 255 + 0.5).astype(np.uint8))
    out = Image.new("LA", alpha.size, (255, 0))
    out.putalpha(alpha)
    out.save(a.out, optimize=True)
    print(a.out, atlas.shape)


if __name__ == "__main__":
    main()
