#!/usr/bin/env python3
"""【試作】外野フェンスの距離の数字（0〜9 を横に並べた1枚・白の字をアルファに持つ）を作る。

  python3 tools/duel-fence-digits.py <出力.png> [--font Assets/UI/Fonts/NotoSansJP-Bold.ttf]

1桁のマスは 幅:高さ = 1:2（シェーダ KokoSim/DuelFenceDetail の _DigitAspect=0.5 と揃える）。
字は横を詰めて縦長にする（球場のフェンスの数字らしく）。書体は同梱の OFL の書体だけを使う。
"""
import argparse

from PIL import Image, ImageDraw, ImageFont

ap = argparse.ArgumentParser()
ap.add_argument("out")
ap.add_argument("--font", default="Assets/UI/Fonts/NotoSansJP-Bold.ttf")
ap.add_argument("--cell", type=int, default=128, help="1桁のマスの幅[px]（高さはその2倍）")
a = ap.parse_args()

W, H = a.cell, a.cell * 2
SS = 4                                   # 大きく描いて縮める（縁を滑らかに）
img = Image.new("L", (W * 10, H), 0)
for d in range(10):
    big = Image.new("L", (W * SS * 2, H * SS), 0)
    font = ImageFont.truetype(a.font, int(H * SS * 0.95))
    dr = ImageDraw.Draw(big)
    box = dr.textbbox((0, 0), str(d), font=font)
    gw, gh = box[2] - box[0], box[3] - box[1]
    dr.text(((big.width - gw) / 2 - box[0], (big.height - gh) / 2 - box[1]), str(d), fill=255, font=font)
    # 字の外接箱で切り出し、マスの 86%×92% に縦長へ伸ばして置く
    bb = big.getbbox()
    glyph = big.crop(bb).resize((int(W * 0.86), int(H * 0.92)), Image.LANCZOS)
    img.paste(glyph, (d * W + (W - glyph.width) // 2, (H - glyph.height) // 2))

out = Image.new("RGBA", img.size, (255, 255, 255, 0))
out.putalpha(img)
out.save(a.out)
print(a.out, out.size)
