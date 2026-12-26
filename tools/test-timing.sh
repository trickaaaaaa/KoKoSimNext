#!/usr/bin/env bash
# テストの所要時間をクラス別に集計する（日常ループが遅くなったときの犯人探し）。
#
# xUnit は同じクラスのテスト（Theory の各ケースも）を直列に回す＝「クラスの合計」が
# そのまま壁時間の下限になる。上位のクラスが壁時間を決めていないかを見る（issue #639）。
#
# 使い方:
#   bash tools/test-timing.sh                          # 日常ループ（Category!=Heavy&Category!=Perf）を回して集計
#   bash tools/test-timing.sh "Category=Heavy"         # Heavy を回して集計
#   TRX=path/to/x.trx bash tools/test-timing.sh        # 既存の trx を集計だけする
set -euo pipefail
REPO="$(cd "$(dirname "$0")/.." && pwd)"
FILTER="${1:-Category!=Heavy&Category!=Perf}"
DOTNET="${DOTNET:-$(command -v dotnet || echo /usr/local/share/dotnet/dotnet)}"

if [ -z "${TRX:-}" ]; then
  # ほかの worktree のテストと CPU を取り合うと所要時間が大きく出る＝順番待ちのロックを通す（#2383・#2712）
  ROOT="$REPO"
  TEST_LOCK_WAIT="${TEST_LOCK_WAIT:-240}"
  . "$REPO/tools/test-lock.sh"
  OUT="$(mktemp -d)"
  LOG="$OUT/dotnet-test.log"
  # run_tests_alone は exit で終わるのでサブシェルで回す。出力はファイルへ（trx ができなかったときだけ末尾を見せる）
  rc=0
  (run_tests_alone "$FILTER" --logger "trx;LogFileName=timing.trx" --results-directory "$OUT") >"$LOG" 2>&1 || rc=$?
  TRX="$OUT/timing.trx"
  if [ "$rc" = 75 ]; then
    cat "$LOG" >&2
    exit 75
  fi
  if [ ! -f "$TRX" ]; then
    echo "[test-timing] テストの結果（trx）ができなかった（dotnet test の終了コード ${rc}）。ビルドの失敗かもしれない。出力の末尾:" >&2
    tail -n 40 "$LOG" >&2
    exit "$(( rc == 0 ? 1 : rc ))"
  fi
fi

python3 -I - "$TRX" <<'EOF'
import sys, collections, xml.etree.ElementTree as ET
ns = {'t': 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'}
root = ET.parse(sys.argv[1]).getroot()
cls_of = {u.get('id'): u.find('t:TestMethod', ns).get('className') for u in root.iterfind('.//t:UnitTest', ns)}
def sec(d):
    h, m, s = d.split(':'); return int(h) * 3600 + int(m) * 60 + float(s)
total = collections.Counter(); count = collections.Counter(); single = []
for r in root.iterfind('.//t:UnitTestResult', ns):
    c = cls_of[r.get('testId')]; d = sec(r.get('duration', '0:0:0'))
    total[c] += d; count[c] += 1; single.append((d, r.get('testName')))
print(f"テスト時間の合計 {sum(total.values()):.0f}s（クラスは直列＝上位クラスの合計が壁時間の下限）")
print("--- クラス別（合計の大きい順）")
for c, d in total.most_common(15):
    print(f"{d:7.1f}s {count[c]:4d}件  {c.split('.')[-1]}")
print("--- 1本あたり（遅い順）")
for d, n in sorted(single, reverse=True)[:10]:
    print(f"{d:7.1f}s {n[:120]}")
EOF
