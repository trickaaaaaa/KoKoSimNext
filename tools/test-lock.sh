#!/usr/bin/env bash
# engine のテストを、リポジトリ全体（全 worktree）で同時に1本だけ走らせるための部品（issue #2383・#2712）。
# tools/run-heavy.sh と tools/run-fast-tests.sh が読み込む（source）。テストは1本で CPU を使い切るので、
# 何本も重なると、どれも Bash ツールの上限（10分）に届いて切られる。
#
# 読み込む側が先に決めておくもの:
#   ROOT            リポジトリ（worktree）の場所
#   TEST_LOCK_WAIT  ほかのテストが終わるのを待つ秒数。過ぎたら終了コード75で終わる（失敗ではない）
#
# ロックは全 worktree が共有する .git の下に置く。持ち主の PID が死んでいれば回収する。
DOTNET="${DOTNET:-dotnet}"
command -v "$DOTNET" >/dev/null 2>&1 || DOTNET=/usr/local/share/dotnet/dotnet
TEST_LOCK="${TEST_LOCK_DIR:-$(cd "$ROOT" && cd "$(git rev-parse --git-common-dir)" && pwd)/heavy-test.lock}"

# 順番が来たら $1 の絞り込みでテストを回し、その終了コードで終わる
run_tests_alone() { # $1=絞り込み
  waited=0
  until mkdir "$TEST_LOCK" 2>/dev/null; do
    owner="$(cat "$TEST_LOCK/owner" 2>/dev/null)"
    if [ -n "$owner" ] && ! kill -0 "$owner" 2>/dev/null; then
      # 死んだロックは改名してから消す。改名できるのは1人だけなので、同時に気づいても取り直しと衝突しない
      if mv "$TEST_LOCK" "$TEST_LOCK.stale.$$" 2>/dev/null; then
        if [ "$(cat "$TEST_LOCK.stale.$$/owner" 2>/dev/null)" = "$owner" ]; then
          echo "[test] 持ち主 PID ${owner} が居ないのでロックを回収" >&2
          rm -rf "$TEST_LOCK.stale.$$"
        else
          # 見てから改名するまでに別の人が取り直していた＝生きているロックなので戻す
          mv "$TEST_LOCK.stale.$$" "$TEST_LOCK" 2>/dev/null || true
        fi
      fi
      continue
    fi
    if [ "$waited" -ge "$TEST_LOCK_WAIT" ]; then
      echo "[test] 別のテストが実行中（PID ${owner:-不明}）。同じコマンドをもう一度回してください（終了コード75）" >&2
      exit 75
    fi
    sleep 2; waited=$((waited+2))
  done
  echo $$ > "$TEST_LOCK/owner"

  pid=""
  release() { [ "$(cat "$TEST_LOCK/owner" 2>/dev/null)" = "$$" ] && rm -rf "$TEST_LOCK"; return 0; }
  trap release EXIT
  # 途中で切られたら（Bash ツールの時間切れなど）テストも止めてからロックを外す。止めないと、外れたロックの裏で走り続ける
  trap '[ -n "$pid" ] && { pkill -TERM -P "$pid"; kill "$pid"; wait "$pid"; } 2>/dev/null; exit 143' INT TERM HUP

  cd "$ROOT" || exit 1
  "$DOTNET" test engine/ -c Release --filter "$1" &
  pid=$!
  wait "$pid"
}
