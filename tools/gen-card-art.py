#!/usr/bin/env python3
"""采配カードのカラー絵（issue #1893）。

素材（AI 生成・tools/sign-icons/src/）: field-base.jpg（斜め俯瞰の球場）／players-sheet.jpg（顔なしの選手10ポーズ・マゼンタ地）
人物は塊ごとに切り抜き、球場には4つの塁から求めた射影変換で帯と矢印を重ねる。球・線・記号はここで描く。
カードは右30pxが隣に隠れる（TacticsCardDeck.Overlap）＝読ませる物は「隠れない左の帯」に収め、右は背景だけにする。
帯の半径は見やすさで決めた値＝エンジンの守備位置とは一致しない。

出力は Assets/UI/Images/cards/（.meta も作る。既存の .meta は残す＝GUID を変えない）と、確認シート tools/sign-icons/out-trial/。
使い方: python3 tools/gen-card-art.py
"""
import hashlib
import math
import pathlib
import re

import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont
from scipy import ndimage

ROOT = pathlib.Path(__file__).resolve().parent.parent
SRC = ROOT / "tools" / "sign-icons" / "src"
OUT = ROOT / "tools" / "sign-icons" / "out-trial"   # 確認シート（Git 管理外）
CARDS = ROOT / "Assets" / "UI" / "Images" / "cards"   # ゲームが読む絵
FONT = ROOT / "Assets" / "UI" / "Fonts" / "NotoSansJP-Bold.ttf"

# カードの寸法（TacticsCardDeck.cs・components.uss の .tcard）。帯＝攻撃73（13枚を1列に収める・issue #3683）・守備94、左枠7・右下枠3・上枠2
S = 4
CARD_H, CAP, BL, BR, BT = 144, 55, 7, 3, 2
ART_H = CARD_H - CAP - BT - BR   # 84（下枠と名前の段の上の罫を除いた絵の面）
STEP = {"off": 73, "def": 94}
OVERLAP = 30
INK, INSET, CARD, WHITE = (19, 21, 18), (239, 235, 221), (255, 255, 255), (255, 255, 255)
GRASS, DIRT, SKY, TX3 = (139, 205, 39), (218, 122, 53), (62, 142, 208), (138, 136, 123)
YELLOW, RED, ORANGE, BAND = (255, 209, 46), (214, 58, 40), (255, 140, 30), (98, 191, 254)

BASES_FIELD = {"home": (0.0, 0.0), "first": (19.4, 19.4), "second": (0.0, 38.8), "third": (-19.4, 19.4)}


def measure_bases(field: np.ndarray) -> dict:
    """4つの塁（と検算用のピッチャープレート）の画素位置を、白い画素の重心で測る。"""
    h, w, _ = field.shape
    s = w / 1264  # 目安位置は1264幅の版で目測した値
    guess = {"home": (631, 690), "first": (975, 397), "second": (631, 246), "third": (277, 397), "rubber": (631, 408)}
    white = field.min(axis=2) > 225
    found = {}
    for name, (gx, gy) in guess.items():
        r = int(22 * s)
        cx, cy = int(gx * s), int(gy * s)
        ys, xs = np.nonzero(white[cy - r:cy + r, cx - r:cx + r])
        found[name] = (cx - r + xs.mean(), cy - r + ys.mean())
    return found


def homography(src: dict, dst: dict) -> np.ndarray:
    a, b = [], []
    for k in src:
        x, y = src[k]
        u, v = dst[k]
        a.append([x, y, 1, 0, 0, 0, -u * x, -u * y]); b.append(u)
        a.append([0, 0, 0, x, y, 1, -v * x, -v * y]); b.append(v)
    h = np.linalg.solve(np.array(a, float), np.array(b, float))
    return np.append(h, 1).reshape(3, 3)


def project(hm: np.ndarray, x: float, y: float) -> tuple:
    p = hm @ [x, y, 1.0]
    return (p[0] / p[2], p[1] / p[2])



