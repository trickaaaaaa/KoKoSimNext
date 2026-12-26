#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
外部で作った球場モデル（OBJ＋MTL）を、試合の3D球場として焼ける形へ変換する（issue #904）。

    python3 -I tools/stadium-import.py <src.obj> <out_base> --wing 97.5 --center 120 [--std data/stadiums/standard]
    例: python3 -I tools/stadium-import.py ~/Downloads/jingu-stadium.obj data/stadiums/jingu --wing 97.5 --center 120
    左右非対称（issue #959）: --wing の代わりに --left 97 --right 99（+X 側＝一塁側＝右翼）
    例: python3 -I tools/stadium-import.py ~/Downloads/hokkaido-ballpark.obj data/stadiums/hokkaido_ballpark --left 97 --right 99 --center 121
    焼き済みの OBJ だけ直す（元モデルが無いとき）: python3 -I tools/stadium-import.py --retrofit-foul-lines data/stadiums/koshien
                                               python3 -I tools/stadium-import.py --retrofit-coach-boxes data/stadiums/koshien

出力: <out_base>.obj / .mtl / .seats.tsv（tools/stadium-gen.py と同じ書式＝DuelStadiumBaker がそのまま焼ける）

やること（手作業で直さない。元のOBJを入れ直せば同じ結果になる）:
  1. 本塁（home_plate の中心）を原点へ平行移動する
  2. 地面の層（芝・土・ライン等）の高さを詰める。
     2b. フェンスの曲線を engine の弧に寄せる（フェンスから外を半径方向に。内野は動かさない）
     2c. ファウルラインの本塁側の端を、打席のボックスの前側の白線まで移す（外部モデルはボックスの内側まで引いている・issue #1933）
外部モデルは層を数cmずつ積んでいるが、
     ゲームは選手の足を y=0 に置くので、そのままだと内野で足が埋まる。重なり順は保つ
  3. 判定と照合する部品（マウンド・投手板・塁・本塁）を standard の検証済み部品に差し替える。コーチスボックスの枠も standard のを足す
     3b. 外部モデルが白線に描いている四角いコーチスボックスは抜く（standard のコの字と重なって四角に見える）
     （外部モデルの一塁ベースは中心が塁線上＝半分ファウル側にはみ出す置き方で、検証に落ちる）
  4. 透過の部位（防球ネット等）を捨てる（球場のシェーダは不透明の単色で塗るので壁になる）
  5. ゲームが名前で探す部位の名前を standard に揃える（fence_outfield / stand_* / backscreen / scoreboard）
     スタンドは方位で ネット裏・一塁側・三塁側・外野左右 に分ける（standard と同じ境目）
  6. 色を線形→sRGB に直す（three.js の書き出しは線形。standard の MTL は sRGB）
  7. 座席の列（.seats.tsv）を、本塁からの光線と座面の交差で作る（観客を座らせる場所）
  8. 頂点・法線を共有して書き出す（面ごとの法線＝フラットシェード）

