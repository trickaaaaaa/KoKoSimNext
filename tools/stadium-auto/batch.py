#!/usr/bin/env python3
"""複数の県の球場を続けて作る。

    python3 tools/stadium-auto/batch.py --jobs 3 iwate aomori ...

取り込み済み（data/stadiums/<県>.obj がある）の県は飛ばす。続けて3つ失敗したら新しく始めない（利用枠切れ・画面の変更の疑い）。
記録は out/stadium/auto/<県>/run.log、まとめは標準出力。途中で止めても、もう一度同じ引数で回せば続きから進む。
"""
import argparse
import concurrent.futures as cf
import json
import os
import subprocess
import sys
import threading
import time

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
lock = threading.Lock()
streak = 0


def one(pref):
    global streak
    if os.path.exists(os.path.join(ROOT, "data", "stadiums", pref + ".obj")):
        return pref, "済み", 0
    if streak >= 3:
        return pref, "始めず（続けて失敗したため）", 0
    out = os.path.join(ROOT, "out", "stadium", "auto", pref)
    os.makedirs(out, exist_ok=True)
    state = os.path.join(out, "state.json")
    cmd = [sys.executable, "-u", os.path.join(HERE, "run.py"), pref]
    if os.path.exists(state):   # 途中まで進んだチャットがあれば、作り直さずに続ける
        cmd += ["--chat", json.load(open(state))["chat"]]
    t = time.time()
    with open(os.path.join(out, "run.log"), "a") as fh:
        rc = subprocess.run(cmd, stdout=fh, stderr=subprocess.STDOUT).returncode
    with lock:
        streak = 0 if rc == 0 else streak + 1
    return pref, "完成" if rc == 0 else f"失敗({rc})", time.time() - t


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--jobs", type=int, default=3)
    ap.add_argument("prefs", nargs="+")
    a = ap.parse_args()
    bad = 0
    with cf.ThreadPoolExecutor(a.jobs) as ex:
        for f in cf.as_completed([ex.submit(one, p) for p in a.prefs]):
            pref, result, sec = f.result()
            bad += result not in ("完成", "済み")
            print(f"{time.strftime('%H:%M')} {pref}: {result}（{sec / 60:.0f}分）", flush=True)
    sys.exit(bad > 0)


if __name__ == "__main__":
    main()
