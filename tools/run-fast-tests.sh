#!/usr/bin/env bash
# 日常のテスト（Category!=Heavy&Category!=Perf）を回す入口。リポジトリ全体で同時に1本だけ走らせる。
#
# 使い方:
#   bash tools/run-fast-tests.sh      # 全部
#   bash tools/run-fast-tests.sh 1    # 前半（試合: Match。打球の絵の Match.Timeline を除く）
#   bash tools/run-fast-tests.sh 2    # 後半（それ以外のすべて）
#
# 2つに分けてあるのは、夜間エージェントの Bash ツールの上限（1回10分）に収めるため。全部を1回で回していた頃は、
# 並んで走るワーカーと CPU を取り合い、2026-12-18〜19 の夜は6件中5件が10分で切られてやり直しになった。
# 後半は前半の条件の裏返し＝合わせると必ず全部になり、重なりも無い（tools/tests/test_run_heavy.py が見張る）。
#
# 環境変数: TEST_LOCK_WAIT（ほかのテストを待つ秒数・既定 240＝待ち＋1本ぶんを10分に収める）・TEST_ROOT（別の worktree を回すとき）
# 終了コード: dotnet test のまま（0＝緑）。75＝別のテストが走っていて回せなかった（失敗ではない。同じコマンドをもう一度）。
set -uo pipefail

FAST="Category!=Heavy&Category!=Perf"
case "${1:-all}" in
  all) filter="$FAST" ;;
  1)   filter="$FAST&FullyQualifiedName~Engine.Tests.Match.&FullyQualifiedName!~Engine.Tests.Match.Timeline." ;;
  2)   filter="$FAST&(FullyQualifiedName!~Engine.Tests.Match.|FullyQualifiedName~Engine.Tests.Match.Timeline.)" ;;
  *)   echo "使い方: bash tools/run-fast-tests.sh [1|2]" >&2; exit 2 ;;
esac

HERE="$(cd "$(dirname "$0")" && pwd)"
ROOT="${TEST_ROOT:-$(cd "$HERE/.." && pwd)}"
TEST_LOCK_WAIT="${TEST_LOCK_WAIT:-240}"
. "$HERE/test-lock.sh"
run_tests_alone "$filter"
