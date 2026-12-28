#!/usr/bin/env python3
"""検証用 Editor（KoKoSimNext-verify）で Unity の EditMode テストを回し、結果を1つにまとめる（issue #2709）。

CI には Unity のライセンスが無く、画面側のテスト（Assets/Editor/Tests）はどこでも回っていなかった。
手元では関係するクラスだけ、夜間エージェントは最後に main の全部を1回回す（tools/overnight-agent.sh）。

使い方:
  python3 tools/run-editmode-tests.py SenbatsuOpeningTests LoadFailureTests   # クラスを選んで回す（重いテストも含めて全部走る）
  python3 tools/run-editmode-tests.py --light                                 # 重い組（[Category("Heavy")]）を外した全部（日常）
  python3 tools/run-editmode-tests.py --heavy                                 # 重い組だけ
  python3 tools/run-editmode-tests.py --light WebDemoBuildTests               # 選んだクラスのうち、重いテストを外す（--heavy なら重いものだけ）
  python3 tools/run-editmode-tests.py --all                                   # Heavy も含む全部（所要は --out の結果に出る）
  python3 tools/run-editmode-tests.py --all --timeout 7200 --out out/editmode

回すのは verify に今チェックアウトされているコード。先に `bash tools/verify-checkout.sh <ブランチ>` →
`python3 tools/verify-editor.py refresh` で切り替えておくこと。

終了コード: 0＝全部合格／1＝失敗がある／2＝回せなかった（つながらない・Play 中・時間切れ・引数の誤り）。
結果: <out>/result.json（合計・失敗・時間のかかったクラス）と <out>/result.md（人が読む形）。
"""
import argparse
import importlib.util
import json
import os
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
_spec = importlib.util.spec_from_file_location("verify_editor", os.path.join(HERE, "verify-editor.py"))
verify = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(verify)

PREFIX = "KokoSim.EditorTests."
POLL_SECONDS = 15
DONE = ("succeeded", "failed", "cancelled")


class JobLost(Exception):
    """Unity が再起動して、テストの記録（job_id）が消えた。"""


def unwrap(r):
    """道具の返事は {"result": {...}} で包まれていることがある。"""
    return r.get("result") if isinstance(r, dict) and isinstance(r.get("result"), dict) and "success" in r["result"] else r


def start(m, iid, classes, category=None):
    args = {"mode": "EditMode", "unity_instance": iid}
    if category:
        args["category_names"] = [category]
    if classes:
        args["group_names"] = [c if "." in c else PREFIX + c for c in classes]
    r = unwrap(m.tool("run_tests", args, timeout=120))
    job = (r.get("data") or {}).get("job_id")
    if not job:
        raise RuntimeError("テストを始められない: %s" % str(r.get("error") or r.get("message") or r)[:300])
    return job


def poll(m, iid, job, deadline, log=lambda s: print(s, flush=True), sleep=time.sleep, now=time.time):
    """終わるまで待って結果を返す。重いテストの間は Editor が答えないので、つながらない回は次を待つ。時間切れは None。"""
    last = None
    while now() < deadline:
        try:
            r = unwrap(m.tool("get_test_job", {"job_id": job, "include_details": True, "include_failed_tests": True,
                                               "unity_instance": iid}, timeout=60))
            data = r.get("data") or {}
            err = str(r.get("error") or r.get("message") or "") if isinstance(r, dict) and r.get("success") is False else ""
            if "unknown job_id" in err.lower():
                raise JobLost(err)
            if data.get("status") in DONE:
                return data
            p = data.get("progress") or {}
            note = "%s/%s %s" % (p.get("completed", "?"), p.get("total", "?"), p.get("current_test_full_name") or "")
        except JobLost:
            raise
        except Exception as e:  # noqa: BLE001 — 応答待ちの間の失敗は種類を問わず次の回へ
            note = "応答待ち（%s）" % str(e)[:80]
            try:
                m.init()
            except Exception:  # noqa: BLE001
                pass
        if note != last:
            log("…" + note)
            last = note
        sleep(POLL_SECONDS)
    return None


def hide_home(text):
    """結果は公開の issue にも載るので、手元のフォルダの名前を出さない。文を切り詰める前に掛ける。"""
    return text.replace(os.path.expanduser("~"), "~")


def summarize(data):
    """道具の返事を、合計・失敗・時間のかかったクラスにまとめる。"""
    res = data.get("result") or {}
    s = res.get("summary") or {}
    rows = res.get("results") or []
    by_class = {}
    for t in rows:
        cls = (t.get("fullName") or "").split("(")[0].rsplit(".", 1)[0].replace(PREFIX, "")
        by_class[cls] = by_class.get(cls, 0.0) + float(t.get("durationSeconds") or 0)
    failed = [{"name": (t.get("fullName") or "").replace(PREFIX, ""), "message": hide_home((t.get("message") or "").strip())[:600]}
              for t in rows if (t.get("state") or "").startswith("Failed")]
    return {
        "total": s.get("total", 0), "passed": s.get("passed", 0), "failed": s.get("failed", 0),
        "skipped": s.get("skipped", 0), "seconds": round(float(s.get("durationSeconds") or 0), 1),
        "failures": failed,
        "slow_classes": [{"class": c, "seconds": round(v, 1)}
                         for c, v in sorted(by_class.items(), key=lambda x: -x[1])[:15] if v >= 1.0],
    }


