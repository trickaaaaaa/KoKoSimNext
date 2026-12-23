#!/usr/bin/env python3
"""【試作】対決ビューの一枚絵の背景を、描いた絵から Unity 用に仕上げる。

  python3 tools/duel-backdrop-compose.py <絵.png> <壁だけの絵.png> <out.png> [ぼかし半径px=3.0] [--band=640]

入力は tools/duel-backdrop-render.py の出力（2048×1536・地面は透明）:
  絵       … 全部入り（96サンプル程度）
  壁だけ   … --only-wall で描いたもの（アルファを壁のマスクに使う。8サンプルで足りる）
出力は 2048×2048（上下に透明の余白）・乗算済みアルファ。**壁はくっきり・観客だけぼかす**
（壁を抜いた層だけをぼかすので、壁の色は観客側へにじまない。バックネットは観客側に入る）。
置き場所: Assets/KokoSim/Resources/DuelBackdrop_<名前>_<入り sparse/half/full>.png（本体の Git で管理）。
--band=N … 正方形にせず、4:3 の絵の上から N 行だけを残す（球場ごとの絵＝1536×640。下は地面で透明なので捨てる）。
取り込み設定: 無圧縮・ミップあり・sRGB・Clamp・Trilinear・最大2048・alphaIsTransparency オフ。
"""
import sys

import numpy as np
from PIL import Image, ImageFilter

band = next((int(a[7:]) for a in sys.argv if a.startswith("--band=")), 0)
argv = [a for a in sys.argv if not a.startswith("--")]
src_p, mask_p, out_p = argv[1:4]
radius = float(argv[4]) if len(argv) > 4 else 3.0

a = np.asarray(Image.open(src_p).convert("RGBA")).astype(np.float32) / 255
# 板の継ぎ目の隙間（壁だけの絵では透けている）を埋める
wm = Image.open(mask_p).convert("RGBA").getchannel("A") \
    .filter(ImageFilter.MaxFilter(9)).filter(ImageFilter.MinFilter(9))
w = np.asarray(wm).astype(np.float32) / 255

keep = a[..., 3] * (1 - w)                                  # 観客の層＝壁を抜いた絵
pm = np.dstack([a[..., :3] * keep[..., None], keep])
bl = np.asarray(Image.fromarray((pm * 255 + 0.5).astype(np.uint8))
                .filter(ImageFilter.GaussianBlur(radius))).astype(np.float32) / 255
rgb = np.where(bl[..., 3:] > 1e-4, bl[..., :3] / np.maximum(bl[..., 3:], 1e-4), a[..., :3])
rgb = rgb * (1 - w[..., None]) + a[..., :3] * w[..., None]  # 壁の所は元のまま
al = a[..., 3]                                              # アルファは元のまま
im = Image.fromarray((np.clip(np.dstack([rgb * al[..., None], al]), 0, 1) * 255 + 0.5).astype(np.uint8))
W, H = im.size
if band:
    if im.crop((0, band, W, H)).getbbox():
        sys.exit(f"{src_p}: 上から {band} 行に収まらない絵がある（壁が近い球場）。--band を増やすこと")
    sq = im.crop((0, 0, W, band))
else:
    sq = Image.new("RGBA", (W, W), (0, 0, 0, 0))
    sq.paste(im, (0, (W - H) // 2))
sq.save(out_p, optimize=True)
print("saved", out_p, sq.size)
