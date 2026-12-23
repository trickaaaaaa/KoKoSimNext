#!/usr/bin/env python3
"""対決ビューの一枚絵の背景を、専用モデルを持つ球場ぶんまとめて描いて置く。

  python3 tools/duel-backdrop-all.py [球場モデル名...] [--jobs 3] [--redo]

名前を省くと data/stadiums/*.obj の全部（standard を除く。標準球場は tools/duel-backdrop-render.py）。
球場の形・色・座席の列を作り直したら、その球場だけ描き直すこと（絵は球場モデルから起こした写し）。
出力: Assets/KokoSim/Resources/DuelBackdrop_<名前>_<sparse|half|full>.png（1536×640）と .meta。途中の絵は out/duel-backdrop/。
"""
import argparse
import concurrent.futures as cf
import glob
import os
import re
import subprocess
import sys
import uuid

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DEST = os.path.join(ROOT, "Assets/KokoSim/Resources")
WORK = os.path.join(ROOT, "out/duel-backdrop")
TURNOUTS = ("sparse", "half", "full")
BLUR = "2.25"      # 標準球場の絵（2048幅で3px）と同じ割合


def write_meta(png):
    """取り込み設定。標準球場の絵の .meta を写し、圧縮（高品質）・2のべき乗に丸めない、だけ変える。既にあれば触らない。"""
    if os.path.exists(png + ".meta"):
        return
    s = open(os.path.join(DEST, "DuelBackdrop_standard_full.png.meta")).read()
    s = re.sub(r"^guid: \w+", "guid: " + uuid.uuid5(uuid.NAMESPACE_URL, "kokosim/" + os.path.basename(png)).hex, s, flags=re.M)
    s = re.sub(r"nPOTScale: \d", "nPOTScale: 0", s)
    s = re.sub(r"textureCompression: \d", "textureCompression: 2", s)
    open(png + ".meta", "w").write(s)


def one(name, redo):
    outs = {t: os.path.join(DEST, f"DuelBackdrop_{name}_{t}.png") for t in TURNOUTS}
    if not redo and all(os.path.exists(p) for p in outs.values()):
        return f"{name}: 済み"
    log = os.path.join(WORK, name + ".log")
    with open(log, "w") as fh:
        subprocess.run(["blender", "--background", "--python", os.path.join(ROOT, "tools/duel-backdrop-stadium.py"),
                        "--", name, WORK], stdout=fh, stderr=subprocess.STDOUT)
    for t, p in outs.items():
        src = os.path.join(WORK, f"{name}_{t}.png")
        if f"] {t} 客" not in open(log).read():
            return f"{name}: 失敗（{log}）"
        r = subprocess.run([sys.executable, os.path.join(ROOT, "tools/duel-backdrop-compose.py"), src,
                            os.path.join(WORK, name + "_wall.png"), p, BLUR, "--band=640"], capture_output=True, text=True)
        if r.returncode:
            return f"{name}: 仕上げで失敗 {r.stderr.strip()[-200:]}"
        write_meta(p)
    return f"{name}: できた"


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("names", nargs="*")
    ap.add_argument("--jobs", type=int, default=3)
    ap.add_argument("--redo", action="store_true")
    a = ap.parse_args()
    os.makedirs(WORK, exist_ok=True)
    names = a.names or sorted(os.path.basename(f)[:-4] for f in glob.glob(os.path.join(ROOT, "data/stadiums/*.obj")))
    names = [n for n in names if n != "standard"]
    bad = 0
    with cf.ThreadPoolExecutor(a.jobs) as ex:
        for i, r in enumerate(ex.map(lambda n: one(n, a.redo), names), 1):
            bad += "失敗" in r
            print(f"{i}/{len(names)} {r}", flush=True)
    sys.exit(1 if bad else 0)


if __name__ == "__main__":
    main()
