# 対決ビューの一枚絵の背景（標準球場・本塁後方）を Blender で描く試作。
#   blender --background --python tools/duel-backdrop-render.py -- <out.png の絶対パス> [width] [samples] [--only-wall] [--no-net] [--fill=0.93]
#   --fill は観客の入り（座席が埋まる割合）。満員=0.93・半分=0.6・まばら=0.15（3Dの観客層 crowd_0..2 と同じ3段・issue #705）。
#   どの入りでも同じ席には同じ人が座る（少ない入りの客は多い入りの客の一部）。半分は前の列ほど埋まりやすい（まばらは一様＝対決ビューに映る前の列もがらがら）。
#   （出力は絶対パスで渡す。Cycles は CPU で描く＝--gpu は Metal で止まることがある。2048幅・96サンプルで約5分）
#   仕上げ（壁はくっきり・観客はぼかし・乗算済みアルファ・正方形）は tools/duel-backdrop-compose.py。
# 座標は Unity（本塁=原点・+x=一塁側・+z=センター・y上）で考え、U() で Blender へ写す。
# Unity は左手系なので (x,y,z)→(-x,-z,y) の鏡映を挟む（挟まないと左右が逆の絵になる）。
import math
import random
import sys

import bpy
import bmesh
from mathutils import Matrix, Vector

ARGS = sys.argv[sys.argv.index("--") + 1:]
POS = [a for a in ARGS if not a.startswith("--")]   # 「--」で始まらない引数だけを、出力・幅・サンプル数の順に読む
OUT = POS[0]
WIDTH = int(POS[1]) if len(POS) > 1 else 1920
SAMPLES = int(POS[2]) if len(POS) > 2 else 96
FILL = next((float(a.split("=", 1)[1]) for a in ARGS if a.startswith("--fill=")), 0.93)

D2R = math.pi / 180.0
BACK_R, WALL_H = 20.0, 1.2
BOWL_R, RISE, TREAD = 23.0, 0.42, 0.80
ROWS = 9
T_LO, T_HI = 152.5, 207.5          # 描く扇[度]（本塁の真後ろ=180）
AISLES = (157.5, 180.0, 202.5)     # 階段の列の始まり[度]（幅2.5°。標準球場の座席TSVと同じ）
COL = 2.5


def U(x, y, z):
    return Vector((-x, -z, y))


def pol(r, t, y=0.0):
    return U(r * math.sin(t), y, r * math.cos(t))


def lin(h):
    def f(c):
        c /= 255.0
        return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4
    return (f((h >> 16) & 255), f((h >> 8) & 255), f(h & 255))


def frame(r, t, y):
    """極座標の点に置き、局所+Yを本塁へ向ける行列。"""
    return Matrix.Translation(pol(r, t, y)) @ Matrix.Rotation(-t, 4, "Z")


