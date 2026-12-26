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

# ロックの持ち主がもう居ないか（0＝居ない＝外してよい）。次のどれでも「居ない」とみなす（issue #3004）:
#   - 番号が無いまま作られてから TEST_LOCK_GRACE 秒（既定10）たった（作った直後・外す途中の強制終了で残る）
#   - 番号のプロセスが居ない
#   - 番号のプロセスは居るが、ロックを取った時の開始時刻と違う（死んだ後に番号を別のプロセスが使い回している）
# 開始時刻（started）が無い古い形のロックは、番号が生きていれば生きているものとして扱う。
# 更新時刻は GNU の stat -c を先に試す（GNU では -f がファイルシステム情報を出し、標準出力に混ざる）
lock_is_dead() {
  local owner started now mt
  owner="$(cat "$TEST_LOCK/owner" 2>/dev/null)"
  if [ -z "$owner" ]; then
    mt="$(stat -c %Y "$TEST_LOCK" 2>/dev/null || stat -f %m "$TEST_LOCK" 2>/dev/null)" || return 1
    now="$(date +%s)"
    [ $((now - mt)) -ge "${TEST_LOCK_GRACE:-10}" ]
    return
  fi
  kill -0 "$owner" 2>/dev/null || return 0
  started="$(cat "$TEST_LOCK/started" 2>/dev/null)"
  [ -n "$started" ] && [ "$(ps -o lstart= -p "$owner" 2>/dev/null)" != "$started" ]
}

# 死んだロックを外す。外す人は1人だけ（.reap を取れた人）。外している間は新しく取れない（ロックの dir が残っているため）ので、
# 「見てから外すまでに別の人が取り直した」ことは起きない。外す人が途中で死んだ .reap は30秒で外す
reap_dead_lock() {
  if mkdir "$TEST_LOCK.reap" 2>/dev/null; then
    if lock_is_dead; then
      echo "[test] 持ち主（PID $(cat "$TEST_LOCK/owner" 2>/dev/null || true)）が居ないのでロックを回収" >&2
      rm -rf "$TEST_LOCK"
    fi
    rmdir "$TEST_LOCK.reap" 2>/dev/null || true
  else
    local mt
    mt="$(stat -c %Y "$TEST_LOCK.reap" 2>/dev/null || stat -f %m "$TEST_LOCK.reap" 2>/dev/null)" || return 0
    [ $(( $(date +%s) - mt )) -ge 30 ] && rm -rf "$TEST_LOCK.reap"
  fi
  return 0
}

# 順番が来たら $1 の絞り込みでテストを回し、その終了コードで終わる
run_tests_alone() { # $1=絞り込み  $2以降=dotnet test へそのまま渡す追加の引数（--logger など）
  local filter="$1"
  shift
  waited=0
  held=0
  pid=""
  # 取る前に張る。取った直後・番号を書く前に切られても外れるように、取れたかは held で持つ
  # 番号が別の人のものなら外さない（万一回収されて取り直されていたとき、その人のロックを消さない）
  release() {
    [ "$held" = 1 ] || return 0
    case "$(cat "$TEST_LOCK/owner" 2>/dev/null)" in ""|"$$") rm -rf "$TEST_LOCK" ;; esac
    return 0
  }
  trap release EXIT
  # 途中で切られたら（Bash ツールの時間切れなど）テストも止めてからロックを外す。止めないと、外れたロックの裏で走り続ける
  trap '[ -n "$pid" ] && { pkill -TERM -P "$pid"; kill "$pid"; wait "$pid"; } 2>/dev/null; exit 143' INT TERM HUP
  until mkdir "$TEST_LOCK" 2>/dev/null; do
    reap_dead_lock
    if mkdir "$TEST_LOCK" 2>/dev/null; then break; fi
    if [ "$waited" -ge "$TEST_LOCK_WAIT" ]; then
      echo "[test] 別のテストが実行中（PID $(cat "$TEST_LOCK/owner" 2>/dev/null || echo 不明)）。同じコマンドをもう一度回してください（終了コード75）" >&2
      exit 75
    fi
    sleep 2; waited=$((waited+2))
  done
  held=1
  echo $$ > "$TEST_LOCK/owner"
  ps -o lstart= -p $$ > "$TEST_LOCK/started" 2>/dev/null || true

  cd "$ROOT" || exit 1
  "$DOTNET" test engine/ -c Release --filter "$filter" ${1+"$@"} &
  pid=$!
  wait "$pid"
}