def cut_players(sheet: Image.Image) -> list:
    """マゼンタ地を透過にして、行ごとに列の切れ目で1体ずつ切り出す（上段左→右、下段左→右）。"""
    rgb = np.asarray(sheet.convert("RGB")).astype(float)
    r, g, b = rgb[..., 0], rgb[..., 1], rgb[..., 2]
    # マゼンタらしさ: R と B が高く G が低いほど大きい
    mag = np.clip((np.minimum(r, b) - g) / 255.0, 0, 1)
    alpha = np.clip((0.75 - mag) / (0.75 - 0.35), 0, 1)  # 0.75以上＝背景・0.35以下＝前景
    # にじみ取り: 半透明の画素は「前景×α＋マゼンタ×(1−α)」とみなして前景色を戻す
    bg = np.array([255.0, 0.0, 255.0])
    a3 = np.maximum(alpha[..., None], 1e-3)
    fg = np.clip((rgb - (1 - a3) * bg) / a3, 0, 255)
    rgba = np.dstack([fg, alpha * 255]).astype(np.uint8)
    img = Image.fromarray(rgba)

    # 1体＝1つのつながった塊。外接矩形は隣と重なるので、矩形で切ったあと他の塊の画素を消す
    h = rgba.shape[0]
    labels, n = ndimage.label(alpha > 0.5)
    boxes = ndimage.find_objects(labels)
    sizes = ndimage.sum(alpha > 0.5, labels, range(1, n + 1))
    big = [i for i in range(n) if sizes[i] > sizes.max() * 0.3]
    assert len(big) == 10, f"選手が10体でない: {len(big)}"
    big.sort(key=lambda i: ((boxes[i][0].start + boxes[i][0].stop) / 2 > h / 2, boxes[i][1].start))
    figures = []
    for i in big:
        own = ndimage.binary_dilation(labels == i + 1, iterations=3)
        arr = rgba.copy()
        arr[..., 3] = np.where(own, arr[..., 3], 0)
        ys, xs = np.nonzero(arr[..., 3] > 20)
        figures.append(Image.fromarray(arr[ys.min():ys.max() + 1, xs.min():xs.max() + 1]))
    return figures


POSE_NAMES = ["stance", "swing", "bunt", "take", "break", "run", "slide", "pitch", "catch", "pitchout"]



# ---- 部品 -------------------------------------------------------------------
def ball(d, x, y, r):
    d.ellipse((x - r, y - r, x + r, y + r), fill=WHITE + (255,), outline=INK + (255,), width=max(2, int(r * 0.16)))
    for side in (-1, 1):
        cx, q = x + side * r * 1.15, r * 0.75
        d.arc((cx - q, y - q, cx + q, y + q), *((128, 232) if side > 0 else (-52, 52)), fill=RED + (255,), width=max(2, int(r * 0.14)))


def stroke(d, pts, w, color=WHITE):
    for col, ww in ((INK, w * 1.7), (color, w)):
        d.line(pts, fill=col + (255,), width=int(ww), joint="curve")
        for x, y in (pts[0], pts[-1]):
            d.ellipse((x - ww / 2, y - ww / 2, x + ww / 2, y + ww / 2), fill=col + (255,))


def arrow(d, p0, p1, w, color=WHITE):
    """墨縁の矢印。遠近で縮まないよう、カード上の長さで描く。"""
    L = math.hypot(p1[0] - p0[0], p1[1] - p0[1])
    ux, uy = (p1[0] - p0[0]) / L, (p1[1] - p0[1]) / L
    hd = min(w * 2.4, L * 0.6)

    def poly(e):
        pts = [(-e, -w / 2 - e), (L - hd - e, -w / 2 - e), (L - hd - e, -w * 1.5 - e * 1.6), (L + e * 1.7, 0),
               (L - hd - e, w * 1.5 + e * 1.6), (L - hd - e, w / 2 + e), (-e, w / 2 + e)]
        return [(p0[0] + t * ux - n * uy, p0[1] + t * uy + n * ux) for t, n in pts]
    d.polygon(poly(w * 0.32), fill=INK + (255,))
    d.polygon(poly(0), fill=color + (255,))


