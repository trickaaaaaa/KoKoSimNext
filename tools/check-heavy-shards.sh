#!/usr/bin/env bash
# .github/workflows/ci.yml のシャード分割が、テストを過不足なく覆うか検証する（issue #23）。
#   heavy ジョブのシャード … Category=Heavy の全件
#   fast ジョブのシャード  … 日常ループ（Category!=Heavy&Category!=Perf）の全件
#
# 検査するのは2点:
#   1) 取りこぼしなし … どのシャードにも入らないテストが無い
#   2) 重複なし       … 同じテストが2つ以上のシャードで走らない（＝ランナー時間の無駄）
#
# 不変条件#5「バランス影響のある変更後は統計回帰を必ず実行」を満たすには（Heavy を回す PR と毎日の全 Heavy・issue #1867）、
# Heavy が1件でもどのシャードにも入らない状態を作ってはならない。CI の shard-coverage ジョブから呼ぶ。
set -euo pipefail

DOTNET="${DOTNET:-dotnet}"
command -v "$DOTNET" >/dev/null 2>&1 || DOTNET=/usr/local/share/dotnet/dotnet

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
SLN="$ROOT/engine/KokoSim.sln"
CI_YML="$ROOT/.github/workflows/ci.yml"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

"$DOTNET" build "$SLN" -c Release >/dev/null

# フィルタ式ごとに、そのシャードで走るテストの完全修飾名を列挙する。
list_tests() {
  "$DOTNET" test "$SLN" -c Release --no-build --filter "$1" --list-tests 2>/dev/null \
    | sed -n 's/^    \(KokoSim\..*\)$/\1/p' | LC_ALL=C sort
}

# $1=ジョブ名 $2=そのジョブが覆うべき全体のフィルタ。過不足があれば1を返す。
check_job() {
  local job="$1" whole="$2" f
  list_tests "$whole" > "$WORK/all.txt"
  echo "${job}: ${whole} … $(wc -l < "$WORK/all.txt" | tr -d ' ') 件"
  # 一覧の表示形式が変わる等で全体が0件になると「空＝空」で一致して緑になる。拾えていないのは赤にする。

  # ci.yml のこのジョブの部分から、シャードの filter 行を抜き出す。
  # bash 3.2（macOS 既定）でも動くよう mapfile は使わない。
  # 同じ filter が複数あるのは KOKOSIM_ABILITY_SHARD で中を割ったシャード（issue #2165）＝テストの集合は1つとして数える。
  awk -v job="  ${job}:" '/^  [^ #]/ { on = ($0 == job) } on' "$CI_YML" \
    | sed -n 's/^ *filter: "\(.*\)"$/\1/p' | awk '!seen[$0]++' > "$WORK/filters.txt"
  if [ ! -s "$WORK/filters.txt" ] || [ ! -s "$WORK/all.txt" ]; then
    echo "NG: ${job} のシャードの filter かテストの一覧を取れなかった（dotnet test --list-tests の表示形式が変わった可能性）" >&2
    return 1
  fi

  : > "$WORK/union.txt"
  local empty=0
  while IFS= read -r f; do
    list_tests "$f" > "$WORK/shard.txt"
    printf '  %4d 件  %s\n' "$(wc -l < "$WORK/shard.txt" | tr -d ' ')" "$f"
    if [ ! -s "$WORK/shard.txt" ]; then
      echo "NG: ${job} のシャード「${f}」が0件（filter の書き間違いか、一覧を拾えていない）" >&2
      empty=1
    fi
    cat "$WORK/shard.txt" >> "$WORK/union.txt"
  done < "$WORK/filters.txt"

  [ "$empty" = 0 ] || return 1

  # 件数ごと比べる（uniq にしない）。引数の表示が同じ Theory のケースは、同じ名前で2行並ぶため。
  LC_ALL=C sort "$WORK/union.txt" > "$WORK/union-sorted.txt"
  if ! diff "$WORK/all.txt" "$WORK/union-sorted.txt" > "$WORK/diff.txt"; then
    echo "NG: ${job} のシャードを足しても全体と一致しない（< が取りこぼし / > が重複か余分）:" >&2
    cat "$WORK/diff.txt" >&2
    return 1
  fi
  echo "OK: ${job} のシャードは全体を過不足なく覆っている"
}

status=0
check_job heavy "Category=Heavy" || status=1
check_job fast "Category!=Heavy&Category!=Perf" || status=1
exit "$status"
