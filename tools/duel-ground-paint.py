"""【試作】本塁まわりの地面の絵（真上から見た図）。3Dの地面の上に貼る。
  python3 tools/duel-ground-paint.py Assets/KokoSim/Resources/DuelGround_standard.png [seed]
取り込み設定: 無圧縮・ミップあり・sRGB・Clamp・Trilinear・異方性16・最大4096・NPOTそのまま。
範囲: x∈[-9,9]m・z∈[-20,15.5]m（+x=一塁側・+z=センター）。2048×4096。
色は対決ビューの表示色（sRGB）そのもの＝光を当てずに出す前提。縁は透明へ落とす。
"""
import sys
import numpy as np
from PIL import Image, ImageFilter

OUT = sys.argv[1]
SEED = int(sys.argv[2]) if len(sys.argv) > 2 else 7
X0, X1, Z0, Z1 = -9.0, 9.0, -20.0, 15.5
W, H = 2048, 4096
rng = np.random.default_rng(SEED)

GRASS = np.array([88, 157, 74], np.float32) / 255     # いまの3Dの表示色（撮影から実測）
DIRT = np.array([155, 115, 81], np.float32) / 255
HOME_CIRCLE, WALL_R = 4.3, 20.0
BOX_W, BOX_L, BOX_OFF, LINE_W = 1.2, 1.8, 0.9, 0.12

xs = X0 + (np.arange(W) + 0.5) / W * (X1 - X0)
zs = Z1 - (np.arange(H) + 0.5) / H * (Z1 - Z0)        # 画像の上＝センター側
X, Z = np.meshgrid(xs, zs)
R = np.hypot(X, Z)
PX = (X1 - X0) / W                                     # 1画素[m]


def noise(scale_m, aniso=1.0, octaves=1):
    """値ノイズ（-1..1）。scale_m＝模様の大きさ。aniso>1 で x 方向へ引き伸ばす。"""
    out = np.zeros((H, W), np.float32)
    amp, tot = 1.0, 0.0
    for o in range(octaves):
        s = scale_m / (2 ** o)
        gw = max(2, int((X1 - X0) / (s * aniso)) + 2)
        gh = max(2, int((Z1 - Z0) / s) + 2)
        g = rng.random((gh, gw), dtype=np.float32)
        im = Image.fromarray((g * 255).astype(np.uint8)).resize((W, H), Image.BICUBIC)
        out += amp * (np.asarray(im, np.float32) / 255 * 2 - 1)
        tot += amp
        amp *= 0.5
    return out / tot


def smooth(a, e0, e1):
    t = np.clip((a - e0) / (e1 - e0), 0, 1)
    return t * t * (3 - 2 * t)


def blur(a, r_m):
    im = Image.fromarray((np.clip(a, 0, 1) * 255).astype(np.uint8))
    return np.asarray(im.filter(ImageFilter.GaussianBlur(r_m / PX)), np.float32) / 255


# ---- 土と芝の境目（3Dと同じ形。縁を数cmだけ揺らす）
wob = noise(0.6, octaves=3) * 0.05
d_circle = HOME_CIRCLE - R + wob                 # >0 で土
d_fair = (Z - np.abs(X)) / np.sqrt(2.0)          # >0 でフェア（内野は全面土）
d_dirt = np.maximum(d_circle, d_fair)
dirt_m = smooth(d_dirt, -0.03, 0.03)
# 地方球場は本塁の後ろ〜内野の横も土（tools/stadium-gen.py の r_dirt_foul）。この絵の範囲は全部その内側
d_dirt = np.full((H, W), 9.0, np.float32)
dirt_m = np.ones((H, W), np.float32)

# ---- 土
big = noise(3.0, octaves=3)                      # 乾いた所・湿った所
mid = noise(0.5, octaves=3)
fine = rng.normal(0, 1, (H, W)).astype(np.float32)
fine = np.asarray(Image.fromarray(np.clip(fine * 40 + 128, 0, 255).astype(np.uint8))
                  .filter(ImageFilter.GaussianBlur(0.8)), np.float32) / 128 - 1
# ならした跡（本塁を中心にした弧の筋。半径方向に細かく・周方向に長い）
ang = np.arctan2(X, Z)
pol_n = rng.normal(0, 1, (2600, 96)).astype(np.float32)        # (半径 1cm刻み, 周方向)
pol_n = np.asarray(Image.fromarray(np.clip(pol_n * 40 + 128, 0, 255).astype(np.uint8))
                   .filter(ImageFilter.GaussianBlur(1.3)), np.float32) / 128 - 1
rake = pol_n[np.clip((R * 100).astype(np.int32), 0, 2599),
             np.clip(((ang + np.pi) / (2 * np.pi) * 95).astype(np.int32), 0, 95)]
rake *= smooth(noise(2.0), -0.5, 0.5) * smooth(R, 0.3, 1.2)
lum = 1.0 + 0.085 * big + 0.05 * mid + 0.045 * fine + 0.10 * rake
dirt = DIRT[None, None, :] * lum[..., None]
damp = smooth(big + 0.4 * mid, 0.15, 0.7)        # 湿った所は暗く・少し赤い
dirt = dirt * (1 - 0.16 * damp[..., None]) * np.array([1.02, 0.99, 0.95], np.float32)
dry = smooth(-big - 0.3 * mid, 0.25, 0.8)        # 乾いた所は白っぽい
dirt = dirt + dry[..., None] * np.array([0.045, 0.045, 0.04], np.float32)