def star(d, cx, cy, r):
    pts = [(cx + (r if i % 2 == 0 else r * 0.57) * math.cos(math.pi * i / 8),
            cy + (r if i % 2 == 0 else r * 0.57) * math.sin(math.pi * i / 8)) for i in range(16)]
    d.polygon(pts, fill=YELLOW + (255,))
    d.line(pts + pts[:1], fill=INK + (255,), width=6, joint="curve")


def meter(d, cx, cy, r):
    """振り切ったメーター。目盛りは左下→右下（緑・黄・赤）、針は赤の終わりを越え。"""
    def pt(deg, q):
        return (cx + q * math.cos(math.radians(deg)), cy + q * math.sin(math.radians(deg)))
    a0, a1, needle = 160, 360, 378      # 画面の角度（0＝右・時計回り）。針は終端を18度越える
    e = r * .09
    d.ellipse((cx - r - e, cy - r - e, cx + r + e, cy + r + e), fill=INK + (255,))
    d.ellipse((cx - r, cy - r, cx + r, cy + r), fill=WHITE + (255,))
    q = r * .90
    for b0, b1, col in ((a0, 235, (62, 160, 60)), (235, 300, YELLOW), (300, a1, RED)):
        d.pieslice((cx - q, cy - q, cx + q, cy + q), b0, b1, fill=col + (255,))
    i = r * .56
    d.ellipse((cx - i, cy - i, cx + i, cy + i), fill=WHITE + (255,))
    for k in range(6):
        t = a0 + (a1 - a0) * k / 5
        d.line((pt(t, r * .72), pt(t, r * .90)), fill=INK + (255,), width=int(r * .05))
    tip = pt(needle, r * 1.12)
    d.polygon([pt(needle - 90, r * .22), tip, pt(needle + 90, r * .22), pt(needle + 180, r * .2)], fill=RED + (255,), outline=INK + (255,), width=int(r * .06))
    d.ellipse((cx - r * .15, cy - r * .15, cx + r * .15, cy + r * .15), fill=INK + (255,))


def flames(img, cx, cy, r):
    """メーターの背後から上がる炎。舌（根元が太く先が尖って左右に反る）を円に重ね、墨の縁は膨張で均一に付ける。"""
    def mask(k):
        m = Image.new("L", img.size, 0)
        dm = ImageDraw.Draw(m)
        q = r * (1.04 + .10 * k)
        dm.ellipse((cx - q, cy - q, cx + q, cy + q), fill=255)
        # (根元の角度, 先端の x, 先端の y, 根元の半幅)。角度は真上が0・右が正
        for ang, tx, ty, hw in ((-78, -1.36, -.62, .34), (-44, -.92, -1.42, .40), (-6, -.02, -1.82, .46), (36, .80, -1.50, .40), (74, 1.36, -.72, .34)):
            bx, by = r * .92 * math.sin(math.radians(ang)), -r * .92 * math.cos(math.radians(ang))
            ex, ey = bx + (tx * r - bx) * k, by + (ty * r - by) * k
            nx, ny = math.cos(math.radians(ang)), math.sin(math.radians(ang))
            hwk = hw * r * (.5 + .5 * k)
            pl, pr = (bx - nx * hwk, by - ny * hwk), (bx + nx * hwk, by + ny * hwk)

            def curve(p0, bend):
                c = ((p0[0] + ex) / 2 + bend * r, (p0[1] + ey) / 2 - .10 * r)
                return [((1 - t) ** 2 * p0[0] + 2 * t * (1 - t) * c[0] + t * t * ex,
                         (1 - t) ** 2 * p0[1] + 2 * t * (1 - t) * c[1] + t * t * ey) for t in (i / 16 for i in range(17))]
            side = -.10 if tx < 0 else .10
            dm.polygon([(cx + x, cy + y) for x, y in curve(pl, side) + curve(pr, side)[::-1]], fill=255)
        return m
    outer = mask(1.0)
    for m, col in ((outer.filter(ImageFilter.MaxFilter(11)), INK), (outer, RED), (mask(.66), ORANGE), (mask(.34), YELLOW)):
        lay = Image.new("RGBA", img.size, col + (0,))
        lay.putalpha(m)
        img.alpha_composite(lay)


