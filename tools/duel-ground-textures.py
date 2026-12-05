#!/usr/bin/env python3
"""【試作】球場全体の地面の質感（土・芝の細かい絵＋球場全体の大きなむら）を作る。

  python3 tools/duel-ground-textures.py Assets/KokoSim/Resources [seed]

出力（どれも「0.5＝変化なし」の掛け算用。シェーダ KokoSim/DuelGroundDetail が地面の色へ掛ける）:
  DuelGroundTex_dirt.png   1024² … 土。継ぎ目なしで敷き詰める
  DuelGroundTex_grass.png  1024² … 芝。同上
  DuelGroundTex_macro.png  2048² … 球場全体のむら。x∈[-130,130]・z∈[-40,220] m（+x=一塁側・+z=センター）
取り込み設定: sRGB オフ（色でなく係数）・ミップあり・Repeat（macro は Clamp）・Trilinear・異方性16・無圧縮。
"""
import sys

import numpy as np
from PIL import Image

OUT = sys.argv[1]
SEED = int(sys.argv[2]) if len(sys.argv) > 2 else 11
rng = np.random.default_rng(SEED)


def fft_noise(n, beta, lo=0.0, hi=1e9):
    """継ぎ目なしのノイズ（平均0・標準偏差1）。振幅 ∝ 1/f^beta、周波数 [lo, hi]（1枚あたりの周期数）だけ通す。"""
    f = np.fft.fftfreq(n) * n
    fx, fy = np.meshgrid(f, f)
    fr = np.hypot(fx, fy)
    amp = np.where(fr > 0, 1.0 / np.maximum(fr, 1e-6) ** beta, 0.0)
    amp *= (fr >= lo) & (fr <= hi)
    spec = np.fft.fft2(rng.normal(0, 1, (n, n))) * amp
    a = np.real(np.fft.ifft2(spec))
    return ((a - a.mean()) / (a.std() + 1e-9)).astype(np.float32)


def sm(a, e0, e1):
    t = np.clip((a - e0) / (e1 - e0), 0, 1)
    return t * t * (3 - 2 * t)


def save(name, rgb):
    """rgb は「1＝変化なし」の係数。0.5 を中心に ±0.5 へ詰める（係数 0〜2）。"""
    v = np.clip(rgb * 0.5, 0, 1)
    Image.fromarray((v * 255 + 0.5).astype(np.uint8)).save("%s/%s.png" % (OUT, name))
    print(name, v.shape, "mean %.3f" % v.mean())


# ---- 土（1枚＝4m四方の想定）
N = 1024
grain = fft_noise(N, 0.3, 60, 512)            # 砂粒
clump = fft_noise(N, 1.3, 3, 80)              # 固まり・ならしむら
peb = fft_noise(N, 0.0, 90, 300)              # 小石（暗い点）・白い粒
dirt = 1.0 + 0.060 * grain + 0.075 * clump - 0.22 * sm(peb, 2.3, 3.2) + 0.16 * sm(-peb, 2.5, 3.3)
tint = fft_noise(N, 1.5, 2, 30)               # 赤み・黄みの揺れ
dirt_rgb = np.dstack([dirt * (1 + 0.020 * tint), dirt, dirt * (1 - 0.030 * tint)])
save("DuelGroundTex_dirt", dirt_rgb)

# ---- 芝（1枚＝3m四方の想定）
blade = fft_noise(N, 0.1, 120, 512)           # 葉先
tuft = fft_noise(N, 0.9, 12, 140)             # 株のむら
patch = fft_noise(N, 1.6, 2, 20)
g = 1.0 + 0.085 * blade + 0.075 * tuft + 0.035 * patch
hue = fft_noise(N, 1.2, 4, 60)                # 黄緑⇔青緑
grass_rgb = np.dstack([g * (1 + 0.050 * hue), g * (1 + 0.008 * hue), g * (1 - 0.060 * hue)])
save("DuelGroundTex_grass", grass_rgb)

# ---- 球場全体のむら
M = 2048
X0, X1, Z0, Z1 = -130.0, 130.0, -40.0, 220.0
xs = X0 + (np.arange(M) + 0.5) / M * (X1 - X0)
zs = Z1 - (np.arange(M) + 0.5) / M * (Z1 - Z0)   # 画像の上＝センター側
X, Z = np.meshgrid(xs, zs)
big = fft_noise(M, 1.7, 3, 40)                # 数十mの濃淡
mid = fft_noise(M, 1.2, 30, 300)              # 数mの濃淡
m = 1.0 + 0.055 * big + 0.045 * mid
warm = fft_noise(M, 1.6, 4, 60)

B = 19.4                                       # 塁（一塁 (B,B)・二塁 (0,2B)・三塁 (-B,B)）
MOUND = (0.0, 18.44)


def spot(cx, cz, r, soft=None):
    d = np.hypot(X - cx, Z - cz)
    return 1 - sm(d, r * 0.3, r if soft is None else soft)


def seg(ax, az, bx, bz, half):
    """線分からの距離で作る帯（走路）。"""
    vx, vz = bx - ax, bz - az
    L2 = vx * vx + vz * vz
    t = np.clip(((X - ax) * vx + (Z - az) * vz) / L2, 0, 1)
    d = np.hypot(X - (ax + t * vx), Z - (az + t * vz))
    return 1 - sm(d, half * 0.4, half)


rough = 0.6 + 0.4 * sm(mid, -0.8, 0.8)
# 走路は踏み固められて明るい・塁のまわりと守備位置は掘れて暗い
path = np.zeros((M, M), np.float32)
for a, b in (((0, 0), (B, B)), ((B, B), (0, 2 * B)), ((0, 2 * B), (-B, B)), ((-B, B), (0, 0))):
    path = np.maximum(path, seg(a[0], a[1], b[0], b[1], 1.1))
m += 0.045 * path * rough
wear = np.zeros((M, M), np.float32)
for cx, cz in ((B, B), (0, 2 * B), (-B, B)):
    wear = np.maximum(wear, spot(cx, cz, 2.2))
for cx, cz in ((9.5, 32.5), (-9.5, 32.5), (15.5, 25.0), (-15.5, 25.0)):   # 二塁手・遊撃手・一塁手・三塁手
    wear = np.maximum(wear, 0.8 * spot(cx, cz, 2.6))
wear = np.maximum(wear, 0.7 * spot(MOUND[0], MOUND[1] - 1.2, 2.0))
wear = np.maximum(wear, 0.9 * spot(0.0, 0.0, 3.0))
m -= 0.075 * wear * rough
# 外野手の定位置は芝が少し傷む
ofw = np.zeros((M, M), np.float32)
for cx, cz in ((-42.0, 72.0), (0.0, 88.0), (42.0, 72.0)):
    ofw = np.maximum(ofw, spot(cx, cz, 5.0))
m -= 0.035 * ofw * rough

macro_rgb = np.dstack([m * (1 + 0.020 * warm + 0.03 * ofw), m, m * (1 - 0.030 * warm - 0.03 * ofw)])
save("DuelGroundTex_macro", macro_rgb)