def markdown(r, commit):
    out = ["# EditMode テストの結果", "",
           "コミット %s・%d 本中 失敗 %d 本・%d分%02d秒" % (commit or "不明", r["total"], r["failed"], r["seconds"] // 60, r["seconds"] % 60)]
    if r["failures"]:
        out += ["", "## 失敗", ""]
        for f in r["failures"]:
            out += ["### " + f["name"], "", "```", f["message"], "```", ""]
    if r["slow_classes"]:
        out += ["", "## 時間のかかったクラス", "", "| クラス | 秒 |", "|---|---:|"]
        out += ["| %s | %.1f |" % (c["class"], c["seconds"]) for c in r["slow_classes"]]
    return "\n".join(out) + "\n"


def commit_of_verify():
    import subprocess
    r = subprocess.run(["git", "-C", os.path.dirname(verify.VERIFY_PATH), "rev-parse", "--short", "HEAD"],
                       capture_output=True, text=True)
    return r.stdout.strip()


def main(argv=None, mcp=None):
    ap = argparse.ArgumentParser()
    ap.add_argument("classes", nargs="*", help="テストのクラス名（KokoSim.EditorTests. は省ける）")
    ap.add_argument("--all", action="store_true")
    ap.add_argument("--light", action="store_true", help="[Category(\"Heavy\")] の重いテストを外す（クラス名と一緒に渡せる）")
    ap.add_argument("--heavy", action="store_true",
                    help="[Category(\"Heavy\")] の重いテストだけ回す（クラス名と一緒に渡せる。大会を最後まで解く・アセットの取り込み直し。数分かかる）")
    ap.add_argument("--timeout", type=int, default=3600)
    ap.add_argument("--out", default="out/editmode")
    a = ap.parse_args(argv)
    if a.all + a.heavy + a.light > 1 or (a.all and a.classes) or not (a.classes or a.all or a.heavy or a.light):
        print("クラス名か、--all・--light・--heavy のどれか1つを渡す（--light と --heavy はクラス名と一緒に渡せる）", file=sys.stderr)
        return 2

    m = mcp or verify.Mcp()
    try:
        m.init()
        state, iid = verify.probe(m)
        if not iid or state != "待機中":
            print("検証用 Editor を使えない: %s" % state, file=sys.stderr)
            return 2
        # クラス名だけのときは Heavy を外さない。黙って外すと、重いテストの失敗を名前で確かめ直したときに、
        # 1本も走らせずに「失敗0」と見える（夜間が立てる失敗の issue は、クラス名で回すことを完了条件にしている）
        job = start(m, iid, a.classes, "Heavy" if a.heavy else "!Heavy" if a.light else None)
    except Exception as e:  # noqa: BLE001
        print("検証用 Editor を使えない: %s" % str(e)[:300], file=sys.stderr)
        return 2
    try:
        data = poll(m, iid, job, time.time() + a.timeout)
    except JobLost as e:
        print("検証用 Unity が再起動して、テストの記録が消えた（%s）。もう一度回す" % str(e)[:100], file=sys.stderr)
        return 2
    if data is None:
        print("時間切れ（%d 秒）。テストは Editor の中で続いている（job %s）" % (a.timeout, job), file=sys.stderr)
        return 2
    if data.get("status") == "failed" and not (data.get("result") or {}).get("results"):
        print("テストが失敗で終わった（結果なし）: %s" % hide_home(str(data.get("error") or data.get("message") or "理由は返らなかった"))[:300],
              file=sys.stderr)
        return 2
    r = summarize(data)
    os.makedirs(a.out, exist_ok=True)
    with open(os.path.join(a.out, "result.json"), "w") as f:
        json.dump(r, f, ensure_ascii=False, indent=1)
    with open(os.path.join(a.out, "result.md"), "w") as f:
        f.write(markdown(r, commit_of_verify()))
    print("%d 本中 合格 %d・失敗 %d・スキップ %d（%.0f 秒）" % (r["total"], r["passed"], r["failed"], r["skipped"], r["seconds"]))
    for x in r["failures"]:
        print("  失敗 " + x["name"])
    if r["total"] == 0:
        print("1本も走っていない（クラス名を確かめる）", file=sys.stderr)
        return 2
    return 0 if r["failed"] == 0 and data.get("status") == "succeeded" else 1


if __name__ == "__main__":
    sys.exit(main())