def aim(d, x, y, r):
    """照準（墨縁の黄色い輪と、四方の短い線）。"""
    for col, ww in ((INK, 3.6 * S), (YELLOW, 2.0 * S)):
        q = r + ww / 2
        d.ellipse((x - q, y - q, x + q, y + q), outline=col + (255,), width=int(ww))
        e = ww * .25
        for ux, uy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            d.line((x + ux * (r * .72 - e), y + uy * (r * .72 - e), x + ux * (r * 1.30 + e), y + uy * (r * 1.30 + e)), fill=col + (255,), width=int(ww))


def zone(d, x0, y0, x1, y1):
    d.rectangle((x0, y0, x1, y1), outline=INK + (255,), width=14)
    d.rectangle((x0 + 4, y0 + 4, x1 - 4, y1 - 4), outline=WHITE + (255,), width=6)
    for i in (1, 2):
        d.line((x0 + (x1 - x0) * i / 3, y0 + 8, x0 + (x1 - x0) * i / 3, y1 - 8), fill=WHITE + (255,), width=3)
        d.line((x0 + 8, y0 + (y1 - y0) * i / 3, x1 - 8, y0 + (y1 - y0) * i / 3), fill=WHITE + (255,), width=3)


def palm(img, right, top, height):
    m = Image.open(SRC / "sign-take.png").convert("RGBA").split()[3]
    m = m.crop(m.getbbox())
    m = m.resize((int(m.width * height / m.height), int(height)), Image.LANCZOS)
    big = Image.new("L", (m.width + 24, m.height + 24), 0)
    big.paste(m, (12, 12))
    for mask, col in ((big.filter(ImageFilter.MaxFilter(13)), INK), (big, WHITE)):
        lay = Image.new("RGBA", big.size, col + (0,))
        lay.putalpha(mask)
        img.alpha_composite(lay, (int(right - big.width), int(top)))


# ---- 1球の話のカード ---------------------------------------------------------
def pose_card(fig, mark, side, flip=False, height=0.70, wmax=0.70):
    w, h = (STEP[side] - BL) * S, ART_H * S
    img = Image.new("RGBA", ((STEP[side] + OVERLAP - BL - BR) * S, h), GRASS + (255,))
    ImageDraw.Draw(img).rectangle((0, int(h * .72), img.width, h), fill=DIRT + (255,))
    k = min(h * height / fig.height, w * wmax / fig.width)
    f = fig.resize((int(fig.width * k), int(fig.height * k)), Image.LANCZOS)
    if flip:
        f = f.transpose(Image.FLIP_LEFT_RIGHT)
    x = int((w - f.width) / 2) if mark is None else int(w * .98) - f.width if mark == "out" else int(w * .03)
    d = ImageDraw.Draw(img)

    def P(u, v):
        return (u * w, v * h)
    r, lw = 9 * S, 2.6 * S
    img.alpha_composite(f, (x, int(h * .96) - f.height))
    d = ImageDraw.Draw(img)
    if mark == "impact":
        star(d, *P(.76, .28), w * .22); ball(d, *P(.76, .28), r * .85)
    elif mark == "palm":
        palm(img, w * 1.02, h * .03, h * .46)
    elif mark == "count":
        for i in range(3):
            ball(d, *P(.83, .17 + i * .31), r)
    elif mark == "ground":
        pts = []
        for a, b, t in ((.52, .74, .30), (.74, .86, .15)):
            pts += [P(a + (b - a) * i / 12, .90 - t * 4 * (i / 12) * (1 - i / 12)) for i in range(13)]
        stroke(d, pts, lw); ball(d, *P(.87, .82), r)
    elif mark == "fly":
        stroke(d, [P(.66 + .18 * t / 20, .56 - .38 * math.sin(t / 20 * math.pi / 2)) for t in range(21)], lw); ball(d, *P(.84, .16), r)
    elif mark == "meter":
        cx, cy, q = w * .70, h * .45, h * .205
        flames(img, cx, cy, q)
        img.alpha_composite(f, (x, int(h * .96) - f.height))   # 人物は炎の手前
        meter(ImageDraw.Draw(img), cx, cy, q)
    elif mark == "tofirst":
        arrow(d, P(.48, .17), P(.90, .17), 5 * S, YELLOW)
    elif mark == "straight":
        for dy in (-.075, 0, .075):
            stroke(d, [P(.53 + abs(dy), .34 + dy), P(.80, .34 + dy)], lw * .7)
        ball(d, *P(.86, .34), r * 1.1)
    elif mark == "curve":
        stroke(d, [P(.53 + .33 * math.sin(t / 20 * math.pi / 2), .22 + .40 * (t / 20) ** 2) for t in range(21)], lw); ball(d, *P(.86, .64), r * 1.1)
    elif mark in ("aim-straight", "aim-curve"):
        # 狙い球: 投手から来る球（右→左）に照準を付ける。直球は速さの線・変化球は曲がる線
        bx, by = P(.66, .30) if mark == "aim-straight" else P(.70, .44)
        if mark == "aim-straight":
            for dy in (-.07, 0, .07):
                stroke(d, [(bx + r * 1.2, by + dy * h), P(1.06 - abs(dy), .30 + dy)], lw * .7)
        else:
            stroke(d, [P(1.02 - .32 * (t / 20), .08 + .36 * (t / 20) ** 2.4) for t in range(21)], lw)
        ball(d, bx, by, r)
        aim(d, bx, by, r * 1.5)
    elif mark in ("in", "edge", "out"):
        x0, y0, x1, y1 = *P(.62, .08), *P(.95, .62)
        if mark == "out":
            x0, y0, x1, y1 = *P(.05, .34), *P(.30, .78)
        zone(d, x0, y0, x1, y1)
        bx, by = {"in": ((x0 + x1) / 2, (y0 + y1) / 2), "edge": (x0 + 2 * S, y1 - 2 * S), "out": (x + f.width * .89, h * .96 - f.height * .90)}[mark]
        ball(d, bx, by, r * .8)
    elif mark is not None:
        raise ValueError(f"未知の記号: {mark}")
    return img


