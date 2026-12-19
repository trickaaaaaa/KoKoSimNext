#!/usr/bin/env bash
# 手元で Heavy（統計回帰）を回す入口。リポジトリ全体（全 worktree）で同時に1本だけ走らせる（issue #2383）。
#
# 使い方:
#   bash tools/run-heavy.sh            # Heavy 全部（約9分）
#   bash tools/run-heavy.sh 1          # 前半（約4分）
#   bash tools/run-heavy.sh 2          # 後半（約6分）。Bash ツールの上限10分に収めるための2分割
#   HEAVY_LOCK_WAIT=0 bash tools/run-heavy.sh 1   # 待たずに諦める（既定は180秒待つ）
#
# 終了コード: dotnet test のまま（0＝緑）。75＝別の Heavy が走っていて回せなかった（失敗ではない。同じコマンドをもう一度）。
# 待ちを180秒で区切るのは、待ち＋実行（最長約6分）を Bash ツールの上限10分に収めるため。
#
# ロックは全 worktree が共有する .git の下に置く。持ち主の PID が死んでいれば回収する。
set -uo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
DOTNET="${DOTNET:-dotnet}"
command -v "$DOTNET" >/dev/null 2>&1 || DOTNET=/usr/local/share/dotnet/dotnet
WAIT="${HEAVY_LOCK_WAIT:-180}"
LOCK="${HEAVY_LOCK_DIR:-$(cd "$ROOT" && cd "$(git rev-parse --git-common-dir)" && pwd)/heavy-test.lock}"

FIRST="FullyQualifiedName~Balance.GameRegressionTests|FullyQualifiedName~Balance.BalanceRegressionTests|FullyQualifiedName~AbilitySensitivityTests|FullyQualifiedName~CaptureTimelinesCost"
case "${1:-all}" in
  all) filter="Category=Heavy" ;;
  1)   filter="Category=Heavy&(${FIRST})" ;;
  2)   filter="Category=Heavy&$(printf '%s' "$FIRST" | sed 's/~/!~/g; s/|/\&/g')" ;;
  *)   echo "使い方: bash tools/run-heavy.sh [all|1|2]" >&2; exit 2 ;;
esac

waited=0
until mkdir "$LOCK" 2>/dev/null; do
  owner="$(cat "$LOCK/owner" 2>/dev/null)"
  if [ -n "$owner" ] && ! kill -0 "$owner" 2>/dev/null; then
    # 死んだロックは改名してから消す。改名できるのは1人だけなので、同時に気づいても取り直しと衝突しない
    if mv "$LOCK" "$LOCK.stale.$$" 2>/dev/null; then
      if [ "$(cat "$LOCK.stale.$$/owner" 2>/dev/null)" = "$owner" ]; then
        echo "[heavy] 持ち主 PID ${owner} が居ないのでロックを回収" >&2
        rm -rf "$LOCK.stale.$$"
      else
        # 見てから改名するまでに別の人が取り直していた＝生きているロックなので戻す
        mv "$LOCK.stale.$$" "$LOCK" 2>/dev/null || true
      fi
    fi
    continue
  fi
  if [ "$waited" -ge "$WAIT" ]; then
    echo "[heavy] 別の Heavy が実行中（PID ${owner:-不明}）。同じコマンドをもう一度回してください（終了コード75）" >&2
    exit 75
  fi
  sleep 2; waited=$((waited+2))
done
echo $$ > "$LOCK/owner"

pid=""
release() { [ "$(cat "$LOCK/owner" 2>/dev/null)" = "$$" ] && rm -rf "$LOCK"; return 0; }
trap release EXIT
# 途中で切られたら（Bash ツールの時間切れなど）テストも止めてからロックを外す。止めないと、外れたロックの裏で走り続ける
trap '[ -n "$pid" ] && { pkill -TERM -P "$pid"; kill "$pid"; wait "$pid"; } 2>/dev/null; exit 143' INT TERM HUP

cd "$ROOT" || exit 1
"$DOTNET" test engine/ -c Release --filter "$filter" &
pid=$!
wait "$pid"
