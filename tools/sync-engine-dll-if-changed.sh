#!/usr/bin/env bash
# git フック（post-checkout / post-merge / post-rewrite）から呼ぶ。HEAD が動いた前後で
# engine/KokoSim.Engine か data/ が変わったとき、または DLL がまだ無いときだけ
# tools/sync-engine-dll.sh を回す（issue #785）。DLL は Git 管理外なので、ブランチを
# 切り替えても pull しても、ここで作り直さない限り Unity は古い DLL のまま動く。
#
# 使い方: bash tools/sync-engine-dll-if-changed.sh <旧ref> <新ref>
# フックの後処理なので、失敗しても git 操作は止めない（警告だけ出して 0 で終わる）。
# SYNC_STRICT=1 のときだけ、同期に失敗したら 1 で終わる（verify-checkout.sh が失敗に気づくため・issue #3004）。
#
# 同期できた HEAD の engine/・data/ の中身（tree）を .git の中の印（kokosim-engine-dll-sig）に残す。
# 印があるときは「印 ≠ いまの HEAD」だけで作り直しを決める＝一度失敗した後、差の無い切り替えでも自然に直る。
# 失敗したときは印を failed にする。印が無い古い checkout は、これまでどおり旧 ref との差で決める。
set -u

root="$(git rev-parse --show-toplevel 2>/dev/null)" || exit 0
old="${1:-}"; new="${2:-HEAD}"
dll="$root/Assets/Plugins/KokoSim/KokoSim.Engine.dll"

sigfile="$(git -C "$root" rev-parse --absolute-git-dir 2>/dev/null)/kokosim-engine-dll-sig"
sig="$(git -C "$root" rev-parse "HEAD:engine/KokoSim.Engine" "HEAD:data" 2>/dev/null | tr '\n' ' ')"

need=0
if [ ! -f "$dll" ]; then
  need=1
elif [ -f "$sigfile" ]; then
  [ "$(cat "$sigfile")" = "$sig" ] || need=1
elif [ -z "$old" ] || ! git -C "$root" rev-parse -q --verify "$old^{commit}" >/dev/null 2>&1; then
  need=1   # 旧 ref が無い（clone 直後など）＝比べられないので作り直す
elif ! git -C "$root" diff --quiet "$old" "$new" -- engine/KokoSim.Engine data 2>/dev/null; then
  need=1
fi
[ "$need" = 0 ] && exit 0

echo "[engine-dll] engine/ か data/ が変わったので DLL と Resources/KokoSimData を作り直します…"
if bash "$root/tools/sync-engine-dll.sh" "$root"; then
  printf '%s' "$sig" > "$sigfile" 2>/dev/null || true
else
  echo "failed" > "$sigfile" 2>/dev/null || true
  echo "[engine-dll] ⚠ 同期に失敗しました。手で bash tools/sync-engine-dll.sh を回してください。" >&2
  [ "${SYNC_STRICT:-0}" = 1 ] && exit 1
fi
exit 0