# ---- 場所の話のカード --------------------------------------------------------
BANDS = {"infield-in": (19, 30, 1), "outfield-in": (44, 61, 1), "outfield-deep": (66, 86, -1)}
CROP_Y0, CROP_Y1 = 0, 1660   # 全カード共通の切り出し（縦横比は変えない）


def field_card(field, hm, key, side):
    w, h = (STEP[side] - BL) * S, ART_H * S
    full = (STEP[side] + OVERLAP - BL - BR) * S
    k = (CROP_Y1 - CROP_Y0) / h                      # 元絵の画素／カードの画素
    x0 = project(hm, 0, 18.44)[0] - w / 2 * k        # 球場の中心線を「隠れない帯」の中央へ
    img = field.transform((full, h), Image.AFFINE, (k, 0, x0, 0, k, CROP_Y0), Image.BICUBIC).convert("RGBA")
    miss = int((field.width - x0) / k)               # 元絵が足りない右端の列（ここは隣に隠れる）
    if miss < full:
        img.paste(img.crop((2 * miss - full - 4, 0, miss - 2, h)).transpose(Image.FLIP_LEFT_RIGHT), (miss - 2, 0))
    lay = Image.new("RGBA", img.size, (0, 0, 0, 0))
    d = ImageDraw.Draw(lay)

    def M(x, y):
        u, v = project(hm, x, y)
        return ((u - x0) / k, (v - CROP_Y0) / k)
    aw = 5 * S
    if key in BANDS:
        r0, r1, down = BANDS[key]
        # 帯の端は見える幅の内側に収める
        half = next(a for a in range(43, 5, -1) if 3 * S < M(-r1 * math.sin(math.radians(a)), r1 * math.cos(math.radians(a)))[0])
        def arc(r, sgn):
            return [M(r * math.sin(math.radians(sgn * half * (i / 24 - 1))), r * math.cos(math.radians(half * (i / 24 - 1)))) for i in range(49)]
        poly = arc(r1, 1) + arc(r0, -1)
        d.polygon(poly, fill=BAND + (165,))
        d.line(poly + poly[:1], fill=WHITE + (255,), width=5, joint="curve")
        cx, cy = M(0, (r0 + r1) / 2)
        L = 26 * S
        if down > 0:
            arrow(d, (cx, max(3 * S, cy - L)), (cx, cy + 3 * S), aw)
        else:
            arrow(d, (cx, cy + L), (cx, cy), aw)
    elif key == "steal":
        arrow(d, M(16, 22.8), M(2, 36.8), aw, YELLOW)
    elif key == "steal-third":
        arrow(d, M(-1, 37.8), M(-15, 23.8), aw, YELLOW)
    elif key == "hitrun":
        arrow(d, M(14.5, 24.3), M(2, 36.8), aw, YELLOW)
        p = M(-12, 43)
        stroke(d, [M(0, 1), p], 2.6 * S); ball(d, *p, 8 * S)
    elif key == "squeeze":
        arrow(d, M(-14.5, 14.5), M(-2.5, 2.5), aw, YELLOW)
        p = M(6, 11)
        stroke(d, [M(1.0, 1.5), p], 2.6 * S); ball(d, *p, 8 * S)
    elif key == "contact":
        # ゴロゴー: 三塁走者がホームへ。ゴロは2回弾んで内野へ（スクイズの短い1本線と見分ける）
        arrow(d, M(-14.5, 14.5), M(-2.5, 2.5), aw, YELLOW)
        a, b, c = M(1.6, 1.4), M(7.0, 6.5), M(10.0, 14.5)
        def hop(p, q, h, n=14):
            return [(p[0] + (q[0] - p[0]) * i / n, p[1] + (q[1] - p[1]) * i / n - h * 4 * (i / n) * (1 - i / n)) for i in range(n + 1)]
        stroke(d, hop(a, b, 15 * S) + hop(b, c, 9 * S)[1:], 2.6 * S); ball(d, *c, 8 * S)
    elif key == "buntshift":
        for sg in (-1, 1):
            arrow(d, M(sg * 18, 25), M(sg * 7.5, 10), aw)
    return Image.alpha_composite(img, lay)


