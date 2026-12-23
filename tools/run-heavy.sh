#!/usr/bin/env bash
# 手元で Heavy（統計回帰）を回す入口。リポジトリ全体（全 worktree）で同時に1本だけ走らせる（issue #2383）。
#
# 使い方:
#   bash tools/run-heavy.sh                              # 全部。CI で25本に分けた分を足すと約175分ある（2026-12-23実測）
#   bash tools/run-heavy.sh MatchupGridRegressionTests   # 名前に一致するクラスだけ（複数並べてよい）
#   TEST_LOCK_WAIT=0 bash tools/run-heavy.sh …          # 待たずに諦める（既定は180秒待つ）
#
# 全部を確かめるのは PR の CI に任せる（分割して15〜25分）。手元で使うのは、落ちたテストを1つ調べるときなど。
# 夜間エージェントのセッションは使わない（issue #2712）。
#
# 終了コード: dotnet test のまま（0＝緑）。75＝別のテストが走っていて回せなかった（失敗ではない。同じコマンドをもう一度）。
#
set -uo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
TEST_LOCK_WAIT="${TEST_LOCK_WAIT:-180}"
. "$ROOT/tools/test-lock.sh"

names=""
for n in "$@"; do
  case "$n" in
    ''|*[!A-Za-z0-9_.]*) echo "使い方: bash tools/run-heavy.sh [テストのクラス名 …]" >&2; exit 2 ;;
  esac
  names="${names:+$names|}FullyQualifiedName~$n"
done
filter="Category=Heavy${names:+&($names)}"

run_tests_alone "$filter"
