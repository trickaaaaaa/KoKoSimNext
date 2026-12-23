#!/bin/bash
# Play 中の通し確認（*FlowCheck・撮影レシピ等）の結果を Unity のログで待つ。止まったら待たずに失敗で抜ける。
#
#   bash tools/wait-unity-harness.sh [ログの選び方] <結果の行の正規表現> [上限秒=900] [無音の上限秒=0（無効）]
#   例: bash tools/wait-unity-harness.sh '\[DISTRICTFLOW\] \(PASS\|FAIL\)'
#       bash tools/wait-unity-harness.sh --verify '\[CAPTURE\] DONE'      # 検証用エディタ（KoKoSimNext-verify）を待つ
#
# ログの選び方（issue #2128。指定が無ければ従来どおり ~/Library/Logs/Unity/Editor.log）:
#   --log <パス>         そのファイルを読む（環境変数 UNITY_LOG でも同じ）
#   --project <パス>     そのプロジェクトを開いている Unity（-projectpath が一致・-batchMode の取り込み係は除く）が
#                        いま書いているログを lsof で探して読む（環境変数 UNITY_PROJECT でも同じ）
#   --verify             --project <検証用チェックアウト> の略（VERIFY_DIR。既定は本体のチェックアウト＋ -verify）
#   --which              選んだログのパスを出して終わる（待たない。どのログを見るかの確認用）
#   メインと verify の両方のエディタが動いていると、先に起動した方は Editor-prev.log に書いている
#   （後から起動した方が Editor.log を作り直すため）。verify を待つときは --verify を付けること。
#   --project/--verify のときは毎回 lsof で引き直し、ログの改名（Editor.log→Editor-prev.log）には
#   同じ行番号のまま付いていく。Unity が再起動して別のプロセスになったら、新しいログの頭から見る。
#
# 起動した時点のログ行から先だけを見る（前の回の PASS を拾わない）。
# 抜ける条件:
#   - 結果の行が出た → 0（その後の40行＝明細を表示）
#   - ドメインリロード（Play 中の再コンパイル）→ 2。コルーチンが死に、状態も巻き戻っている。
#     ただし Play に入るときのリロード（「Reloading assemblies for play mode.」と、その直後の
#     「Reloading assemblies after forced synchronous recompile.」）は正常なので止まりにしない（issue #2128）。
#     そのリロードが終わる（「Domain Reload Profiling:」が出る）までは無音の時計を止める（最長 RELOAD_GRACE 秒=300）
#   - Play が止まった → 3
#   - 例外が出た → 4（最初の例外を表示）
#   - 上限秒を過ぎた → 5
#   - ログが無音の上限秒だけ伸びない → 6（固まった疑い。確認が途中で何も出さない作りなら 0＝無効のまま）
#   - --project/--verify で対象の Unity が見つからない／ログを開いていない → 7（待ち始める前だけ）
#   - 引数の誤り → 64
# 見張りの間隔は WAIT_UNITY_POLL 秒（既定 5）。
set -u
usage() {
  echo "使い方: bash tools/wait-unity-harness.sh [--log <パス> | --project <パス> | --verify] [--which] <結果の行の正規表現> [上限秒=900] [無音の上限秒=0]" >&2
  exit 64
}

LOG_ARG="${UNITY_LOG:-}"
PROJECT_ARG="${UNITY_PROJECT:-}"
WHICH=0
CLI_LOG=""; CLI_PROJECT=""
while [ $# -gt 0 ]; do
  case "$1" in
    --log) [ $# -ge 2 ] || usage; CLI_LOG="$2"; shift 2 ;;
    --project) [ $# -ge 2 ] || usage; CLI_PROJECT="$2"; shift 2 ;;
    --verify) CLI_PROJECT="${VERIFY_DIR:-$(dirname "$(git -C "$(dirname "$0")" rev-parse --path-format=absolute --git-common-dir)")-verify}"; shift ;;
    --which) WHICH=1; shift ;;
    --) shift; break ;;
    -*) usage ;;
    *) break ;;
  esac
