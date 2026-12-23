# 対決ビューの一枚絵の背景を、専用モデルを持つ球場ごとに描く（標準球場は tools/duel-backdrop-render.py）。
#   blender --background --python tools/duel-backdrop-stadium.py -- <球場モデル名> <出力フォルダ> [--width=1536] [--samples=32] [--turnouts=sparse,half,full] [--threads=3]
# 出力: <出力フォルダ>/<名前>_<入り>.png と <名前>_wall.png（壁だけのマスク）。どちらも 4:3・地面は透明。
#   仕上げは tools/duel-backdrop-compose.py、全球場をまとめて回すのは tools/duel-backdrop-all.py。
# 形と色は data/stadiums/<名前>.obj/.mtl、客の席は <名前>.seats.tsv から取る＝寸法をここで持ち直さない。
# どの席がどの入りで埋まるかは DuelCrowdBaker と同じ整数ハッシュ＝3Dの観客と同じ席に座る。
import importlib.util
import math
import os
import random
import sys
import time
import zlib

import bpy
from mathutils import Matrix

HERE = os.path.dirname(os.path.abspath(__file__))
ARGS = sys.argv[sys.argv.index("--") + 1:]
NAME, OUTDIR = ARGS[0], ARGS[1]
OPT = dict(a[2:].split("=", 1) for a in ARGS[2:] if a.startswith("--") and "=" in a)
WIDTH = int(OPT.get("width", 1536))
SAMPLES = int(OPT.get("samples", 32))
TURNOUTS = OPT.get("turnouts", "sparse,half,full").split(",")
THREADS = int(OPT.get("threads", 3))
SALT = zlib.crc32(NAME.encode())      # 人の見た目は球場ごとに変える（席の埋まり方は3Dの観客と同じまま）
LAYERS = {"sparse": 1, "half": 2, "full": 3}

sys.argv = [sys.argv[0], "--", "unused.png"]
_spec = importlib.util.spec_from_file_location("duel_backdrop", os.path.join(HERE, "duel-backdrop-render.py"))
B = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(B)

# 地面は描かない（透明＝試合の3Dの地面がそのまま見える）。観客側へ写り込む細い網の線は下で張り直す
GROUND = ("turf", "infield_", "warning_zone", "ground_", "field_lines", "home_circle", "mound", "base_",
          "home_plate", "pitcher_", "coach_boxes", "bullpen", "island_ground")
SEAT_KEEP = ("infield_seat", "infield_net")
WALL = ("fence_foul",)
# 画面に入る範囲だけ残す（本塁後方。横は±4.4m だが影と席の端のため広めに）
KEEP_X = 9.0
STEP = 0.5          # 壁とスタンドの重なりを測る横の刻み[m]
SEAT_PITCH, ALWAYS_EMPTY = 0.52, 0.08


def is_ground(g):
    return g.startswith(GROUND) and not g.startswith(SEAT_KEEP)


def load(path):
    mats, m = {}, None
    for l in open(path[:-4] + ".mtl"):
        t = l.split()
        if t[:1] == ["newmtl"]:
            m = t[1]
        elif t[:1] == ["Kd"]:
            mats[m] = tuple(srgb_to_lin(float(x)) for x in t[1:4])
    V, parts, g, m = [], {}, "", None
    for l in open(path):
        if l.startswith("v "):
            V.append(tuple(map(float, l.split()[1:4])))
        elif l.startswith("o "):
            g = l[2:].strip()
        elif l.startswith("usemtl "):
            m = l[7:].strip()
        elif l.startswith("f "):
            if is_ground(g):
                continue
            p = [V[int(t.split("/")[0]) - 1] for t in l.split()[1:]]
            ys = [q[1] for q in p]
            if max(ys) < 0.08 and max(ys) - min(ys) < 0.02:      # 名前では拾えない地面（ファウル側の人工芝など）
                continue
            if min(q[2] for q in p) > -8 or min(q[0] for q in p) > KEEP_X or max(q[0] for q in p) < -KEEP_X:
                continue
            parts.setdefault(g, []).append((p, mats.get(m, (0.5, 0.5, 0.5))))
    return parts


def srgb_to_lin(c):
    return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4


MASK = (1 << 64) - 1


def mix(z):
    z = (z + 0x9E3779B97F4A7C15) & MASK
    z = ((z ^ (z >> 30)) * 0xBF58476D1CE4E5B9) & MASK
    z = ((z ^ (z >> 27)) * 0x94D049BB133111EB) & MASK
    return z ^ (z >> 31)