class MB:
    """頂点・面・面ごとの色を Python のリストに溜めて、最後に1つのメッシュにする（bmesh.ops は遅い）。"""
    MAT = None
    _sph = {}

    def __init__(self, name):
        self.name = name
        self.v, self.f, self.c, self.s = [], [], [], []

    def _add(self, verts, faces, M, c, smooth):
        base = len(self.v)
        self.v.extend((M @ Vector(p))[:] for p in verts)
        for fc in faces:
            self.f.append([base + i for i in fc])
            self.c.append(c)
            self.s.append(smooth and len(fc) <= 4)

    def box(self, M, size, c):
        hx, hy, hz = size[0] / 2, size[1] / 2, size[2] / 2
        vs = [(-hx, -hy, -hz), (hx, -hy, -hz), (hx, hy, -hz), (-hx, hy, -hz),
              (-hx, -hy, hz), (hx, -hy, hz), (hx, hy, hz), (-hx, hy, hz)]
        fs = [(0, 3, 2, 1), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)]
        self._add(vs, fs, M, c, False)

    def ball(self, M, rad, c, u=14, v=9):
        key = (u, v)
        if key not in MB._sph:
            vs, fs = [(0, 0, -1)], []
            for j in range(1, v):
                ph = -math.pi / 2 + math.pi * j / v
                for i in range(u):
                    th = 2 * math.pi * i / u
                    vs.append((math.cos(ph) * math.cos(th), math.cos(ph) * math.sin(th), math.sin(ph)))
            vs.append((0, 0, 1))
            top = len(vs) - 1
            for i in range(u):
                fs.append((0, 1 + (i + 1) % u, 1 + i))
                fs.append((top, 1 + (v - 2) * u + i, 1 + (v - 2) * u + (i + 1) % u))
            for j in range(v - 2):
                for i in range(u):
                    a0, a1 = 1 + j * u + i, 1 + j * u + (i + 1) % u
                    fs.append((a0, a1, a1 + u, a0 + u))
            MB._sph[key] = (vs, fs)
        vs, fs = MB._sph[key]
        self._add(vs, fs, M @ Matrix.Diagonal((rad[0], rad[1], rad[2], 1.0)), c, True)

    def cone(self, M, r1, r2, depth, c, seg=12, sy=1.0):
        vs, fs = [], []
        for i in range(seg):
            th = 2 * math.pi * i / seg
            vs.append((r1 * math.cos(th), r1 * math.sin(th) * sy, -depth / 2))
        for i in range(seg):
            th = 2 * math.pi * i / seg
            vs.append((r2 * math.cos(th), r2 * math.sin(th) * sy, depth / 2))
        for i in range(seg):
            j = (i + 1) % seg
            fs.append((i, j, j + seg, i + seg))
        fs.append(tuple(reversed(range(seg))))
        fs.append(tuple(range(seg, 2 * seg)))
        self._add(vs, fs, M, c, True)

    def limb(self, M, p0, p1, r0, r1, c):
        p0, p1 = Vector(p0), Vector(p1)
        d = p1 - p0
        rot = d.to_track_quat("Z", "Y").to_matrix().to_4x4()
        self.cone(M @ Matrix.Translation((p0 + p1) / 2) @ rot, r0, r1, d.length, c, seg=8)

    def quad(self, pts, c):
        self._add([tuple(p) for p in pts], [(0, 1, 2, 3)], Matrix.Identity(4), c, False)

    def finish(self, mat):
        me = bpy.data.meshes.new(self.name)
        me.from_pydata(self.v, [], self.f)
        me.polygons.foreach_set("use_smooth", self.s)
        ca = me.color_attributes.new("Col", "FLOAT_COLOR", "CORNER")
        flat = []
        for fc, c in zip(self.f, self.c):
            flat.extend((c[0], c[1], c[2], 1.0) * len(fc))
        ca.data.foreach_set("color", flat)
        me.update()
        ob = bpy.data.objects.new(self.name, me)
        bpy.context.scene.collection.objects.link(ob)
        me.materials.append(mat)
        return ob


# ---------------------------------------------------------------- materials
def vcol_material():
    m = bpy.data.materials.new("vcol")
    m.use_nodes = True
    nt = m.node_tree
    b = nt.nodes["Principled BSDF"]
    a = nt.nodes.new("ShaderNodeAttribute")
    a.attribute_name = "Col"
    nt.links.new(a.outputs["Color"], b.inputs["Base Color"])
    b.inputs["Roughness"].default_value = 0.95
    for k in ("Specular IOR Level", "Specular"):
        if k in b.inputs:
            b.inputs[k].default_value = 0.05
    return m


