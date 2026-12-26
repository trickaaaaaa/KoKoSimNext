#!/usr/bin/env python3
"""複数の県の球場を続けて作る。

    python3 tools/stadium-auto/batch.py --jobs 3 iwate aomori ...

登録済み（data/stadiums.yaml の <県>_final に model: がある）か、取り込み済みで確認用の絵（sheet.png）もある県は飛ばす。
取り込み済みで絵だけ無い県（Blender・Pillow が無くて絵で失敗した後など）は、絵だけを描き直す。続けて3つ失敗したら新しく始めない（利用枠切れ・画面の変更の疑い）。
記録は out/stadium/auto/<県>/run.log、まとめは標準出力。途中で止めても、もう一度同じ引数で回せば続きから進む。
"""
import argparse
import concurrent.futures as cf
import json
import os
import re
import subprocess
import sys
import threading
import time

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
lock = threading.Lock()
streak = 0


def registered(pref):
    """wire.py で登録済みか（yaml の <県>_final に model: がある）。"""
    try:
        text = open(os.path.join(ROOT, "data", "stadiums.yaml"), encoding="utf-8").read()
    except OSError:
        return False
    m = re.search(r"^  - id: %s_final\n((?:    .*\n)+)" % re.escape(pref), text, re.M)
    return bool(m) and re.search(r"^    model:", m.group(1), re.M) is not None


def imported(pref):
    """取り込みが最後まで済んだか（.obj だけ残った途中の失敗を済みとみなさない）。"""
    return all(os.path.exists(os.path.join(ROOT, "data", "stadiums", pref + ext)) for ext in (".obj", ".mtl", ".seats.tsv"))


def one(pref):
    global streak
    if registered(pref):
        return pref, "済み", 0
    sheet_only = False
    if imported(pref):
        if os.path.exists(os.path.join(ROOT, "out", "stadium", "auto", pref, "sheet.png")):
            return pref, "済み", 0
        sheet_only = True   # 取り込みまで済んでいて絵だけ無い＝絵だけ描き直す
    if streak >= 3:
        return pref, "始めず（続けて失敗したため）", 0
    out = os.path.join(ROOT, "out", "stadium", "auto", pref)
    os.makedirs(out, exist_ok=True)
    state = os.path.join(out, "state.json")
    cmd = [sys.executable, "-u", os.path.join(HERE, "run.py"), pref]
    if sheet_only:
        cmd.append("--sheet-only")
    if os.path.exists(state) and not sheet_only:   # 途中まで進んだチャットがあれば、作り直さずに続ける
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