def seat_hash(a, b):
    return mix(mix((a * 0x9E3779B97F4A7C15 + 705) & MASK) ^ ((b + 0x632BE59BD9B4E019) & MASK))


def u01(h, k):
    return (mix((h + k * 0xD1B54A32D192ED03) & MASK) >> 40) / float(1 << 24)


def people(path, layers, push):
    """DuelCrowdBaker.Build と同じ席・同じ層分け。入りが変わっても同じ席には同じ人（乱数は席ごと）。"""
    mb, n_in = B.MB("people"), 0
    rows = [l.rstrip("\n").split("\t") for l in open(path) if l[0] != "#"]
    for ri, r in enumerate(rows):
        t0, t1, r0, r1, y, tread = map(float, r[1:7])
        back = float(r[8])
        d = (t1 - t0 + math.pi) % (2 * math.pi) - math.pi
        n = int(abs(d) * (0.5 * (r0 + r1) + tread * 0.5) / SEAT_PITCH)
        outfield, backstop = r[0].startswith("stand_outfield"), r[0] == "stand_backstop"
        for s in range(n):
            f = (s + 0.5) / n
            th, rb = t0 + d * f, r0 + (r1 - r0) * f + tread - back
            x, z = rb * math.sin(th), rb * math.cos(th)
            if z > -8 or abs(x) > 6.5 or y > 9:
                continue
            h = seat_hash(ri, s)
            u = u01(h, 0)
            if u < ALWAYS_EMPTY:
                continue
            bias = -0.18 if backstop else 0.22 if outfield else 0.0
            score = min(1.0, max(0.0, (u - ALWAYS_EMPTY) / (1 - ALWAYS_EMPTY) + bias))
            if min(2, int(score * 3)) >= layers:
                continue
            shift = Matrix.Translation(B.U(0.0, 0.0, -pushed(push, x)))
            B.person(mb, shift @ B.frame(rb, th, y) @ Matrix.Translation(((u01(h, 1) - 0.5) * 0.10, 0, 0)), random.Random(h ^ SALT))
            n_in += 1
    return mb, n_in


def strips(p):
    """多角形を x の STEP 刻みで縦に切り分ける（横に長い面でも、下げ量が途中で効くように）。"""
    lo, hi = min(q[0] for q in p), max(q[0] for q in p)
    k0, k1 = max(lo, -KEEP_X), min(hi, KEEP_X)
    cuts = [k * STEP for k in range(math.ceil(k0 / STEP), math.floor(k1 / STEP) + 1)]
    for c in cuts:
        if not lo < c < hi:
            continue
        left, right = [], []
        for i in range(len(p)):
            a, b = p[i], p[(i + 1) % len(p)]
            if a[0] <= c:
                left.append(a)
            if a[0] >= c:
                right.append(a)
            if (a[0] - c) * (b[0] - c) < 0:
                f = (c - a[0]) / (b[0] - a[0])
                m = tuple(a[j] + (b[j] - a[j]) * f for j in range(3))
                left.append(m)
                right.append(m)
        if len(left) >= 3:
            yield left
        p = right
        if len(p) < 3:
            return
    yield p


def stadium_mesh(parts, name, pick, push=None):
    mb = B.MB(name)
    for g, faces in parts.items():
        if not pick(g):
            continue
        move = push is not None and max(push.values()) > 0.03 and g != "backstop"
        for face, c in faces:
            for p in strips(face) if move else (face,):
                i = len(mb.v)
                mb.v.extend(tuple(B.U(q[0], q[1], q[2] - (pushed(push, q[0]) if move else 0.0))) for q in p)
                mb.f.append([i + k for k in range(len(p))])
                mb.c.append(c)
                mb.s.append(False)
    return mb


def wall_section(parts):
    """本塁の真後ろ（x=0 の断面）の壁の（本塁からの距離, 天端の高さ）。壁の部位が無ければスタンドの前縁を壁とみなす。"""
    for names in (WALL, ("stand_backstop",)):
        cut = []
        for g in names:
            for p, _ in parts.get(g, []):
                for i in range(len(p)):
                    a, b = p[i], p[(i + 1) % len(p)]
                    if a[0] * b[0] <= 0 and a[0] != b[0]:
                        f = a[0] / (a[0] - b[0])
                        cut.append((-(a[2] + (b[2] - a[2]) * f), a[1] + (b[1] - a[1]) * f))
        if cut:
            r = min(c[0] for c in cut)
            return r, max(y for d, y in cut if d < r + 0.45 and y < 3.0)
    raise SystemExit("本塁の後ろに壁もスタンドも無い: " + NAME)