def net_material(cell=0.045, line=0.0022):
    """菱形の網。UV はメートル。線の所だけ暗い色、他は素通し。"""
    m = bpy.data.materials.new("net")
    m.use_nodes = True
    nt = m.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    uv = nt.nodes.new("ShaderNodeUVMap")
    sep = nt.nodes.new("ShaderNodeSeparateXYZ")
    nt.links.new(uv.outputs["UV"], sep.inputs[0])

    def math_node(op, a, b=None):
        n = nt.nodes.new("ShaderNodeMath")
        n.operation = op
        for i, v in enumerate((a, b)):
            if v is None:
                continue
            if isinstance(v, (int, float)):
                n.inputs[i].default_value = v
            else:
                nt.links.new(v, n.inputs[i])
        return n.outputs[0]

    def band(expr):
        s = math_node("DIVIDE", expr, cell * math.sqrt(2.0))
        f = math_node("FRACT", s)
        d = math_node("ABSOLUTE", math_node("SUBTRACT", f, 0.5))      # 0..0.5（0.5が線の中心）
        return math_node("GREATER_THAN", d, 0.5 - line / (cell * math.sqrt(2.0)))

    a = band(math_node("ADD", sep.outputs[0], sep.outputs[1]))
    b = band(math_node("SUBTRACT", sep.outputs[0], sep.outputs[1]))
    mask = math_node("MAXIMUM", a, b)
    tr = nt.nodes.new("ShaderNodeBsdfTransparent")
    df = nt.nodes.new("ShaderNodeBsdfDiffuse")
    df.inputs["Color"].default_value = (*lin(0x2A3A32), 1.0)
    mix = nt.nodes.new("ShaderNodeMixShader")
    nt.links.new(mask, mix.inputs[0])
    nt.links.new(tr.outputs[0], mix.inputs[1])
    nt.links.new(df.outputs[0], mix.inputs[2])
    nt.links.new(mix.outputs[0], out.inputs["Surface"])
    return m


# ---------------------------------------------------------------- palette
SHIRTS = [(0xF0EFE8, 26), (0x2C3A5C, 12), (0x9A9A96, 8), (0x2A2A2C, 5), (0x7FA6CC, 10),
          (0xC2493B, 8), (0xE0B93C, 7), (0x5E8C5A, 6), (0xD89AAE, 5), (0xE58E3C, 4),
          (0xBFD8E8, 5), (0x4E7FB8, 4)]
SKINS = [0xD9A57C, 0xC9956E, 0xE2B48E, 0xB98560]
HAIRS = [(0x221E1C, 60), (0x3A2C24, 22), (0x8E8C88, 12), (0xC8C6C0, 6)]
PANTS = [0x3A4660, 0x2C2C30, 0x8A7F6A, 0xB8B2A2, 0x55606E]
CAPS = [(0xF0EFE8, 45), (0x2C3A5C, 25), (0xC2493B, 12), (0x2A2A2C, 10), (0xE0B93C, 8)]
STRAW, STRAW_BAND = 0xD9C08A, 0x5A4632
TOWELS = [0xF4F4F0, 0xF4F4F0, 0x4E7FB8, 0xE0B93C, 0xC2493B, 0xD89AAE]
MEGA = [0xE0B93C, 0xC2493B, 0x4E7FB8, 0xF0EFE8]
SEAT, SEAT_DARK = 0x2F65A0, 0x24507E
CONC_L, CONC_M, CONC_D = 0xD6D6D2, 0xB4B4B0, 0x8C8C88
YELLOW = 0xE8C53A
PAD, PAD_DARK, PAD_CAP = 0x2F6347, 0x1F4532, 0x3C7A58


def pick(rng, table):
    tot = sum(w for _, w in table)
    x = rng.random() * tot
    for v, w in table:
        x -= w
        if x <= 0:
            return v
    return table[-1][0]


# ---------------------------------------------------------------- seats & people
def seat(mb, M):
    mb.box(M @ Matrix.Translation((0, -0.045, 0.60)), (0.45, 0.05, 0.42), lin(SEAT))
    mb.box(M @ Matrix.Translation((0, 0.17, 0.40)), (0.45, 0.42, 0.05), lin(SEAT))
    mb.box(M @ Matrix.Translation((0, 0.05, 0.19)), (0.08, 0.20, 0.38), lin(0x4A4A4C))


