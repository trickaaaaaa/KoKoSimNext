#!/usr/bin/env bash
# engine-ci の gate（.github/workflows/ci.yml）: この実行で Heavy（統計回帰）を回すかを決める。
# 出力: 理由を標準出力へ、結果を GITHUB_OUTPUT へ run=true / run=false で書く。
# 判定の中身は tools/needs-heavy.sh が単一ソース。ここは「どこからの差分を見るか」だけを決める。
#
# 基準（どこからの差分か）:
#   pull_request … PR の base
#   push（main） … main で最後に緑になった実行のコミット（issue #2710）。直前の push を基準にすると、
#                  Heavy の途中で次のマージに打ち切られた変更が、次の判定から抜ける（続けてマージすると、
#                  係数を変えた変更の Heavy を一度も終えないまま緑になっていた）。緑の実行は、その前の緑からの差分を
#                  見終わっている＝打ち切られた分・赤だった分は、緑になるまで次の実行の差分に入り続ける。
#   それ以外（schedule / workflow_dispatch） … 判定せず常に全 Heavy
# 夜間エージェントの個別 PR（issue/N-agent）は Heavy を省く。マージ係が何件か重ねたまとめ PR
# （night-bundle/…）で1回だけ回す（個別に回すと、同時に走る PR で CI が詰まる。2026-12-24 の夜の実測）。
# 個別のままマージするときは、run-heavy ラベルを付けてから push する。
# 基準を取れないときは「要る」に倒す。
#
# 環境変数: EVENT・PR_BASE・PR_HEAD（PR のブランチ名）・PR_LABELS（コンマ区切り）・GH_TOKEN（push のとき gh で実行の一覧を読む。actions: read が要る）
set -uo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
OUT="${GITHUB_OUTPUT:-/dev/null}"
decide() { echo "run=$1" >> "$OUT"; exit 0; }

# main で最後に緑になった実行のコミット。fork の PR のブランチ名が main のこともあるので、イベントで絞る
last_green() {
  gh run list --workflow engine-ci --branch main --status success --limit 50 --json headSha,event \
    --jq '[.[] | select(.event=="push" or .event=="schedule" or .event=="workflow_dispatch")][0].headSha // empty' 2>/dev/null
}

case "${EVENT:-}" in
  pull_request) base="${PR_BASE:-}"; what="PR の base" ;;
  push)         base="$(last_green)"; what="main で最後に緑だった実行" ;;
  *)            echo "Heavy 要: ${EVENT:-不明} は常に全 Heavy を回す"; decide true ;;
esac
if [ -z "$base" ] || [ -z "${base//0/}" ] || ! git -C "$ROOT" cat-file -e "${base}^{commit}" 2>/dev/null; then
  echo "Heavy 要: 基準のコミットを取れない（${what}: ${base:-なし}）"; decide true
fi
echo "基準: ${what} ${base}"
# CI の定義（シャードの分け方・Heavy の回し方）を変えたら、Heavy が実際に回るかを確かめる
if git -C "$ROOT" diff --name-only "$base...HEAD" | grep -qxE '\.github/workflows/ci\.yml|tools/ci-gate\.sh'; then
  echo "Heavy 要: CI の定義を変更"; decide true
fi
if [ "$EVENT" = pull_request ] && printf '%s' "${PR_HEAD:-}" | grep -qxE 'issue/[0-9]+-agent' \
   && ! printf '%s' ",${PR_LABELS:-}," | grep -q ',run-heavy,'; then
  echo "Heavy 省略: 夜間の個別 PR はまとめ PR で回す（このままマージするなら run-heavy ラベルを付けて push し直す）"; decide false
fi
# 「不要」は終了コード1だけ。判定が壊れたとき（構文エラーの2・見つからない127 など）は「要る」に倒す（issue #2730）
bash "$ROOT/tools/needs-heavy.sh" "$base" "$ROOT" HEAD
case $? in
  0) decide true ;;
  1) decide false ;;
  *) echo "Heavy 要: 判定スクリプトが失敗した（tools/needs-heavy.sh）"; decide true ;;
esac
