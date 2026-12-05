#!/usr/bin/env python3
"""【試作】写真（ComfyUI などで作った、真上から見た土・芝）を、地面の質感の絵へ変える。

  python3 tools/duel-ground-photo-to-detail.py <写真.png> <出力.png> [--contrast 0.10] [--blur 48]

出力は tools/duel-ground-textures.py と同じ形（1024²・「0.5＝変化なし」の掛け算用・継ぎ目なし）。
シェーダ KokoSim/DuelGroundDetail が地面の色へ掛けるので、写真の色そのものは使わない:
  1. 写真をリニアにして、ぼかした写真で割る＝大きな濃淡と全体の色味を落とし、細かい凹凸と色の揺れだけ残す
     （大きなむらは球場全体のむらの絵 DuelGroundTex_macro が受け持つ）
  2. 対数にして、明るさの標準偏差が --contrast になるよう揃える
  3. 半分ずらした写真と縁で混ぜて継ぎ目を消す（混ぜた所で薄まらないよう分散を保って混ぜる）
取り込み設定は duel-ground-textures.py と同じ（sRGB オフ・Repeat・異方性16・無圧縮）。
"""
import argparse

import numpy as np
from PIL import Image

ap = argparse.ArgumentParser()
ap.add_argument("src")
ap.add_argument("out")
ap.add_argument("--contrast", type=float, default=0.10, help="明るさの揺れ（対数の標準偏差）")
ap.add_argument("--blur", type=float, default=48.0, help="落とす大きな濃淡の大きさ[px]")
ap.add_argument("--size", type=int, default=1024)
a = ap.parse_args()

N = a.size
im = Image.open(a.src).convert("RGB").resize((N, N), Image.LANCZOS)
srgb = np.asarray(im, np.float32) / 255.0
lin = np.where(srgb <= 0.04045, srgb / 12.92, ((srgb + 0.055) / 1.055) ** 2.4) + 1e-4


def blur(ch, r):
    """ガウスぼかし（FFT・端は回り込み。あとで継ぎ目なしにするので端の扱いは大きく効かない）。"""
    f = np.fft.fftfreq(ch.shape[0])
    g = np.exp(-2 * (np.pi * r) ** 2 * (f[:, None] ** 2 + f[None, :] ** 2))
    return np.real(np.fft.ifft2(np.fft.fft2(ch) * g))


logr = np.dstack([np.log(lin[..., c]) - np.log(blur(lin[..., c], a.blur)) for c in range(3)])

# 明るさ（3色の平均）の揺れを --contrast に揃える。色の揺れは同じ倍率で縮む
lum = logr.mean(axis=2)
k = a.contrast / (lum.std() + 1e-9)
logr = (logr - logr.mean(axis=(0, 1))) * k

# 継ぎ目なし: 元の絵（中央が重い）と半分ずらした絵（中央に継ぎ目・縁が重い）を混ぜる
t = (np.arange(N) + 0.5) / N
edge = np.minimum(t, 1 - t)                         # 縁からの距離 0..0.5
e = np.minimum.outer(edge, edge)
w1 = np.clip(e / 0.25, 0, 1)                         # 元の絵の重み（縁で0）
w1 = w1 * w1 * (3 - 2 * w1)
w2 = 1 - w1
rolled = np.roll(logr, (N // 2, N // 2), axis=(0, 1))
norm = np.sqrt(w1 * w1 + w2 * w2)[..., None]         # 混ぜても揺れの大きさを保つ
seam = (logr * w1[..., None] + rolled * w2[..., None]) / norm

f = np.exp(seam)
v = np.clip(f * 0.5, 0, 1)
Image.fromarray((v * 255 + 0.5).astype(np.uint8)).save(a.out)
print(a.out, "k=%.3f" % k, "mean %.3f" % v.mean(), "lum std %.3f" % np.log(f).mean(axis=2).std())