def person(mb, M, rng):
    kid = rng.random() < 0.10
    s = rng.uniform(0.70, 0.78) if kid else rng.uniform(0.92, 1.06)
    shirt = lin(pick(rng, SHIRTS))
    skin = lin(rng.choice(SKINS))
    hair = lin(pick(rng, HAIRS))
    pants = lin(rng.choice(PANTS))
    pose = pick(rng, [("lap", 50), ("clap", 14), ("mega", 9), ("uchiwa", 12), ("cheer", 3), ("lean", 12)])
    lean = rng.uniform(-3, 5) * D2R
    if pose == "lean":
        lean = -rng.uniform(14, 22) * D2R
    yaw = rng.uniform(-14, 14) * D2R

    hips = Matrix.Translation((0, 0.13, 0.47))
    # 脚（傾けない）
    L = M @ hips @ Matrix.Diagonal((s, s, s, 1.0))
    for sx in (-1, 1):
        mb.limb(L, (sx * 0.09, 0.0, 0.0), (sx * 0.11, 0.42, 0.01), 0.078, 0.062, pants)
        mb.limb(L, (sx * 0.11, 0.43, 0.01), (sx * 0.11, 0.45, -0.44 / s), 0.056, 0.045, pants)
    B = M @ hips @ Matrix.Rotation(yaw, 4, "Z") @ Matrix.Rotation(lean, 4, "X") @ Matrix.Diagonal((s, s, s, 1.0))

    # 胴
    mb.cone(B @ Matrix.Translation((0, 0, 0.25)), 0.155, 0.200, 0.50, shirt, seg=12, sy=0.60)
    mb.ball(B @ Matrix.Translation((0, 0, 0.50)), (0.200, 0.120, 0.070), shirt)
    mb.cone(B @ Matrix.Translation((0, 0.005, 0.56)), 0.050, 0.046, 0.12, skin, seg=8)

    # 頭
    hy = rng.uniform(-28, 28) * D2R
    hp = rng.uniform(-8, 10) * D2R
    H = B @ Matrix.Translation((0, 0.012, 0.70)) @ Matrix.Rotation(hy, 4, "Z") @ Matrix.Rotation(hp, 4, "X")
    mb.ball(H, (0.092, 0.105, 0.118), skin)
    hat = pick(rng, [("none", 46), ("cap", 26), ("straw", 13), ("bucket", 9), ("towel", 6)])
    bald = hat == "none" and rng.random() < 0.05
    if not bald:
        mb.ball(H @ Matrix.Translation((0, -0.024, 0.022)), (0.099, 0.108, 0.119), hair)
        if rng.random() < 0.28 and not kid:      # 長い髪
            mb.ball(H @ Matrix.Translation((0, -0.060, -0.085)), (0.098, 0.060, 0.150), hair)
    if hat == "cap":
        c = lin(pick(rng, CAPS))
        mb.ball(H @ Matrix.Translation((0, -0.004, 0.046)), (0.103, 0.113, 0.086), c)
        mb.cone(H @ Matrix.Translation((0, 0.125, 0.040)) @ Matrix.Rotation(-10 * D2R, 4, "X"),
                0.086, 0.086, 0.012, c, seg=12, sy=1.15)
    elif hat == "straw":
        mb.cone(H @ Matrix.Translation((0, 0, 0.058)), 0.205, 0.205, 0.012, lin(STRAW), seg=16)
        mb.cone(H @ Matrix.Translation((0, 0, 0.108)), 0.106, 0.094, 0.095, lin(STRAW), seg=12)
        mb.cone(H @ Matrix.Translation((0, 0, 0.076)), 0.109, 0.108, 0.026, lin(STRAW_BAND), seg=12)
    elif hat == "bucket":
        c = lin(rng.choice([0xE9E4D4, 0x8A9A78, 0x2C3A5C, 0xBFD8E8]))
        mb.cone(H @ Matrix.Translation((0, 0, 0.085)), 0.150, 0.096, 0.105, c, seg=14)
    elif hat == "towel":
        mb.ball(H @ Matrix.Translation((0, -0.012, 0.040)), (0.104, 0.114, 0.095), lin(0xF4F4F0))

    # 首のタオル
    if rng.random() < 0.30:
        tw = lin(rng.choice(TOWELS))
        mb.ball(B @ Matrix.Translation((0, 0.0, 0.555)), (0.085, 0.092, 0.036), tw)

    # 腕
    def arm(sx, elbow, hand):
        sh = Vector((sx * 0.215, 0.0, 0.47))
        e, h = Vector(elbow), Vector(hand)
        mid = sh.lerp(e, 0.6)
        mb.limb(B, sh, mid, 0.052, 0.047, shirt)
        mb.limb(B, mid, e, 0.043, 0.040, skin)
        mb.ball(B @ Matrix.Translation(e), (0.040, 0.040, 0.040), skin, u=8, v=6)
        mb.limb(B, e, h, 0.039, 0.032, skin)
        mb.ball(B @ Matrix.Translation(h), (0.043, 0.043, 0.043), skin, u=8, v=6)

    lapL = ((-0.25, 0.06, 0.20), (-0.11, 0.31, 0.10))
    lapR = ((0.25, 0.06, 0.20), (0.11, 0.31, 0.10))
    if pose in ("lap", "lean"):
        arm(-1, *lapL)
        arm(1, *lapR)
    elif pose == "clap":
        arm(-1, (-0.24, 0.10, 0.22), (-0.035, 0.30, 0.38))
        arm(1, (0.24, 0.10, 0.22), (0.035, 0.30, 0.38))
    elif pose == "mega":
        arm(-1, *lapL)
        arm(1, (0.26, 0.17, 0.33), (0.07, 0.25, 0.62))
        c = lin(rng.choice(MEGA))
        mb.limb(B, (0.0, 0.13, 0.665), (0.0, 0.47, 0.72), 0.022, 0.098, c)
    elif pose == "uchiwa":
        arm(-1, *lapL)
        arm(1, (0.27, 0.12, 0.26), (0.17, 0.27, 0.46))
        c = lin(rng.choice([0xF4F4F0, 0xC2493B, 0x4E7FB8, 0xE0B93C]))
        mb.cone(B @ Matrix.Translation((0.17, 0.29, 0.60)) @ Matrix.Rotation(80 * D2R, 4, "X")
                @ Matrix.Rotation(rng.uniform(-25, 25) * D2R, 4, "Y"), 0.115, 0.115, 0.008, c, seg=14)
    elif pose == "cheer":
        if rng.random() < 0.5:
            arm(-1, (-0.31, 0.04, 0.60), (-0.27, 0.08, 0.90))
        else:
            arm(-1, *lapL)
        arm(1, (0.31, 0.04, 0.60), (0.27, 0.08, 0.90))