done
# 引数は環境変数より強い。--log と --project が両方あれば --log
if [ -n "$CLI_LOG" ] || [ -n "$CLI_PROJECT" ]; then LOG_ARG="$CLI_LOG"; PROJECT_ARG="$CLI_PROJECT"; fi
if [ -n "$LOG_ARG" ]; then PROJECT_ARG=""; fi
PROJECT="${PROJECT_ARG%/}"

# 対象プロジェクトを開いている Unity エディタ本体の PID（-batchMode の取り込み係は除く）。
# ps の出力を awk で見る（pgrep -f は自分や grep に当たる）。実行ファイルが …/Unity.app/Contents/MacOS/Unity のものだけ。-projectpath の後ろの語がパスと完全一致するものだけ
# （KoKoSimNext は KoKoSimNext-verify の前方一致なので、部分一致にしない）
unity_pid() {
  ps -axo pid=,command= | awk -v proj="$PROJECT" '
    tolower($0) !~ /-batchmode/ {
      n = split($0, a, " ")
      if (a[2] !~ /\/Unity\.app\/Contents\/MacOS\/Unity$/) next
      for (i = 2; i < n; i++) {
        p = a[i + 1]; sub(/\/$/, "", p)
        if (tolower(a[i]) == "-projectpath" && p == proj) { print a[1]; exit }
      }
    }'
}
# その PID が開いている Unity のログ（Logs/Unity/Editor*.log）
unity_log_of() {
  lsof -a -p "$1" -d 0-9999 -Fn 2>/dev/null | sed -n 's/^n//p' | grep '/Logs/Unity/Editor[^/]*\.log$' | head -1
}

PID=""
if [ -n "$PROJECT" ]; then
  PID=$(unity_pid)
  if [ -z "$PID" ]; then
    echo "STALL: ${PROJECT} を開いている Unity エディタが見つからない" >&2
    exit 7
  fi
  LOG=$(unity_log_of "$PID")
  if [ -z "$LOG" ]; then
    echo "STALL: Unity（pid ${PID}）が開いているログが見つからない" >&2
    exit 7
  fi
elif [ -n "$LOG_ARG" ]; then
  LOG="$LOG_ARG"
else
  LOG="$HOME/Library/Logs/Unity/Editor.log"
fi
if [ "$WHICH" = 1 ]; then
  echo "$LOG"
  exit 0