# ---- 確認シート --------------------------------------------------------------
def frame(art, label, side, state=""):
    full, step = STEP[side] + OVERLAP, STEP[side]
    c = Image.new("RGBA", (full * S, CARD_H * S), (SKY if state == "on" else INK) + (255,))
    inner = Image.new("RGBA", art.size, CARD + (255,))
    a = art.copy()
    if state == "off":
        a.putalpha(a.split()[3].point(lambda v: int(v * .4)))
    inner.alpha_composite(a)
    c.paste(inner, (BL * S, BT * S))
    top = (BT + ART_H + 2) * S   # 名前の段の上の罫（2px）の下
    d = ImageDraw.Draw(c)
    d.rectangle((BL * S, top, (full - BR) * S - 1, (CARD_H - BR) * S - 1), fill=({"on": SKY, "off": INSET}.get(state, CARD)) + (255,))
    lines = label.split("/")
    ft = ImageFont.truetype(str(FONT), (14 if max(map(len, lines)) > 3 else 17) * S)
    for i, t in enumerate(lines):
        y = top + ((CARD_H - BR) * S - top) / 2 + (i - len(lines) / 2) * ft.size * 1.15 - ft.size * .15
        d.text(((BL + step) / 2 * S - d.textlength(t, font=ft) / 2, y), t, font=ft, fill=({"on": CARD, "off": TX3}.get(state, INK)) + (255,))
    return c


def row(cards, side):
    out = Image.new("RGBA", ((STEP[side] * len(cards) + OVERLAP) * S, CARD_H * S))
    for i, (_, label, art) in enumerate(cards):
        out.paste(frame(art, label, side), (i * STEP[side] * S, 0))
    return out