def build_stands(rng):
    global _DISCARD
    _DISCARD = MB("discard")              # 空席の人（描かない）
    mb = MB("stands")
    ppl = MB("people")
    step = 1.25
    n = int(round((T_HI - T_LO) / step))
    for k in range(ROWS):
        r0, y0, y1 = BOWL_R + k * TREAD, k * RISE, (k + 1) * RISE
        for i in range(n):
            a0, a1 = T_LO + i * step, T_LO + (i + 1) * step
            t0, t1 = a0 * D2R, a1 * D2R
            aisle = any(s <= a0 + 1e-6 and a1 <= s + COL + 1e-6 for s in AISLES)
            mb.quad([pol(r0, t0, y0), pol(r0, t1, y0), pol(r0, t1, y1), pol(r0, t0, y1)], lin(CONC_D))
            mb.quad([pol(r0, t0, y1), pol(r0, t1, y1), pol(r0 + TREAD, t1, y1), pol(r0 + TREAD, t0, y1)],
                    lin(CONC_L if aisle else CONC_M))
            if aisle:
                # 階段: 1段を半分ずつ（奥半分に中間の段）＋段鼻の黄色い線
                h = RISE / 2
                rm = r0 + TREAD / 2
                mb.quad([pol(rm, t0, y1), pol(rm, t1, y1), pol(rm, t1, y1 + h), pol(rm, t0, y1 + h)], lin(CONC_D))
                mb.quad([pol(rm, t0, y1 + h), pol(rm, t1, y1 + h), pol(r0 + TREAD, t1, y1 + h),
                         pol(r0 + TREAD, t0, y1 + h)], lin(CONC_L))
                for rr, yy in ((r0, y1), (rm, y1 + h)):
                    mb.quad([pol(rr, t0, yy + 0.004), pol(rr, t1, yy + 0.004),
                             pol(rr + 0.07, t1, yy + 0.004), pol(rr + 0.07, t0, yy + 0.004)], lin(YELLOW))
                    mb.quad([pol(rr - 0.002, t0, yy - 0.05), pol(rr - 0.002, t1, yy - 0.05),
                             pol(rr - 0.002, t1, yy), pol(rr - 0.002, t0, yy)], lin(YELLOW))
        # 座席と人（2.5°の列に2席）
        ncol = int(round((T_HI - T_LO) / COL))
        for c in range(ncol):
            a0 = T_LO + c * COL
            if any(abs(a0 - s) < 1e-6 for s in AISLES):
                continue
            for sidx in range(2):
                t = (a0 + COL * (sidx + 0.5) / 2) * D2R
                M = frame(r0 + TREAD - 0.20, t, y1)
                seat(mb, M)
                key = 1.0 - rng.random()          # 席ごとの「埋まりにくさ」（入りを変えても同じ値）
                if key >= 0.93:                   # 満員でも空いている席
                    continue
                if 0.5 <= FILL < 0.93:            # 半分の入りは前の列ほど埋まりやすい（平均はおよそ FILL）。まばらは寄せない
                    lim = FILL * (1.35 - 0.7 * k / (ROWS - 1))
                else:
                    lim = FILL
                # 人の形は空席でも引く＝乱数の並びを入りによらず揃える（同じ席に同じ人）
                person(ppl if key < lim else _DISCARD, M @ Matrix.Translation((rng.uniform(-0.02, 0.02), 0, 0)), rng)
    return mb, ppl