def section(parts, names, x0):
    """x=x0 の縦の断面の点（本塁からの奥行き, 高さ）。"""
    out = []
    for g in names:
        for p, _ in parts.get(g, []):
            for i in range(len(p)):
                a, b = p[i], p[(i + 1) % len(p)]
                if (a[0] - x0) * (b[0] - x0) <= 0 and a[0] != b[0]:
                    f = (x0 - a[0]) / (b[0] - a[0])
                    out.append((-(a[2] + (b[2] - a[2]) * f), a[1] + (b[1] - a[1]) * f))
    return out



def stand_push(parts):
    """スタンドの前縁が壁へめり込んでいる古いモデル（広島・宮城・北海道）で、横位置ごとにスタンドを下げる量[m]。"""
    table = {}
    for k in range(int(-KEEP_X / STEP), int(KEEP_X / STEP) + 1):
        wall = [d for d, y in section(parts, WALL, k * STEP) if y < 2.0]
        front = [d for d, y in section(parts, ("stand_backstop",), k * STEP) if y < 2.0]
        # 壁は背面（奥の面）まで。遠くの面（ダグアウト脇の折れなど）は数えない
        back = max((d for d in wall if d < min(wall) + 0.6), default=0.0)
        table[k] = max(0.0, back + 0.02 - min(front)) if wall and front else 0.0
    return table


def pushed(table, x):
    k = max(-KEEP_X, min(KEEP_X - 1e-6, x)) / STEP
    i = math.floor(k)
    return table.get(i, 0.0) * (i + 1 - k) + table.get(i + 1, 0.0) * (k - i)


def main():
    t = time.time()
    src = os.path.join(HERE, "..", "data", "stadiums", NAME + ".obj")
    parts = load(src)
    os.makedirs(OUTDIR, exist_ok=True)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    sc = bpy.context.scene
    vm = B.vcol_material()
    wall = stadium_mesh(parts, "wall", lambda g: g in WALL)
    if wall.v:
        wall.finish(vm)
    B.setup_scene(sc, WIDTH, SAMPLES)
    sc.render.threads_mode = "FIXED"
    sc.render.threads = THREADS

    def shoot(tag, samples):
        sc.cycles.samples = samples
        sc.render.filepath = os.path.join(os.path.abspath(OUTDIR), f"{NAME}_{tag}.png")
        bpy.ops.render.render(write_still=True)

    # 地面は描かないので、地下まで延びた面（遠くの土手・建物の根元）が透けて見えることがある。地面の高さに
    # 「抜き」の板を1枚置いて隠す（カメラにだけ効く＝明るさは変えない）
    gm = B.MB("ground_holdout")
    gm.quad([B.U(-400, 0, -400), B.U(400, 0, -400), B.U(400, 0, 77), B.U(-400, 0, 77)], (0, 0, 0))
    ground = gm.finish(vm)
    ground.is_holdout = True
    ground.visible_shadow = ground.visible_diffuse = ground.visible_glossy = ground.visible_transmission = False

    shoot("wall", 8)
    # 細い菱形の網（標準球場の絵と同じもの）。壁の天端から上、壁のすぐ後ろに張る
    wall_r, wall_top = wall_section(parts)
    B.BACK_R, B.WALL_H = wall_r - 0.10, wall_top - 0.07      # build_net は半径 BACK_R+0.25・高さ WALL_H+0.07 から張る
    B.build_net(B.net_material())
    push = stand_push(parts)
    print("push", max(push.values()))
    stadium_mesh(parts, "stand", lambda g: g not in WALL, push).finish(vm)
    print("parts", {g: len(f) for g, f in parts.items()})
    for tag in TURNOUTS:
        mb, n = people(src[:-4] + ".seats.tsv", LAYERS[tag], push)
        ob = mb.finish(vm) if n else None
        shoot(tag, SAMPLES)
        print(f"[{NAME}] {tag} 客 {n} 人 {time.time() - t:.0f}s", flush=True)
        if ob:
            bpy.data.objects.remove(ob)


if __name__ == "__main__":
    main()
