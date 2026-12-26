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
CI_YML="${CI_YML:-$ROOT/.github/workflows/ci.yml}"   # 検査の自己確認のため差し替えられる
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

[ -n "${ONLY_ABILITY_SHARDS:-}" ] || "$DOTNET" build "$SLN" -c Release >/dev/null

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

# 同じ filter を ability_shard（k/n）で割っているシャードの組を確かめる（issue #3100-9）。
# 上の check_job は同じ filter を1つにまとめて集合を比べるので、k の抜け・重複や n の食い違いを見ない。
#   - 同じ filter の中で n が全部同じ
#   - k が 1〜n を1回ずつ
#   - ability_shard のあるものと無いものが混ざらない
# bash 3.2 で動かすため mapfile・連想配列は使わない。
check_ability_shards() { # $1=ジョブ名
  local job="$1"
  awk -v job="  ${job}:" '
    /^  [^ #]/ { on = ($0 == job); next }
    !on { next }
    /^ *- name:/ { shard = "-"; next }
    /^ *ability_shard:/ { v = $0; sub(/^[^"]*"/, "", v); sub(/".*$/, "", v); shard = v; next }
    /^ *filter: "/ { f = $0; sub(/^ *filter: "/, "", f); sub(/"$/, "", f); print f "\t" shard }
  ' "$CI_YML" | LC_ALL=C sort > "$WORK/pairs.txt"
  local bad=0 filters f
  filters="$(cut -f1 "$WORK/pairs.txt" | uniq)"
  while IFS= read -r f; do
    [ -z "$f" ] && continue
    local shards
    shards="$(awk -F'\t' -v f="$f" '$1 == f { print $2 }' "$WORK/pairs.txt")"
    if printf '%s\n' "$shards" | grep -qx -- '-'; then
      if [ "$(printf '%s\n' "$shards" | wc -l | tr -d ' ')" != 1 ]; then
        echo "NG: ${job} の「${f}」は ability_shard のあるものと無いものが混ざっている（または同じ filter が重複）" >&2
        bad=1
      fi
      continue
    fi
    local ns n k
    ns="$(printf '%s\n' "$shards" | sed 's#^[^/]*/##' | LC_ALL=C sort -u)"
    if [ "$(printf '%s\n' "$ns" | wc -l | tr -d ' ')" != 1 ]; then
      echo "NG: ${job} の「${f}」は ability_shard の n が食い違っている: $(printf '%s' "$ns" | tr '\n' ' ')" >&2
      bad=1; continue
    fi
    n="$ns"
    case "$n" in ''|*[!0-9]*) echo "NG: ${job} の「${f}」の ability_shard が k/n の形でない" >&2; bad=1; continue ;; esac
    k=1
    while [ "$k" -le "$n" ]; do
      c="$(printf '%s\n' "$shards" | grep -cx "${k}/${n}" || true)"
      if [ "$c" != 1 ]; then
        echo "NG: ${job} の「${f}」の ability_shard ${k}/${n} が ${c} 個（1個でなければならない）" >&2
        bad=1
      fi
      k=$((k + 1))
    done
    if [ "$(printf '%s\n' "$shards" | wc -l | tr -d ' ')" != "$n" ]; then
      echo "NG: ${job} の「${f}」は ability_shard が ${n} 個でない（範囲外の k か余分がある）" >&2
      bad=1
    fi
  done <<< "$filters"
  [ "$bad" = 0 ] && echo "OK: ${job} の ability_shard は k=1..n を1回ずつ・n は揃っている"
  return "$bad"
}

status=0
if [ -n "${ONLY_ABILITY_SHARDS:-}" ]; then   # 自己確認用: ci.yml の写しを CI_YML で渡し、k/n の検査だけ回す
  check_ability_shards heavy || exit 1
  exit 0
fi
check_job heavy "Category=Heavy" || status=1
check_job fast "Category!=Heavy&Category!=Perf" || status=1
check_ability_shards heavy || status=1
exit "$status"