def build_wall():
    mb = MB("wall")
    step = 5.0
    n = int(round((T_HI - T_LO) / step))
    for i in range(n):
        tc = (T_LO + (i + 0.5) * step) * D2R
        w = BACK_R * step * D2R
        mb.box(frame(BACK_R + 0.17, tc, WALL_H / 2), (w + 0.05, 0.30, WALL_H), lin(PAD_DARK))
        # クッションの板（継ぎ目は板の間の隙間＝影で出す）
        mb.box(frame(BACK_R + 0.0, tc, 0.63), (w - 0.035, 0.09, 0.98), lin(PAD))
        mb.box(frame(BACK_R + 0.01, tc, 0.07), (w - 0.035, 0.07, 0.12), lin(PAD_DARK))
        mb.box(frame(BACK_R + 0.13, tc, WALL_H + 0.035), (w + 0.05, 0.40, 0.07), lin(PAD_CAP))
        mb.box(frame(BACK_R - 0.065, tc, WALL_H + 0.045), (w + 0.05, 0.02, 0.045), lin(YELLOW))
    return mb


def build_net(mat):
    me = bpy.data.meshes.new("net")
    bm = bmesh.new()
    uvl = bm.loops.layers.uv.new("UVMap")
    r = BACK_R + 0.25
    step = 1.25
    n = int(round((T_HI - T_LO) / step))
    y0, y1 = WALL_H + 0.07, 12.0
    for i in range(n):
        t0, t1 = (T_LO + i * step) * D2R, (T_LO + (i + 1) * step) * D2R
        vs = [bm.verts.new(p) for p in (pol(r, t0, y0), pol(r, t1, y0), pol(r, t1, y1), pol(r, t0, y1))]
        f = bm.faces.new(vs)
        uv = ((r * t0, y0), (r * t1, y0), (r * t1, y1), (r * t0, y1))
        for l, c in zip(f.loops, uv):
            l[uvl].uv = c
    bm.to_mesh(me)
    bm.free()
    ob = bpy.data.objects.new("net", me)
    bpy.context.scene.collection.objects.link(ob)
    me.materials.append(mat)
    ob.visible_shadow = False
    return ob


