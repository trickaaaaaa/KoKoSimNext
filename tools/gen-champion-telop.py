#!/usr/bin/env python3
"""「優勝」のテロップ画像（Assets/UI/Telops/Champion/champion.png）を作る。

金のグラデーションの文字に、クリームの細い縁・えんじの太い縁・黒い影を重ねる。書体は Dela Gothic One。
見た目を変えるときは下の数字を直して、もう一度流す: python3 tools/gen-champion-telop.py
"""
import os

from PIL import Image, ImageDraw, ImageFilter, ImageFont

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
FONT = os.path.join(ROOT, "Assets/UI/Fonts/DelaGothicOne-Regular.ttf")
OUT = os.path.join(ROOT, "Assets/UI/Telops/Champion/champion.png")
SCALE = 2                          # 盤面の実寸の2倍で焼く
SIZE = (520 * SCALE, 232 * SCALE)
FONT_PX = 230 * SCALE
CREAM, WINE, SHADOW = (255, 250, 235, 255), (122, 31, 43, 255), (20, 14, 6, 255)
GOLD = [(255, 244, 170), (246, 190, 40), (214, 130, 14)]   # 上・中・下


def main():
    font = ImageFont.truetype(FONT, FONT_PX)
    mask = Image.new("L", SIZE)
    ImageDraw.Draw(mask).text((SIZE[0] / 2 - 4, SIZE[1] / 2 - 24), "優勝", font=font, anchor="mm", fill=255)

    def grow(px):
        m = mask
        for _ in range(px):        # 小さい膨らましを重ねる＝角が丸くならない・速い
            m = m.filter(ImageFilter.MaxFilter(3))
        return m

    im = Image.new("RGBA", SIZE)
    wide = grow(10 * SCALE)
    im.paste(Image.new("RGBA", SIZE, SHADOW), (6 * SCALE, 8 * SCALE), wide)
    im.paste(Image.new("RGBA", SIZE, WINE), (0, 0), wide)
    im.paste(Image.new("RGBA", SIZE, CREAM), (0, 0), grow(4 * SCALE))
    top, bottom = mask.getbbox()[1], mask.getbbox()[3]
    gold = Image.new("RGBA", SIZE)
    draw = ImageDraw.Draw(gold)
    for y in range(SIZE[1]):
        u = min(1.0, max(0.0, (y - top) / (bottom - top))) * 2
        a, b = (GOLD[0], GOLD[1]) if u < 1 else (GOLD[1], GOLD[2])
        v = u if u < 1 else u - 1
        draw.line([(0, y), (SIZE[0], y)], fill=tuple(int(p + (q - p) * v) for p, q in zip(a, b)) + (255,))
    im.paste(gold, (0, 0), mask)
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    im.save(OUT, optimize=True)
    print(OUT, im.size, "はみ出し" if im.getbbox()[0] == 0 or im.getbbox()[2] == SIZE[0] else "収まっている", im.getbbox())


if __name__ == "__main__":
    main()