def box_mask(cx, cz, hw, hl, soft):
    dx = np.abs(X - cx) - hw
    dz = np.abs(Z - cz) - hl
    return 1 - smooth(np.maximum(dx, dz), -soft, soft)


# 踏み荒らし（打席の中・捕手の位置・球審の位置）。掘れて暗く、細かく荒れる
scuff = np.zeros((H, W), np.float32)
for sgn in (-1, 1):
    scuff = np.maximum(scuff, box_mask(sgn * BOX_OFF, -0.05, 0.42, 0.70, 0.25))
scuff = np.maximum(scuff, 0.8 * box_mask(0.0, -1.55, 0.55, 0.45, 0.3))
scuff = np.maximum(scuff, 0.5 * box_mask(0.0, -2.6, 0.5, 0.35, 0.3))
scuff *= 0.55 + 0.45 * smooth(noise(0.25, octaves=3), -0.5, 0.3)
cle = smooth(noise(0.07, octaves=2), 0.25, 0.6)  # スパイクの跡
dirt = dirt * (1 - (0.13 * scuff + 0.12 * scuff * cle)[..., None])
# 走路（本塁→一塁・三塁）はわずかに踏み固められて明るい
for sgn in (-1, 1):
    dpath = np.abs((X * sgn - Z) / np.sqrt(2.0) - 0.45)
    path = (1 - smooth(dpath, 0.25, 0.8)) * smooth(Z, 1.0, 3.0)
    dirt = dirt + (0.025 * path * (0.6 + 0.4 * mid))[..., None]

# ---- 芝
gb = noise(4.0, octaves=3)
gm = noise(0.35, octaves=3)
gf = rng.normal(0, 1, (H, W)).astype(np.float32)
gf = np.asarray(Image.fromarray(np.clip(gf * 45 + 128, 0, 255).astype(np.uint8))
                .filter(ImageFilter.GaussianBlur(0.6)), np.float32) / 128 - 1
stripe = np.sign(np.sin(Z * np.pi / 1.6 + 0.4))        # 刈り目（幅1.6m・横向きの帯）
stripe_s = np.asarray(Image.fromarray(((stripe * 0.5 + 0.5) * 255).astype(np.uint8))
                      .filter(ImageFilter.GaussianBlur(3)), np.float32) / 255 * 2 - 1
glum = 1.0 + 0.055 * stripe_s + 0.05 * gb + 0.045 * gm + 0.07 * gf
grass = GRASS[None, None, :] * glum[..., None]
yel = smooth(gb * 0.7 + gm * 0.5, 0.2, 0.8)            # 所どころ黄ばむ
grass = grass * (1 - 0.5 * yel[..., None]) + \
    (GRASS * np.array([1.18, 1.03, 0.80], np.float32))[None, None, :] * glum[..., None] * 0.5 * yel[..., None]
# 土の縁の芝は土ぼこりをかぶる・縁そのものは影で暗い
dust = (1 - smooth(-d_dirt, 0.0, 0.45)) * (0.5 + 0.5 * smooth(gm, -0.5, 0.5))
grass = grass * (1 - 0.30 * dust[..., None]) + DIRT[None, None, :] * 1.05 * 0.30 * dust[..., None]
lip = (1 - smooth(np.abs(d_dirt + 0.02), 0.0, 0.035))
grass = grass * (1 - 0.22 * lip[..., None])

rgb = grass * (1 - dirt_m[..., None]) + dirt * dirt_m[..., None]

# ---- 白線のにじみ（線そのものは3Dの面が上に乗る。粉が周りへ散った分だけ描く）
line = np.zeros((H, W), np.float32)
for sgn in (-1, 1):
    cx = sgn * BOX_OFF
    outer = (np.abs(X - cx) < BOX_W / 2) & (np.abs(Z) < BOX_L / 2)
    inner = (np.abs(X - cx) < BOX_W / 2 - LINE_W) & (np.abs(Z) < BOX_L / 2 - LINE_W)
    line = np.maximum(line, (outer & ~inner).astype(np.float32))
    r0 = (BOX_L / 2 - LINE_W / 2) * np.sqrt(2.0)
    dl = np.abs((X * sgn - Z) / np.sqrt(2.0))
    along = (X * sgn + Z) / np.sqrt(2.0)
    line = np.maximum(line, ((dl < LINE_W / 2) & (along > r0)).astype(np.float32))
halo = np.clip(blur(line, 0.05) * 1.4, 0, 1) * (0.55 + 0.45 * smooth(mid, -0.6, 0.4))
rgb = rgb * (1 - 0.40 * halo[..., None]) + np.array([0.84, 0.84, 0.82], np.float32) * 0.40 * halo[..., None]

# ---- 縁は透明へ（3Dの単色の地面へつなぐ）。壁（r=20）の外は描かない
edge = np.minimum(np.minimum(X - X0, X1 - X), np.minimum(Z - Z0 + 99, Z1 - Z))
alpha = smooth(edge, 0.05, 2.0) * (1 - smooth(R, WALL_R - 0.02, WALL_R + 0.02))

out = np.dstack([np.clip(rgb, 0, 1), alpha])
Image.fromarray((out * 255 + 0.5).astype(np.uint8)).save(OUT)
print("saved", OUT, out.shape)