焼いた寸法（判定と同じ両翼・中堅と、モデルのフェンス高）は OBJ 先頭の `# kokosim:` 行に書く
（左右同値は `wing=`、非対称は `left=` `right=`）。
Unity 側はこれを基準に、試合の球場寸法へ外野を変形する。
"""

import argparse
import collections
import fnmatch
import importlib.util
import math
import os
import sys

# ── 部位の扱い ─────────────────────────────────────────────

# 地面の層。元の高さ → 詰めた高さ（2mm刻みで重なり順を保つ）
GROUND = {
    "ground_apron", "turf_base", "turf_stripes", "warning_zone", "infield_brown", "infield_grass",
    "base_cutout_1b", "base_cutout_2b", "base_cutout_3b", "mound_circle", "home_circle",
    "field_lines", "bullpens", "bullpen_mounds",
}
GROUND_STEP = 0.002
FENCE_PANEL_MAX_M = 2.5   # フェンスの板の水平の長さの上限
BELOW_GROUND_M = -0.02   # これ以下の高さの層は「地面の下」とみなす

# ファウルライン（field_lines の塁線に沿う細い帯）の本塁側の端を置く位置（issue #1933）。
# 5球場のボックスの前側の白線は z=0.88〜0.95＝中心 0.915。帯の端の中心をここへ置くと端（z≈0.88〜0.95）が白線に重なる
FOUL_LINE_START_Z = 0.915
FOUL_LINE_NEAR_M = 3.0   # 本塁からこの距離より内にある頂点が「始点側」
FOUL_LINE_FAR_M = 30.0   # 本塁からこの距離より外にある頂点がある帯だけが塁線（ボックス・コーチスボックスの枠は短い）

# standard の検証済み部品に差し替える（外部モデル側は捨てる）
REPLACE_DROP = {"pitcher_mound", "pitcher_plate", "home_plate", "first_base", "second_base", "third_base"}
REPLACE_TAKE = ["mound", "pitcher_rubber", "base_first", "base_second", "base_third", "home_plate", "coach_boxes"]

# 名前を揃える（複数を1つにまとめるものもある）
RENAME = {
    "outfield_fence": "fence_outfield",
    "outfield_fence_top_line": "fence_outfield",   # フェンスと一緒に高さを変形させる
    "infield_wall": "fence_foul",
    "backstop_frame": "backstop",
    "batters_eye": "backscreen",
    "batters_eye_roof": "backscreen",
    "scoreboard_body": "scoreboard",
    "scoreboard_screen": "scoreboard",
    "scoreboard_video": "scoreboard",
    "scoreboard_display": "scoreboard",
    "scoreboard_structure": "scoreboard",
    "ad_board_l": "scoreboard",
    "ad_board_c": "scoreboard",
    "ad_board_r": "scoreboard",
}

# 方位で分けるスタンド（面の重心の方位で決める）
# 座席前面（*_seat_fronts）と外野上段のウィング席（wing_seat_*・横浜・広島）も同じ stand_* へ寄せる
# （寄せないと、ネット裏スタンドを隠しても残る／本塁打の球が当たらない）。ウィング席の座席列は作らない＝空席のまま
# 名前の列挙ではなくパターンで判定する（設計書13 §6.3）＝将来 wing_seat_upper のような部位が来ても取りこぼさない
INFIELD_STANDS = {"infield_seats", "infield_steps"}
OUTFIELD_STANDS = {"outfield_seats", "outfield_steps"}
SEAT_FRONTS_PATTERN = "*_seat_fronts"   # 接頭辞が infield_ なら内野、それ以外は外野
WING_SEAT_PATTERN = "wing_seat_*"       # 外野上段の張り出し


def stand_side(g):
    """部位 g が寄せ先のスタンドなら "infield" / "outfield"、スタンドでなければ None。"""
    if g in INFIELD_STANDS:
        return "infield"
    if g in OUTFIELD_STANDS or fnmatch.fnmatchcase(g, WING_SEAT_PATTERN):
        return "outfield"
    if fnmatch.fnmatchcase(g, SEAT_FRONTS_PATTERN):
        return "infield" if g.startswith("infield_") else "outfield"
    return None


SEAT_GROUPS = {"infield_seats", "outfield_seats"}
BACKSTOP_DEG = 110.0   # standard の座席TSVと同じ境目（|θ|≥110°＝ネット裏）

# 座席の列の作り方
SEAT_SAMPLE_DEG = 0.25     # 光線の刻み
SEAT_SEGMENT_SAMPLES = 8   # 1行にまとめる光線の数（2°ごと）
SEAT_ABOVE_TREAD = 0.40    # 座面は踏面の0.40m上（DuelCrowdBaker の前提）
SEAT_BACK_IN = 0.22        # standard と同じ


def srgb(c):
    c = max(0.0, min(1.0, c))
    return 12.92 * c if c <= 0.0031308 else 1.055 * c ** (1 / 2.4) - 0.055


def parse_obj(path):
    """OBJ の頂点・部位（o / g）・材質・面を読む。
    issue #1255 で広げた範囲: 負の（相対）頂点番号・`g` だけで部位を切るファイル・部位宣言より前の面・
    引数の無い usemtl。どれも以前は黙って誤読するか KeyError で落ちていた。"""
    V, groups = [], collections.OrderedDict()
    grp = mat = None
    mtllib = None
    saw_o = False
    with open(path) as fh:
        for line in fh:
            t = line.split()
            if not t:
                continue
            if t[0] == "v":
                V.append(tuple(float(x) for x in t[1:4]))
            elif t[0] == "o" or (t[0] == "g" and not saw_o):
                # o があるファイルでは g は材質グループ程度の意味なので部位にしない（Blender の書き出しは o）
                saw_o = saw_o or t[0] == "o"
                grp = line.split(None, 1)[1].strip() if len(t) > 1 else "default"
                groups.setdefault(grp, [])
            elif t[0] == "usemtl":
                mat = t[1] if len(t) > 1 else None
            elif t[0] == "mtllib" and len(t) > 1:
                mtllib = t[1]
            elif t[0] == "f":
                if grp is None:
                    grp = "default"
                    groups.setdefault(grp, [])
                idx = []
                for tok in t[1:]:
                    n = int(tok.split("/")[0])
                    idx.append(n - 1 if n > 0 else len(V) + n)   # 負は「直前から数えた」相対番号
                for k in range(1, len(idx) - 1):   # 多角形は扇に割る
                    groups[grp].append((mat, (idx[0], idx[k], idx[k + 1])))
    return V, groups, mtllib


def parse_mtl(path):
    out, cur = collections.OrderedDict(), None
    if not path or not os.path.exists(path):
        return out
    with open(path) as fh:
        for line in fh:
            t = line.split()
            if not t:
                continue
            if t[0] == "newmtl":
                cur = t[1]
                out[cur] = {"Kd": (1.0, 0.0, 1.0), "d": 1.0}
                has_d = False
            elif t[0] == "Kd" and cur:
                out[cur]["Kd"] = tuple(float(x) for x in t[1:4])
            elif t[0] == "d" and cur:
                out[cur]["d"] = float(t[1])
                has_d = True
            elif t[0] == "Tr" and cur and not has_d:
                out[cur]["d"] = 1.0 - float(t[1])   # Tr は透明度（＝1−d）。d があれば d を優先（行の順は問わない）
    return out


def faces_without_material(groups):
    """材質（usemtl）より前に書かれた面を、部位ごとに数える（部位名 -> 枚数）。書き出しで型のエラーになる前に理由を出すため。"""
    return {g: n for g, n in ((g, sum(1 for m, _ in faces if m is None)) for g, faces in groups.items()) if n}


def centroid(pts):
    n = len(pts)
    return (sum(p[0] for p in pts) / n, sum(p[1] for p in pts) / n, sum(p[2] for p in pts) / n)


def theta_deg(x, z):
    return math.degrees(math.atan2(x, z))


def stand_name(side, x, z):
    th = theta_deg(x, z)
    if side == "outfield":
        return "stand_outfield_left" if th < 0 else "stand_outfield_right"
    if abs(th) >= BACKSTOP_DEG:
        return "stand_backstop"
    return "stand_first" if th > 0 else "stand_third"


def retrofit_foul_lines(base):
    """焼き済みの OBJ（<base>.obj）に 2c だけを当てる。元の外部モデルが手元に無い球場用。
    書き出し直さず、動かす頂点の `v` 行だけを書き換える（甲子園は再取り込みすると無関係な差分が出る＝#1869 と同じ）。
    動かす頂点がほかの部位の面と共有されていたら、巻き込まないよう止める。"""
    path = base + ".obj"
    V, groups, _ = parse_obj(path)
    old = groups["field_lines"]
    new, moved = move_foul_line_starts([(m, tuple(V[i] for i in f)) for m, f in old])
    if not moved:
        print(f"{base}: 動かす帯なし（変更なし）")
        return
    edit = {}
    for (_, f), (_, tri) in zip(old, new):
        for i, p in zip(f, tri):
            if p != V[i]:
                edit[i] = p
    others = {i for g, fs in groups.items() if g != "field_lines" for _, f in fs for i in f}
    if edit.keys() & others:
        sys.exit("動かす頂点がほかの部位と共有されている")
    with open(path) as fh:
        lines = fh.read().split("\n")
    k = -1
    for n, line in enumerate(lines):
        if line.startswith("v "):
            k += 1
            if k in edit:
                lines[n] = "v %g %g %g" % edit[k]
    with open(path, "w") as fh:
        fh.write("\n".join(lines))
    print(f"{base}: ファウルラインの始点を移した {moved} 本（頂点 {len(edit)}）")


COACH_BOX_MARGIN = 0.5   # コの字の枠のまわりに取る余裕[m]（外部モデルの枠は数cmずれて重なっている）


def coach_box_ranges(coach_tris):
    """コーチスボックス（standard のコの字）の三角形から、側ごとの枠の範囲を出す。
    座標は塁線に沿う長さ a と、ファウル側への距離 o（tools/stadium-gen.py の at(a, o) の逆）。
    戻り値は {sx: (amin, amax, omin, omax)}（sx=+1 一塁側・-1 三塁側）。"""
    q2 = math.sqrt(2.0)
    out = {}
    for tri in coach_tris:
        for x, _, z in tri:
            sx = 1 if x > 0 else -1
            a, o = (sx * x + z) / q2, (sx * x - z) / q2
            r = out.get(sx)
            out[sx] = (a, a, o, o) if r is None else (min(r[0], a), max(r[1], a), min(r[2], o), max(r[3], o))
    return out


def inside_coach_box(tri, ranges):
    """三角形の頂点がすべて、どちらかの側のコーチスボックスの枠（余裕込み）に入っているか。"""
    q2 = math.sqrt(2.0)
    for sx, (a0, a1, o0, o1) in ranges.items():
        m = COACH_BOX_MARGIN
        if all(sx * x > 0 and a0 - m <= (sx * x + z) / q2 <= a1 + m and o0 - m <= (sx * x - z) / q2 <= o1 + m
               for x, _, z in tri):
            return True
    return False


def drop_model_coach_boxes(faces, coach_tris):
    """field_lines の三角形 [(mat, tri)] から、コーチスボックスの枠に収まるもの（外部モデルの四角い枠）を抜く。
    戻り値は (残した三角形, 抜いた数)。ファウルラインなど枠をはみ出す帯は残る。"""
    ranges = coach_box_ranges(coach_tris)
    kept = [(m, t) for m, t in faces if not inside_coach_box(t, ranges)]
    return kept, len(faces) - len(kept)


def retrofit_coach_boxes(base):
    """焼き済みの OBJ（<base>.obj）に 3b だけを当てる（元の外部モデルが手元に無い球場用・retrofit_foul_lines と同じ）。
    field_lines の `f` 行のうち、コーチスボックスの枠に収まるものを消す。頂点は残す（使われない頂点は焼くときに無視される）。"""
    path = base + ".obj"
    V, groups, _ = parse_obj(path)
    ranges = coach_box_ranges([tuple(V[i] for i in f) for _, f in groups.get("coach_boxes", [])])
    if not ranges:
        sys.exit("coach_boxes が無い")
    with open(path) as fh:
        lines = fh.read().split("\n")
    grp, nv, keep, gone = None, 0, [], 0
    for line in lines:
        t = line.split()
        if t and t[0] == "v":
            nv += 1
        elif t and t[0] == "o":
            grp = line.split(None, 1)[1].strip()
        elif t and t[0] == "f" and grp == "field_lines":
            idx = [int(s.split("/")[0]) for s in t[1:]]
            tri = tuple(V[i - 1 if i > 0 else nv + i] for i in idx)
            if inside_coach_box(tri, ranges):
                gone += 1
                continue
        keep.append(line)
    if not gone:
        print(f"{base}: 抜く枠なし（変更なし）")
        return
    with open(path, "w") as fh:
        fh.write("\n".join(keep))
    print(f"{base}: 外部モデルのコーチスボックスの白線を抜いた（面 {gone}）")


def main():
    if len(sys.argv) == 3 and sys.argv[1] == "--retrofit-foul-lines":
        retrofit_foul_lines(sys.argv[2])
        return
    if len(sys.argv) == 3 and sys.argv[1] == "--retrofit-coach-boxes":
        retrofit_coach_boxes(sys.argv[2])
        return
    ap = argparse.ArgumentParser()
    ap.add_argument("src")
    ap.add_argument("out")
    ap.add_argument("--wing", type=float, help="判定の両翼[m]（左右同じ。data/stadiums.yaml と同じ）")
    ap.add_argument("--left", type=float, help="判定の左翼[m]（--right と組。-X 側）")
    ap.add_argument("--right", type=float, help="判定の右翼[m]（--left と組。+X 側＝一塁側）")
    ap.add_argument("--center", type=float, required=True, help="判定の中堅[m]")
    ap.add_argument("--mtl-color", choices=("linear", "srgb"), default="linear",
                    help="元の MTL の Kd の色空間。three.js の OBJExporter の既定は linear（sRGB に直して書く）。srgb はそのまま写す")
    ap.add_argument("--std", default=os.path.join(os.path.dirname(__file__), "..", "data", "stadiums", "standard"))
    a = ap.parse_args()
    if a.wing is not None:
        if a.left is not None or a.right is not None:
            ap.error("--wing と --left/--right は同時に使えない")
        a.left = a.right = a.wing
    elif a.left is None or a.right is None:
        ap.error("--wing か、--left と --right の両方が要る")

    V, groups, mtllib = parse_obj(a.src)
    mtl = parse_mtl(os.path.join(os.path.dirname(a.src), mtllib) if mtllib else os.path.splitext(a.src)[0] + ".mtl")

    nomat = {g: n for g, n in faces_without_material(groups).items() if g not in REPLACE_DROP}
    if nomat:
        sys.exit("材質（usemtl）の無い面がある。OBJ の面の前に usemtl を書いてください: "
                 + "、".join(f"{g} {n}枚" for g, n in nomat.items()))

    # 1. 本塁を原点へ
    hp = {i for _, f in groups.get("home_plate", []) for i in f}
    if not hp:
        sys.exit("home_plate が無いので本塁の位置が分からない")
    hx = sum(V[i][0] for i in hp) / len(hp)
    hz = sum(V[i][2] for i in hp) / len(hp)
    V = [(x - hx, y, z - hz) for (x, y, z) in V]

    # 2. 地面の層を詰める（元の高さの順位で2mm刻み。ライン等の厚みは1/10に）
    levels = sorted({round(min(V[i][1] for i in f), 3)
                     for g in GROUND if g in groups for _, f in groups[g]})
    # 地面より下に敷いた層（芝の下まで一枚で続く場外の地面など）は詰めない。詰めると芝との差が2mmになり、
    # 遠くから見たとき重なって芝に土の色がまだらに出る（兵庫・2026-12-22）
    levels = [y for y in levels if y > BELOW_GROUND_M]
    rank = {y: k * GROUND_STEP for k, y in enumerate(levels)}
    ground_vs = {i for g in GROUND if g in groups for _, f in groups[g] for i in f}

    def squash(y):
        if round(y, 3) <= BELOW_GROUND_M:
            return y
        base = max(l for l in levels if l <= round(y, 3) + 1e-9) if levels else 0.0
        return rank.get(base, 0.0) + (y - base) * 0.1

    V = [(x, squash(y), z) if i in ground_vs else (x, y, z) for i, (x, y, z) in enumerate(V)]

    # 2b. フェンスの曲線を判定（engine の弧）に合わせる。外部モデルは両翼・中堅だけ合っていて
    #     間が丸く膨らんでいることがある（神宮は 22.5° で +2.2m）。絵と判定がずれると
    #     「フェンス手前に落ちたのに本塁打」が起きるので、フェンスから外を半径方向に寄せる
    V = split_long_fence_panels(V, groups)
    V, fence_fix = warp_fence_to_engine(V, groups, a.left, a.right, a.center)

    # 出力の部位: name -> list of (mat, (p0,p1,p2) 座標)
    out = collections.OrderedDict()
    used_mats = collections.OrderedDict()

    def emit(name, mat, tri):
        out.setdefault(name, []).append((mat, tri))
        used_mats[mat] = True

    dropped = []
    for g, faces in groups.items():
        if g in REPLACE_DROP:
            dropped.append(g)
            continue
        for m, f in faces:
            if mtl.get(m, {}).get("d", 1.0) < 1.0:
                if g not in dropped:
                    dropped.append(g)
                continue   # 4. 透過は捨てる
            tri = tuple(V[i] for i in f)
            side = stand_side(g)
            if side is not None:
                c = centroid(tri)
                name = stand_name(side, c[0], c[2])
            else:
                name = RENAME.get(g, g)
            if g == "outfield_fence_top_line":
                m = FENCE_TOP_PREFIX + m   # 上端のラインの印（RENAME でフェンスへまとめるので、ここで残さないと手がかりが消える。issue #2920）
            emit(name, m, tri)

    # 2c. ファウルラインの始点をボックスの前側の白線へ
    if "field_lines" in out:
        out["field_lines"], moved = move_foul_line_starts(out["field_lines"])
        if moved:
            print(f"ファウルラインの始点を移した: {moved} 本")

    # 3. standard の検証済み部品を差し込む（材質名は std_ を付けて衝突させない）
    sV, sgroups, smtllib = parse_obj(a.std + ".obj")
    smtl = parse_mtl(a.std + ".mtl")
    for g in REPLACE_TAKE:
        for m, f in sgroups.get(g, []):
            emit(g, "std_" + m, tuple(sV[i] for i in f))

    # 3b. 外部モデルが白線（field_lines）に描いている四角いコーチスボックスを抜く（standard のコの字と重なって四角に見える）
    if "field_lines" in out and "coach_boxes" in out:
        out["field_lines"], gone = drop_model_coach_boxes(out["field_lines"], [t for _, t in out["coach_boxes"]])
        if gone:
            print(f"外部モデルのコーチスボックスの白線を抜いた: 三角形 {gone}")

    # 7. 座席の列
    seat_rows = build_seat_rows(groups, V)

    # 8. 書き出し
    write_obj(a.out, out, a.left, a.right, a.center, fence_height(out))
    write_mtl(a.out, used_mats, mtl, smtl, a.mtl_color)
    write_seats(a.out, seat_rows)
    spec = importlib.util.spec_from_file_location(      # 斜面の芝生席の列（書き出した OBJ から作る）
        "stadium_lawn_seats", os.path.join(os.path.dirname(os.path.abspath(__file__)), "stadium-lawn-seats.py"))
    lawn = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(lawn)
    lawn.apply(a.out + ".obj")

    tris = sum(len(v) for v in out.values())
    print(f"部位 {len(out)} / 三角形 {tris} / 座席の列 {len(seat_rows)} / 捨てた部位 {dropped}")
    print(f"本塁の移動 ({-hx:.3f}, {-hz:.3f}) / 地面の層 {len(levels)} 段 / フェンス高 {fence_height(out):.3f} m")
    print("フェンスの寄せ（方位: 元→判定）: " + " ".join(f"{d:g}°:{m:.2f}→{e:.2f}" for d, m, e in fence_fix))


# ── ファウルラインの始点 ─────────────────────────────────────

def move_foul_line_starts(faces):
    """field_lines の三角形 [(mat, (p0,p1,p2))] のうち、塁線に沿う帯（本塁の近くから遠くへ伸びる平らな2枚）の
    本塁側の端の頂点を、帯の方向へずらして、端の中心を z=FOUL_LINE_START_Z に置く。
    帯の幅・向き・外野側の終点は変えない。厚みのある帯（神宮・側面を持つ＝平らでない）、始点が既に
    ボックスの前側より外にある帯、本塁の後ろ側の線は何もしない。戻り値は (新しい三角形, 動かした帯の数)。"""
    def dist(p):
        return math.hypot(p[0], p[2])

    strips = {1: [], -1: []}   # 帯（一塁側 +X・三塁側 -X）ごとの三角形の番号
    for k, (_, tri) in enumerate(faces):
        d = [dist(p) for p in tri]
        if min(d) >= FOUL_LINE_NEAR_M or max(d) <= FOUL_LINE_FAR_M:
            continue
        if len({round(p[1], 5) for p in tri}) != 1 or any(p[2] <= 0 for p in tri):
            continue   # 厚みのある帯・本塁の後ろ
        cx = sum(p[0] for p in tri)
        if cx != 0:
            strips[1 if cx > 0 else -1].append(k)

    shift = {}   # 頂点の座標（丸め） -> 新しい座標
    moved = 0
    for ks in strips.values():
        if not ks:
            continue
        pts = [p for k in ks for p in faces[k][1]]
        near = {tuple(round(c, 4) for c in p): p for p in pts if dist(p) < FOUL_LINE_NEAR_M}
        far = [p for p in pts if dist(p) >= FOUL_LINE_NEAR_M]
        if len(near) != 2 or not far:
            continue
        nv = list(near.values())
        cx, cz = (nv[0][0] + nv[1][0]) / 2, (nv[0][2] + nv[1][2]) / 2
        fx = sum(p[0] for p in far) / len(far)
        fz = sum(p[2] for p in far) / len(far)
        ln = math.hypot(fx - cx, fz - cz)
        ux, uz = (fx - cx) / ln, (fz - cz) / ln
        if uz <= 0 or cz >= FOUL_LINE_START_Z - 1e-6:
            continue
        s = (FOUL_LINE_START_Z - cz) / uz
        for key, p in near.items():
            shift[key] = (p[0] + ux * s, p[1], p[2] + uz * s)
        moved += 1

    if not moved:
        return faces, 0
    out = []
    for m, tri in faces:
        out.append((m, tuple(shift.get(tuple(round(c, 4) for c in p), p) for p in tri)))
    return out, moved


# ── フェンスの曲線合わせ ─────────────────────────────────────

WARP_INNER_M = 50.0          # ここより内（内野）は動かさない（Unity の DuelStageRig.WarpToField と同じ）
WARP_FULL_BEFORE_FENCE_M = 6.0
WARP_FOUL_FADE_DEG = 70.0


def engine_fence(th_deg, left, right, center):
    """engine の外野フェンス（FieldGeometry.FenceDistance / FieldDiagramGeometry.FenceRadius）。
    +X 側（θ≥0）は右翼、−X 側は左翼で cos(2θ) 補間。|θ|>45° はポールの値。"""
    t = max(-45.0, min(45.0, th_deg))
    wing = right if t >= 0 else left
    return wing + (center - wing) * math.cos(math.radians(2 * t))


def smoothstep(e0, e1, x):
    if e1 == e0:
        return 1.0 if x >= e1 else 0.0
    t = max(0.0, min(1.0, (x - e0) / (e1 - e0)))
    return t * t * (3 - 2 * t)


def split_long_fence_panels(V, groups):
    """フェンスの板が長いと、カーブを直線でつなぐぶん弧から内側へずれる（3.2m の板で約2cm。検証の許容は1cm）。
    水平に FENCE_PANEL_MAX_M より長い辺を真ん中で割ってから曲線に寄せる。割る点は辺ごとに共有する＝隙間は空かない。"""
    V, mid = list(V), {}

    def horiz(a, b):
        return math.hypot(V[a][0] - V[b][0], V[a][2] - V[b][2])

    def midpoint(a, b):
        key = (min(a, b), max(a, b))
        if key not in mid:
            V.append(tuple((V[a][k] + V[b][k]) / 2 for k in range(3)))
            mid[key] = len(V) - 1
        return mid[key]

    for g in ("outfield_fence", "outfield_fence_top_line"):
        todo, done = list(reversed(groups.get(g, []))), []
        while todo:
            m, f = todo.pop()
            k = max(range(3), key=lambda i: horiz(f[i], f[(i + 1) % 3]))
            a, b, c = f[k], f[(k + 1) % 3], f[(k + 2) % 3]
            if horiz(a, b) <= FENCE_PANEL_MAX_M:
                done.append((m, f))
                continue
            n = midpoint(a, b)
            todo += [(m, (n, b, c)), (m, (a, n, c))]
        if g in groups:
            groups[g] = done
    return V


def warp_fence_to_engine(V, groups, left, right, center):
    # モデルのフェンス内面＝地面の高さのフェンスの辺（両端が y≈0 の辺）を、本塁からの光線で測った最小距離。
    # 頂点の半径を方位で補間すると、フェンスの内面と外面（厚み約0.3m）の頂点が混ざって曲線がジグザグになる
    segs = []
    for _, f in groups.get("outfield_fence", []):
        for k in range(3):
            a, b = V[f[k]], V[f[(k + 1) % 3]]
            if a[1] <= 0.01 and b[1] <= 0.01:
                segs.append(((a[0], a[2]), (b[0], b[2])))
    if not segs:
        return V, []

    def model_fence(th):
        th = max(-45.0, min(45.0, th))
        dx, dz = math.sin(math.radians(th)), math.cos(math.radians(th))
        best = None
        for (ax, az), (bx, bz) in segs:
            ex, ez = bx - ax, bz - az
            den = dx * ez - dz * ex
            if abs(den) < 1e-12:
                continue
            t = (ax * ez - az * ex) / den
            u = (ax * dz - az * dx) / den
            if -1e-9 <= u <= 1 + 1e-9 and t > 0 and (best is None or t < best):
                best = t
        return best if best is not None else engine_fence(th, left, right, center)

    cache = {}

    def model_fence_cached(th):
        key = round(th, 4)
        if key not in cache:
            cache[key] = model_fence(th)
        return cache[key]

    out = []
    for (x, y, z) in V:
        r = math.hypot(x, z)
        if r < WARP_INNER_M:
            out.append((x, y, z))
            continue
        th = theta_deg(x, z)
        thc = max(-45.0, min(45.0, th))
        rm = model_fence_cached(thc)
        delta = engine_fence(thc, left, right, center) - rm
        wa = 1 - smoothstep(45.0, WARP_FOUL_FADE_DEG, abs(th))
        wr = smoothstep(WARP_INNER_M, rm - WARP_FULL_BEFORE_FENCE_M, r)
        k = (r + delta * wa * wr) / r
        out.append((x * k, y, z * k))
    report = [(d, model_fence(d), engine_fence(d, left, right, center)) for d in (-45, -33.75, -22.5, -11.25, 0, 11.25, 22.5, 33.75, 45)]
    return out, report


# フェンス上端のライン（判定の高さに含めない）の材質名に含まれる語（小文字で比較）
FENCE_TOP_MATERIAL_KEYS = ("yellow", "fencetop", "fence_top", "topline", "top_line")
# 元の部位名が outfield_fence_top_line の面の材質に付ける接頭辞（issue #2920）。OBJ・MTL に残り、
# DuelStadiumBaker の検証（フェンス高）が同じ印で上端ラインを除く＝両者の定義はこの印で一致する。
# 値は DuelStadiumBaker.FenceTopMaterialPrefix と揃える
FENCE_TOP_PREFIX = "fencetop__"


def fence_height(out):
    """判定に効くフェンス本体（上端のラインを除く）の高さ。fence_outfield の面のうち、材質名が
    FENCE_TOP_PREFIX で始まる（元の部位名 outfield_fence_top_line）か、名前に FENCE_TOP_MATERIAL_KEYS を含むものを除いた最大高。
    上段の金網・支柱など地面に届かない本体は数える（判定の高さは京都4.4m・福岡5.2mのように上段まで含む）。
    issue #1255: 以前は材質名に "Yellow" を含むか（大文字小文字区別）だけで、材質の無い面で落ち、
    "yellow"・"FenceTop" 等の名前では上端ラインまで本体に数えて高さが盛られていた。"""
    def is_top_line(m):
        n = (m or "").lower()
        return any(k in n for k in FENCE_TOP_MATERIAL_KEYS)
    ys = [p[1] for m, tri in out.get("fence_outfield", []) if not is_top_line(m) for p in tri]
    return max(ys) if ys else 0.0


# ── 座席 ─────────────────────────────────────────────────

def build_seat_rows(groups, V):
    """座面（上向きの面）を高さで段に分け、本塁からの光線で各方位の前縁・後縁を測る。"""
    levels = collections.defaultdict(list)   # (base, y) -> 2D 三角形
    for g in SEAT_GROUPS:
        for _, f in groups.get(g, []):
            p = [V[i] for i in f]
            ux, uy, uz = (p[1][k] - p[0][k] for k in range(3))
            vx, vy, vz = (p[2][k] - p[0][k] for k in range(3))
            nx, ny, nz = uy * vz - uz * vy, uz * vx - ux * vz, ux * vy - uy * vx
            ln = math.sqrt(nx * nx + ny * ny + nz * nz) or 1.0
            if ny / ln < 0.99:
                continue
            levels[(g, round(p[0][1], 2))].append([(q[0], q[2]) for q in p])

    rows = []
    for g in sorted(SEAT_GROUPS):
        ys = sorted(y for (gg, y) in levels if gg == g)
        for k, y in enumerate(ys):
            tris = levels[(g, y)]
            buckets = collections.defaultdict(list)
            for t in tris:
                ths = [theta_deg(x, z) for x, z in t]
                lo, hi = min(ths), max(ths)
                if hi - lo > 180:   # ±180° をまたぐ
                    ths = [a + 360 if a < 0 else a for a in ths]
                    lo, hi = min(ths), max(ths)
                for d in range(int(math.floor(lo)) - 1, int(math.ceil(hi)) + 2):
                    buckets[((d + 180) % 360) - 180].append(t)
            samples = []
            n = int(round(360 / SEAT_SAMPLE_DEG))
            for s in range(n):
                th = -180 + (s + 0.5) * SEAT_SAMPLE_DEG
                hit = ray_span(th, buckets.get(int(math.floor(th)), []))
                samples.append((th, hit))
            rows += runs_to_rows(g, k, y, samples)
    return rows


def ray_span(th_deg, tris):
    """方位 th の光線が三角形の和集合に入る最小距離と出る最大距離。当たらなければ None。"""
    dx, dz = math.sin(math.radians(th_deg)), math.cos(math.radians(th_deg))
    ts = []
    for t in tris:
        for i in range(3):
            (ax, az), (bx, bz) = t[i], t[(i + 1) % 3]
            ex, ez = bx - ax, bz - az
            den = dx * ez - dz * ex
            if abs(den) < 1e-12:
                continue
            tt = (ax * ez - az * ex) / den
            ss = (ax * dz - az * dx) / den
            if 0.0 <= ss <= 1.0 and tt > 0:
                ts.append(tt)
    if len(ts) < 2:
        return None
    return min(ts), max(ts)


def runs_to_rows(g, k, y, samples):
    """当たった光線の連続を、SEAT_SEGMENT_SAMPLES ごとの行にする（通路の切れ目で必ず切る）。"""
    rows, run = [], []

    def flush():
        if not run:
            return
        th0, (a0, b0) = run[0]
        th1, (a1, b1) = run[-1]
        half = SEAT_SAMPLE_DEG / 2
        depth = sum(b - a for _, (a, b) in run) / len(run)
        name = stand_name("outfield" if g == "outfield_seats" else "infield",
                          math.sin(math.radians((th0 + th1) / 2)), math.cos(math.radians((th0 + th1) / 2)))
        rows.append((name, math.radians(th0 - half), math.radians(th1 + half), a0, a1,
                     y - SEAT_ABOVE_TREAD, depth + SEAT_BACK_IN, k))
        run.clear()

    for th, hit in samples:
        if hit is None:
            flush()
            continue
        run.append((th, hit))
        if len(run) >= SEAT_SEGMENT_SAMPLES:
            flush()
    flush()
    return rows


# ── 書き出し ───────────────────────────────────────────────

def write_obj(base, out, left, right, center, fence_h):
    vidx, nidx = {}, {}
    V, N = [], []
    body = []

    def vi(p):
        key = (round(p[0], 4), round(p[1], 4), round(p[2], 4))
        if key not in vidx:
            vidx[key] = len(V) + 1
            V.append(key)
        return vidx[key]

    def ni(n):
        key = (round(n[0], 4), round(n[1], 4), round(n[2], 4))
        if key not in nidx:
            nidx[key] = len(N) + 1
            N.append(key)
        return nidx[key]

    for g, faces in out.items():
        body.append("o " + g)
        bymat = collections.OrderedDict()
        for m, tri in faces:
            bymat.setdefault(m, []).append(tri)
        for m, tris in bymat.items():
            body.append("usemtl " + m)
            for p in tris:
                ux, uy, uz = (p[1][k] - p[0][k] for k in range(3))
                vx, vy, vz = (p[2][k] - p[0][k] for k in range(3))
                nx, ny, nz = uy * vz - uz * vy, uz * vx - ux * vz, ux * vy - uy * vx
                ln = math.sqrt(nx * nx + ny * ny + nz * nz)
                if ln < 1e-12:
                    continue   # 潰れた三角形
                n = ni((nx / ln, ny / ln, nz / ln))
                a, b, c = vi(p[0]), vi(p[1]), vi(p[2])
                if a == b or b == c or a == c:
                    continue
                body.append("f %d//%d %d//%d %d//%d" % (a, n, b, n, c, n))

    head = ["# generated by tools/stadium-import.py (issue #904)",
            ("# kokosim: wing=%g center=%g fence_h=%g" % (left, center, fence_h)) if left == right
            else ("# kokosim: left=%g right=%g center=%g fence_h=%g" % (left, right, center, fence_h)),
            "mtllib %s.mtl" % os.path.basename(base)]
    with open(base + ".obj", "w") as fh:
        fh.write("\n".join(head) + "\n")
        fh.write("\n".join("v %g %g %g" % v for v in V) + "\n")
        fh.write("\n".join("vn %g %g %g" % n for n in N) + "\n")
        fh.write("\n".join(body) + "\n")


def write_mtl(base, used, mtl, smtl, mtl_color="linear"):
    out = ["# stadium materials (Kd only, sRGB)"]
    for m in used:
        if m.startswith("std_"):
            kd = smtl.get(m[4:], {}).get("Kd", (1, 0, 1))            # standard は sRGB のまま
        else:
            src = m[len(FENCE_TOP_PREFIX):] if m.startswith(FENCE_TOP_PREFIX) else m
            kd = mtl.get(src, {}).get("Kd", (1, 0, 1))
            if mtl_color == "linear":
                kd = tuple(srgb(c) for c in kd)
        out.append("newmtl %s\nKd %.4f %.4f %.4f" % (m, kd[0], kd[1], kd[2]))
    with open(base + ".mtl", "w") as fh:
        fh.write("\n".join(out) + "\n")


def write_seats(base, rows):
    out = ["# group\tt0_rad\tt1_rad\tr0_front_m\tr1_front_m\ty_tread_m\ttread_m\trow\tback_in_m"]
    for g, t0, t1, a0, a1, y, tr, k in rows:
        out.append("%s\t%.6f\t%.6f\t%.4f\t%.4f\t%.4f\t%.4f\t%d\t%.4f" % (g, t0, t1, a0, a1, y, tr, k, SEAT_BACK_IN))
    with open(base + ".seats.tsv", "w") as fh:
        fh.write("\n".join(out) + "\n")


if __name__ == "__main__":
    main()