fi
[ $# -ge 1 ] && [ -n "${1:-}" ] || usage
PATTERN="$1"
LIMIT="${2:-900}"
SILENT_LIMIT="${3:-0}"
POLL="${WAIT_UNITY_POLL:-5}"
RELOAD_GRACE="${RELOAD_GRACE:-300}"
if [ -n "$PROJECT" ]; then echo "（${PROJECT} の Unity（pid ${PID}）のログを見る: ${LOG}）"; fi

START=$(($(wc -l < "$LOG" 2>/dev/null || echo 0) + 1))
BEGIN=$(date +%s)
LAST_SIZE=$(wc -c < "$LOG" 2>/dev/null || echo 0)
LAST_GROW=$BEGIN
RELOAD_SINCE=""
GONE_NOTED=0

fresh() { tail -n +"$START" "$LOG" 2>/dev/null; }

# 新しい行のドメインリロードを仕分ける。出力は
#   STALL <行>  … Play に入るとき以外のリロード（Play 中の再コンパイル等）
#   RELOADING   … Play に入るときのリロードの途中（まだ「Domain Reload Profiling:」が出ていない）
#   （空）       … リロードなし、または Play に入るときのリロードが終わった
reload_state() {
  fresh | awk '
    /^Reloading assemblies/ {
      if ($0 ~ /for play mode/) { entering = 1; busy = 1; next }
      # Play に入るときは「for play mode」の直後に「after forced synchronous recompile」が続く（同じ1回のリロード）
      if (entering && $0 ~ /after forced synchronous recompile/) { entering = 0; next }
      print "STALL " $0; stalled = 1; exit
    }
    /^Begin MonoManager ReloadAssembly/ { entering = 0 }
    /^Domain Reload Profiling:/ { busy = 0; entering = 0 }
    END { if (!stalled && busy) print "RELOADING" }
  '
}

while true; do
  NOW=$(date +%s)
  if [ -n "$PROJECT" ]; then
    # 対象の Unity が書いているログを引き直す。改名（Editor.log→Editor-prev.log）なら中身は同じなので行番号はそのまま。
    # 別のプロセス（再起動）になったら新しいログの頭から見る
    NEW_PID=$(unity_pid)
    if [ -z "$NEW_PID" ]; then
      if [ "$GONE_NOTED" = 0 ]; then echo "（${PROJECT} の Unity が見えない。最後のログ ${LOG} を見続ける）"; GONE_NOTED=1; fi
    else
      GONE_NOTED=0
      NEW_LOG=$(unity_log_of "$NEW_PID")
      if [ "$NEW_PID" != "$PID" ]; then
        echo "（Unity が再起動した（pid ${PID}→${NEW_PID}）。新しいログ ${NEW_LOG:-$LOG} の頭から見る）"
        PID="$NEW_PID"; [ -n "$NEW_LOG" ] && LOG="$NEW_LOG"; START=1; LAST_SIZE=0
      elif [ -n "$NEW_LOG" ] && [ "$NEW_LOG" != "$LOG" ]; then
        echo "（ログが ${LOG} から ${NEW_LOG} に改名された。続きから見る）"
        LOG="$NEW_LOG"
      fi
    fi
  fi
  # 待っている間にログが作り直された（Unity の再起動）なら、新しいログの頭から見る（issue #1255:
  # 以前は古い行番号のまま tail し続け、上限まで何も拾えなかった）
  if [ ! -f "$LOG" ] || [ "$(wc -l < "$LOG" 2>/dev/null || echo 0)" -lt $((START - 1)) ]; then
    echo "（ログが作り直された。新しいログの頭から見る）"
    START=1; LAST_SIZE=0
  fi
  if fresh | grep -q "$PATTERN"; then
    fresh | grep -B3 -A40 "$PATTERN" | grep -v '^UnityEngine\|^KokoSim\|^(File\|^System\|^$' | head -60
    exit 0
  fi
  RELOAD=$(reload_state)
  case "$RELOAD" in
    STALL*)
      echo "STALL: Play 中にドメインリロードが走った（確認のコルーチンは死んでいる）。Play を止めてやり直す"
      echo "  ${RELOAD#STALL }"
      exit 2 ;;
  esac
  if fresh | grep -q 'Exiting playmode\|ExitingPlayMode'; then
    echo "STALL: Play が止まった"
    exit 3
  fi
  # 例外は Unity の書式（行頭が「型名Exception: 」）だけを拾う。メッセージ中に "Exception:" を含むだけの
  # 無関係なログ行で止めない（issue #1255）
  EXC_RE='^[A-Za-z0-9_.`]*Exception: '
  if fresh | grep -q "$EXC_RE"; then
    echo "STALL: 例外が出た"
    fresh | grep -m1 -A8 "$EXC_RE"
    exit 4
  fi
  if [ $((NOW - BEGIN)) -ge "$LIMIT" ]; then
    echo "STALL: ${LIMIT}秒たっても結果が出ない"
    exit 5
  fi
  SIZE=$(wc -c < "$LOG" 2>/dev/null || echo 0)
  if [ "$SIZE" != "$LAST_SIZE" ]; then LAST_SIZE=$SIZE; LAST_GROW=$NOW; fi
  # Play に入るときのリロード中はログが長く黙ることがある（verify で 10〜30 秒）。その間は無音の時計を止める。
  # ただしリロードが RELOAD_GRACE 秒たっても終わらなければ、時計を戻す（本当に固まったなら 6 で抜ける）
  if [ "$RELOAD" = "RELOADING" ]; then
    [ -n "$RELOAD_SINCE" ] || RELOAD_SINCE=$NOW
    if [ $((NOW - RELOAD_SINCE)) -lt "$RELOAD_GRACE" ]; then LAST_GROW=$NOW; fi
  else
    RELOAD_SINCE=""
  fi
  if [ "$SILENT_LIMIT" -gt 0 ] && [ $((NOW - LAST_GROW)) -ge "$SILENT_LIMIT" ]; then
    echo "STALL: ログが${SILENT_LIMIT}秒伸びていない（固まった疑い）"
    exit 6
  fi
  sleep "$POLL"
done