def save_card(art, key):
    """絵と .meta を書く。取り込み設定は cards/ の既存の .meta と同じ、GUID は名前から決める（作り直しても変わらない）。"""
    path = CARDS / f"card-{key}.png"
    art.save(path, optimize=True)
    meta = path.with_name(path.name + ".meta")
    if not meta.exists():
        text = next(CARDS.glob("card-*.png.meta")).read_text()   # 既存の .meta を手本にする
        guid = hashlib.md5(f"kokosim-card-{key}".encode()).hexdigest()
        meta.write_text(re.sub(r"^guid: .*$", f"guid: {guid}", text, count=1, flags=re.M))


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    CARDS.mkdir(parents=True, exist_ok=True)
    for old in OUT.glob("*.png"):
        old.unlink()
    field = Image.open(SRC / "field-base.jpg").convert("RGB")
    found = measure_bases(np.asarray(field).astype(int))
    hm = homography(BASES_FIELD, {k: found[k] for k in BASES_FIELD})
    ps = dict(zip(POSE_NAMES, cut_players(Image.open(SRC / "players-sheet.jpg"))))

    def P(who, mark, side, **kw):
        return pose_card(ps[who], mark, side, **kw)

    def F(key, side):
        return field_card(field, hm, key, side)
    groups = [
        ("攻撃・サイン（6枚）", "off", [("take", "待て", P("take", "palm", "off")),
            ("bunt", "バント", P("bunt", None, "off", height=.84, wmax=.98)), ("safety", "セーフティ/バント", P("bunt", "tofirst", "off", height=.68, wmax=.94)),
            ("squeeze", "スク/イズ", F("squeeze", "off")), ("hitrun", "エンド/ラン", F("hitrun", "off")), ("steal", "盗塁", F("steal", "off"))]),
        ("攻撃・姿勢（5枚）＋盗塁の三盗の場面", "off", [("contact", "ゴロゴー", F("contact", "off")), ("swing", "積極/的に", P("swing", "impact", "off")), ("work", "待球策", P("stance", "count", "off")), ("ground", "転がせ", P("swing", "ground", "off", height=.60, wmax=.56)),
            ("slug", "長打/狙い", P("swing", "fly", "off", height=.64, wmax=.60)), ("steal-third", "三盗", F("steal-third", "off"))]),
        ("攻撃・狙い球（2枚）", "off", [("sitfast", "直球/狙え", P("stance", "aim-straight", "off", height=.62, wmax=.40)), ("sitbreak", "変化球/狙え", P("stance", "aim-curve", "off", height=.62, wmax=.40))]),
        ("守備・サイン（1枚）と陣形（4枚）", "def", [("pitchout", "ウエ/スト", P("pitchout", "out", "def", height=.80, wmax=.62)),
            ("infield-in", "内野/前進", F("infield-in", "def")), ("outfield-in", "外野/前進", F("outfield-in", "def")), ("outfield-deep", "外野/後退", F("outfield-deep", "def")),
            ("buntshift", "バント/シフト", F("buntshift", "def"))]),
        ("守備・配球ほか（5枚）", "def", [("fastball", "直球/中心", P("pitch", "straight", "def", height=.66)), ("breaking", "変化球/中心", P("pitch", "curve", "def", height=.66)),
            ("control", "コントロール/重視", P("catch", "in", "def", height=.60, wmax=.56)), ("pitcharound", "際どい/所", P("catch", "edge", "def", height=.60, wmax=.56)),
            ("push", "とばして/いけ", P("pitch", "meter", "def", height=.56))]),
    ]
    rows = []
    for title, side, cards in groups:
        for key, _, art in cards:
            save_card(art, key)
        rows.append((title, row(cards, side)))
    for scale, name in ((2, "compare-all@2x.png"), (1, "compare-all@1x.png")):
        rs = [(t, r.resize((r.width * scale // S, r.height * scale // S), Image.LANCZOS)) for t, r in rows]
        gap = 26 * scale
        out = Image.new("RGBA", (max(r.width for _, r in rs) + 20 * scale, sum(r.height + gap + 6 * scale for _, r in rs)), (242, 239, 232, 255))
        y = 0
        for t, r in rs:
            ImageDraw.Draw(out).text((10 * scale, y + 4 * scale), t, font=ImageFont.truetype(str(FONT), 12 * scale), fill=INK + (255,))
            out.alpha_composite(r, (10 * scale, y + gap))
            y += r.height + gap + 6 * scale
        out.save(OUT / name)
    print("書き出した絵:", len(list(CARDS.glob("card-*.png"))), "枚")


if __name__ == "__main__":
    main()
