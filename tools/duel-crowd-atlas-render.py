# 【試作】外野などの観客を「板人形」で描くための絵（人形を 8×8 に並べた1枚）を Blender で描く。
#   blender --background --python tools/duel-crowd-atlas-render.py -- <out.png の絶対パス> [cell_px] [samples]
# 人の形は対決ビューの一枚絵の背景（tools/duel-backdrop-render.py の person）と同じ＝ネット裏の絵と同じ客になる。
# 1体ぶんのマスは幅 0.8m × 高さ 1.6m（足元＝マスの下端から 0.05m 上）。並びは左上から右へ、行は上から下。
# 板の置き方（マスの寸法・足元の位置）は Assets/Editor/DuelCrowdBaker.cs の Sprite* 定数と揃える。
# 正面から水平に見た平行投影。光は正面上からの弱い太陽＋空の明るさ（陰影は Unity 側の光でもう一度付く）。
import importlib.util
import os
import random
import sys

import bpy
from mathutils import Matrix, Vector

ARGS = sys.argv[sys.argv.index("--") + 1:]
OUT = ARGS[0]
CELL_PX = int(ARGS[1]) if len(ARGS) > 1 else 128
SAMPLES = int(ARGS[2]) if len(ARGS) > 2 else 48

COLS, ROWS = 8, 8
CW, CH = 0.8, 1.6        # マスの幅・高さ[m]
FOOT = 0.05              # マスの下端から足元（踏面）までの高さ[m]

spec = importlib.util.spec_from_file_location(
    "duel_backdrop", os.path.join(os.path.dirname(os.path.abspath(__file__)), "duel-backdrop-render.py"))
bd = importlib.util.module_from_spec(spec)
spec.loader.exec_module(bd)


def main():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    sc = bpy.context.scene
    rng = random.Random(20261206)
    vm = bd.vcol_material()
    ppl = bd.MB("people")
    for i in range(COLS * ROWS):
        c, r = i % COLS, i // COLS
        # カメラは +Y から -Y を見る＝画面の右は -X。左上のマスが i=0 になるよう X を負へ並べる
        x = -(c + 0.5) * CW
        z = (ROWS - 1 - r) * CH + FOOT
        bd.person(ppl, Matrix.Translation((x, 0.0, z)), rng)   # 人の局所 +Y（本塁側）＝カメラ側
    ppl.finish(vm)

    cd = bpy.data.cameras.new("atlas")
    cd.type = "ORTHO"
    cd.ortho_scale = ROWS * CH            # 縦長の画像なので長い辺＝高さ
    cam = bpy.data.objects.new("atlas", cd)
    sc.collection.objects.link(cam)
    cam.location = (-COLS * CW / 2, 20.0, ROWS * CH / 2)
    cam.rotation_euler = Vector((0.0, -1.0, 0.0)).to_track_quat("-Z", "Y").to_euler()
    cd.clip_start, cd.clip_end = 1.0, 60.0
    sc.camera = cam

    sd = bpy.data.lights.new("sun", "SUN")
    sd.energy = 1.6
    sd.angle = 8.0 * bd.D2R
    sd.color = (1.0, 0.97, 0.90)
    sun = bpy.data.objects.new("sun", sd)
    sc.collection.objects.link(sun)
    sun.rotation_euler = Vector((0.30, -0.75, -0.60)).to_track_quat("-Z", "Y").to_euler()
    w = bpy.data.worlds.new("w")
    w.use_nodes = True
    bg = w.node_tree.nodes["Background"]
    bg.inputs["Color"].default_value = (0.80, 0.88, 1.0, 1.0)
    bg.inputs["Strength"].default_value = 1.0
    sc.world = w

    sc.render.engine = "CYCLES"
    sc.cycles.samples = SAMPLES
    sc.cycles.use_denoising = True
    sc.cycles.max_bounces = 3
    sc.render.film_transparent = True
    sc.view_settings.view_transform = "Standard"
    sc.view_settings.look = "None"
    sc.render.resolution_x = COLS * CELL_PX
    sc.render.resolution_y = ROWS * CELL_PX * 2
    sc.render.image_settings.file_format = "PNG"
    sc.render.image_settings.color_mode = "RGBA"
    sc.render.filepath = OUT
    bpy.ops.render.render(write_still=True)


main()