# ---------------------------------------------------------------- camera & light
def setup_scene(sc, width, samples):
    """対決のカメラ・光・描画設定。球場ごとの背景（tools/duel-backdrop-stadium.py）も同じものを使う。"""
    # カメラ（DuelCalibration.Default: Dist60・Aim(0,0.8,1)・俯角/横角は係数 0.0782/0.0668・16:9 の垂直画角2.9°）
    cam_z = 18.44 + 60.0
    dz = cam_z - 1.0
    pos = U(-dz * 0.0668, 0.8 + dz * 0.0782, cam_z)
    aim = U(0.0, 0.8, 1.0)
    cd = bpy.data.cameras.new("duel")
    cam = bpy.data.objects.new("duel", cd)
    sc.collection.objects.link(cam)
    cam.location = pos
    cam.rotation_euler = (aim - pos).to_track_quat("-Z", "Y").to_euler()
    half_h = math.tan(math.radians(2.9 / 2)) * 16.0 / 9.0
    cd.sensor_fit = "HORIZONTAL"
    cd.sensor_width = 36.0
    cd.lens = 18.0 / half_h
    cd.clip_start, cd.clip_end = 1.0, 500.0
    sc.camera = cam

    # 光（シェーダの _LightDir と同じ向き）
    sd = bpy.data.lights.new("sun", "SUN")
    sd.energy = 2.6
    sd.angle = 2.5 * D2R
    sd.color = (1.0, 0.97, 0.90)
    sun = bpy.data.objects.new("sun", sd)
    sc.collection.objects.link(sun)
    sun.rotation_euler = U(-0.35, -0.85, -0.4).to_track_quat("-Z", "Y").to_euler()
    w = bpy.data.worlds.new("w")
    w.use_nodes = True
    bg = w.node_tree.nodes["Background"]
    bg.inputs["Color"].default_value = (0.72, 0.84, 1.0, 1.0)
    bg.inputs["Strength"].default_value = 0.75
    sc.world = w

    sc.render.engine = "CYCLES"
    sc.cycles.samples = samples
    sc.cycles.use_denoising = True
    try:
        if "--gpu" not in ARGS:
            raise RuntimeError("cpu")
        prefs = bpy.context.preferences.addons["cycles"].preferences
        prefs.compute_device_type = "METAL"
        prefs.get_devices()
        for d in prefs.devices:
            d.use = True
        sc.cycles.device = "GPU"
    except Exception as e:      # CPU で描く
        print("gpu off:", e)
    sc.cycles.max_bounces = 4
    sc.cycles.transparent_max_bounces = 8
    sc.render.film_transparent = True
    sc.view_settings.view_transform = "Standard"
    sc.view_settings.look = "None"
    sc.render.resolution_x = width
    sc.render.resolution_y = width * 3 // 4       # 4:3（欄の縦横比の下限。横の画角は常に同じ）
    sc.render.image_settings.file_format = "PNG"
    sc.render.image_settings.color_mode = "RGBA"


# ---------------------------------------------------------------- scene
def main():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    sc = bpy.context.scene
    rng = random.Random(20261205)
    import time; T0=time.time()
    vm = vcol_material()
    MB.MAT = vm
    if "--only-wall" in ARGS:      # 壁だけ（ぼかしの切り分け用のマスク）
        build_wall().finish(vm)
    else:
        stands, ppl = build_stands(rng)
        print("built", time.time()-T0, flush=True)
        stands.finish(vm)
        ppl.finish(vm)
        build_wall().finish(vm)
        if "--no-net" not in ARGS:
            build_net(net_material())

    setup_scene(sc, WIDTH, SAMPLES)
    sc.render.filepath = OUT
    print("render start", time.time()-T0, flush=True)
    bpy.ops.render.render(write_still=True)


if __name__ == "__main__":     # tools/duel-crowd-atlas-render.py が人の形（person）だけ借りる
    main()
