#!/usr/bin/env bash
# 夜間エージェント（tools/overnight-agent.sh）の部品。読み込む側（source）で使う。
# 本体から切り離してあるのは、claude や GitHub を動かさずに試せるようにするため（tools/tests/test_overnight_lib.py）。
#   - ワーカーどうしの排他（ロック）
#   - 動いているランを見分ける・子と孫まで止める（issue #2707）
#   - worktree に、まだどこにも残していない作業があるかを見る・退避する（issue #2708）
#   - main の CI の実行一覧から「いま赤か」を決める（issue #2710）
#   - 赤い CI のログから、落ちたテストと理由だけを抜き出す（issue #2712）

# ── ロック（中身が持ち主の PID のファイル。LOG_DIR はラン毎に新規なので跨ぎ stale は無い） ──
# 「無いときだけ作る」は bash 自身（set -C）に任せる。mkdir コマンドは、Ubuntu 26.04 の uutils 版が
# 同時に実行すると両方に成功を返し、2人が同時に入った（issue #3085）。
# **持ち主が死んでいるときだけ**奪う（issue #1232）。
# 時間で奪うと、奪われた側の unlock が奪った側のロックまで消し、2つが同時に走る事故になる。
# bash 3.2 に BASHPID が無いので、各ワーカー（サブシェル）の PID は exec した sh の PPID で取る
# （exec でコマンド置換のサブシェル自体を sh に置き換える＝PPID がこのシェルになる）。
MYPID=$$
self_pid() { MYPID="$(exec sh -c 'echo $PPID')"; }
lock() {
  local l="$1" owner
  until ( set -C; echo "$MYPID" > "$l" ) 2>/dev/null; do
    owner="$(cat "$l" 2>/dev/null)"
    if [ -n "$owner" ] && ! kill -0 "$owner" 2>/dev/null; then
      echo "[lock] 持ち主 PID ${owner} が居ないので ${l##*/} を回収" >&2
      rm -f "$l"; continue
    fi
    sleep 2
  done
}
# 自分が持っているときだけ外す（他人のロックを消さない）
unlock() {
  local owner; owner="$(cat "$1" 2>/dev/null)"
  if [ -z "$owner" ] || [ "$owner" = "$MYPID" ]; then rm -f "$1" 2>/dev/null || true; fi
}

# ── プロセス ──

# 夜間エージェントのプロセスか（PID は使い回されるので、番号だけでなくコマンドも見る）
is_overnight_pid() { # $1=pid
  [ -n "${1:-}" ] && ps -p "$1" -o command= 2>/dev/null | grep -q 'overnight-agent\.sh'
}

# 記録されている本体・ワーカーのうち、まだ動いている PID を空白区切りで返す
running_overnight_pids() { # $1=記録のあるフォルダ（out/overnight）
  local p out=""
  for p in $(cat "$1/current.pid" "$1/current.workers" 2>/dev/null); do
    [ "$p" = "$$" ] && continue
    is_overnight_pid "$p" && out="$out $p"
  done
  echo "${out# }"
}

# 子孫の PID（親→子の順）。止める前に全部集める＝親を先に止めて PPID が 1 に変わっても取りこぼさない
descendants() { # $1=pid
  local c
  for c in $(pgrep -P "$1" 2>/dev/null); do
    echo "$c"
    descendants "$c"
  done
}

# 子孫を止める（自分自身は止めない）。$2=keep-git なら git / gh は残す＝途中の1手を最後までさせる。
# 5秒待っても残っていれば KILL する。
stop_descendants() { # $1=pid [$2=keep-git]
  local p name list="" left i
  for p in $(descendants "$1"); do
    if [ "${2:-}" = "keep-git" ]; then
      name="$(ps -p "$p" -o comm= 2>/dev/null)"
      case "${name##*/}" in git|git-*|gh) continue ;; esac
    fi
    list="$list $p"
  done
  [ -z "$list" ] && return 0
  kill -TERM $list 2>/dev/null
  for i in 1 2 3 4 5; do
    left=""
    for p in $list; do kill -0 "$p" 2>/dev/null && left="$left $p"; done
    [ -z "$left" ] && return 0
    sleep 1
  done
  kill -KILL $left 2>/dev/null
  return 0
}

# claude を専用のプロセスグループ（新しいセッション）で起動する。サブシェルの中で exec で呼ぶ＝PID は claude のまま。
# 終わった後に親をたどれなくなった子孫（裏のテストなど）を、グループごと止めるため（stop_group・issue #3003）
in_own_group() { exec perl -MPOSIX -e 'POSIX::setsid(); exec { $ARGV[0] } @ARGV or die "exec: $!"' "$@"; }

# グループ（in_own_group で起動した PID）の全員を止める。5秒待っても残っていれば KILL する
stop_group() { # $1=pid
  local i
  kill -TERM -- "-$1" 2>/dev/null || return 0
  for i in 1 2 3 4 5; do
    kill -0 -- "-$1" 2>/dev/null || return 0
    sleep 1
  done
  kill -KILL -- "-$1" 2>/dev/null
  return 0
}

# 時間切れ・無進捗で claude を止める。先に子孫を集めて止め（孫の bash → dotnet まで）、本体、グループの順
stop_session() { # $1=pid
  stop_descendants "$1"
  kill "$1" 2>/dev/null
  stop_group "$1"
}

# 見張り（サブシェルの中の sleep を持つ）を、その子ごと止めて回収する。親だけ止めると sleep が孤児で残る
stop_helper() { # $1=pid
  stop_descendants "$1"
  { kill "$1" && wait "$1"; } 2>/dev/null || true
}

# 割当: 「ワーカー番号<TAB>行」を出す。入力は fetch_issues の出力（番号\tタイトル\tISUNITY）。
# ワーカーが1本なら並びをそのまま 0 へ（ship-blocker → bug → その他 → post-1.0 を崩さない）。
# 2本以上は area:unity を worker 0 に集め、残りを 1.. へ順に分ける（unity が無ければ 0.. へ）
assign_issues() { # $1=issues $2=ワーカー数
  local issues="$1" n="$2" has_unity start span
  if [ "$n" -le 1 ]; then
    printf '%s\n' "$issues" | awk -F'\t' 'NF {printf "0\t%s\n", $0}'
    return 0
  fi
  has_unity="$(printf '%s\n' "$issues" | awk -F'\t' '$3==1' | head -1)"
  if [ -n "$has_unity" ]; then start=1; span=$((n-1)); else start=0; span=$n; fi
  printf '%s\n' "$issues" | awk -F'\t' -v s="$start" -v n="$span" '
    $3==1 {printf "0\t%s\n", $0}
    $3==0 && NF {printf "%d\t%s\n", s + (c % n), $0; c++}'
}

# ── 作業を失わないための確認と退避 ──

# 生成物（Git 管理外）を除く pathspec。GEN_FILES（空白区切り）から作り、EXCLUDES に入れる。
# ":(glob)x" は ":(exclude,glob)x" へ組み直す（":(exclude):(glob)x" は不正な pathspec で status ごと失敗する）
build_excludes() {
  local f
  EXCLUDES=()
  for f in ${GEN_FILES:-}; do
    case "$f" in
      ":(glob)"*) EXCLUDES+=(":(exclude,glob)${f#:(glob)}") ;;
      *)          EXCLUDES+=(":(exclude)$f") ;;
    esac
  done
}

# 未コミットの変更（未追跡を含む・生成物は除く）があるか。読めないときは「ある」に倒す
has_uncommitted() { # $1=worktree
  local st
  build_excludes
  st="$(git -C "$1" status --porcelain -- . ${EXCLUDES[@]+"${EXCLUDES[@]}"} 2>/dev/null)" || return 0
  [ -n "$st" ]
}

# コミットに入っていない新しいファイル（未追跡と、add しただけのもの。生成物は除く）を1行ずつ出す。
# `git reset --hard` は未追跡のファイルを残し、add しただけのファイルは消す。
forgotten_files() { # $1=worktree
  build_excludes
  git -C "$1" -c core.quotePath=false status --porcelain --untracked-files=all -- . ${EXCLUDES[@]+"${EXCLUDES[@]}"} 2>/dev/null \
    | sed -n -e 's/^?? //p' -e 's/^A. //p'
}

# worktree に、消すと失われる作業があるか。あれば理由を1行出して 0、無ければ 1。
#   - 未コミットの変更・未追跡のファイル（生成物は除く）
#   - リモートのどのブランチにも載っていないコミット
# 状態を読めないときは「ある」に倒す（分からないものは消さない）。
unsaved_work() { # $1=worktree
  local wt="$1" st n
  [ -d "$wt" ] || return 1
  build_excludes
  if ! st="$(git -C "$wt" status --porcelain -- . ${EXCLUDES[@]+"${EXCLUDES[@]}"} 2>/dev/null)"; then
    echo "状態を読めない"; return 0
  fi
  if [ -n "$st" ]; then
    echo "未コミットの変更が $(printf '%s\n' "$st" | wc -l | tr -d ' ') 件"; return 0
  fi
  if ! n="$(git -C "$wt" rev-list --count HEAD --not --remotes 2>/dev/null)"; then
    echo "コミットを読めない"; return 0
  fi
  if [ "$n" -gt 0 ]; then echo "push していないコミットが ${n} 件"; return 0; fi
  return 1
}

# その worktree が `git worktree lock` されているか（人が使っている印）
worktree_locked() { # $1=リポジトリ $2=worktree
  git -C "$1" worktree list --porcelain 2>/dev/null \
    | awk -v w="worktree $2" '$0==w {on=1; next} /^worktree /{on=0} on && /^locked/ {found=1} END {exit !found}'
}

# 作業フォルダに撮った絵・動画（out/overnight/shots。Git 管理外）を、消す前に手元のリポジトリの同じ場所へ写す。
# PR に保存先として書いてあるのに、片付けで一緒に消えて朝に見られなかった（#2657・#2659）。写せなくても片付けは続ける。
keep_shots() { # $1=リポジトリ $2=worktree
  [ -d "$2/out/overnight/shots" ] || return 0
  mkdir -p "$1/out/overnight/shots" && cp -R "$2/out/overnight/shots/." "$1/out/overnight/shots/" || true
}

# 着手の前に、前回の中断で手元に残った worktree とブランチを片付ける。作業が残っていれば退避してから消す。
# 出力と返り値:
#   0  片付いた。退避したときだけ「退避ブランチ名」を出す
#   1  消さずに残した。理由を出す（呼び出し側は着手を見送る）
# 退避するのは、夜間エージェント自身のブランチ（$3）に載っている worktree だけ。別のブランチなら手作業なので触らない。
clear_local_leftovers() { # $1=リポジトリ $2=worktree $3=ブランチ $4=ログ
  local repo="$1" wt="$2" branch="$3" log="$4" cur why prev="" n
  if [ -e "$wt" ]; then
    if worktree_locked "$repo" "$wt"; then echo "使用中の印（worktree lock）がある: ${wt}"; return 1; fi
    if why="$(unsaved_work "$wt")"; then
      cur="$(git -C "$wt" symbolic-ref --quiet --short HEAD 2>/dev/null)"
      if [ "$cur" != "$branch" ]; then
        echo "別のブランチ（${cur:-なし}）の作業が残っている（${why}）: ${wt}"; return 1
      fi
      commit_leftovers "$wt" "$log" "[WIP] evacuate changes left by an interrupted run"
    fi
  fi
  # ブランチに、リモートのどこにも無いコミットがあれば退避する（worktree が先に消えていた場合も含む）
  if git -C "$repo" show-ref --verify --quiet "refs/heads/$branch"; then
    n="$(git -C "$repo" rev-list --count "refs/heads/$branch" --not --remotes 2>/dev/null || echo 1)"
    if [ "$n" -gt 0 ]; then
      prev="${branch}-prev-$(date +%Y%m%d%H%M%S)"
      # 壊れたコードでも残すための push なので、検査のフックは通さない
      if ! git -C "$repo" push --no-verify -q origin "refs/heads/$branch:refs/heads/$prev" >>"$log" 2>&1; then
        echo "前回の作業を退避できない（push に失敗・${n} コミット）: ${wt}"; return 1
      fi
    fi
  fi
  if [ -e "$wt" ]; then
    # 消す直前にもう一度見る（コミットに失敗して、変更が退避に入っていないことがある）
    if has_uncommitted "$wt"; then echo "未コミットの変更を退避できない: ${wt}"; return 1; fi
    keep_shots "$repo" "$wt" >>"$log" 2>&1
    git -C "$repo" worktree remove --force "$wt" >>"$log" 2>&1 || { echo "worktree を消せない: ${wt}"; return 1; }
  fi
  git -C "$repo" worktree prune >>"$log" 2>&1 || true
  git -C "$repo" branch -D "$branch" >>"$log" 2>&1 || true
  [ -n "$prev" ] && echo "$prev"
  return 0
}

# 未コミットの変更（生成物は除く）を1つのコミットにする。何も無ければ何もしない。返り値: 0=コミットした
commit_leftovers() { # $1=worktree $2=ログ $3=件名
  local wt="$1" log="$2"
  [ -d "$wt" ] || return 1
  has_uncommitted "$wt" || return 1
  git -C "$wt" add -A -- . ${EXCLUDES[@]+"${EXCLUDES[@]}"} >>"$log" 2>&1
  # 壊れた途中の状態でも残すためのコミットなので、検査のフックは通さない
  git -C "$wt" commit --no-verify -q -m "$(printf '%s\n\nCo-Authored-By: Claude <noreply@anthropic.com>' "$3")" >>"$log" 2>&1
}

# ── 差し戻しのやり直し ──

# レビューで差し戻された PR をやり直させるときに、最初の指示文の後ろへ付ける文（標準出力）
rework_instructions() { # $1=pr $2=branch $3=レビューの結果のファイル $4=いまの PR の説明のファイル
  cat <<REWORK
## やり直し（必読・ここから先が今回の仕事。上の手順の「PR を作る」までは済んでいる）

あなたの前のセッションが作った PR #$1（ブランチ \`$2\`・いまの作業フォルダ）が、レビューで差し戻された。やり直しは**この1回だけ**。

1. 下のレビューの指摘を1つずつコードで確かめ、正しいものを直す。重大度の高いものは必ず片付ける。当てはまらない指摘は直さず、理由を PR の説明に書く
2. 指摘に「実機確認が無い」があれば、上の手順どおりに画面テストか撮影を実際に行い、結果（クラス名と本数・撮ったレシピ）を PR の「## 実機確認」に書く
3. 直したら上の手順のテストを回し、**同じブランチへコミットして push する**。新しい PR は作らない・いまの PR を閉じない・--force を使わない
4. PR の説明を \`gh pr edit $1 --body-file <ファイル>\` で今の内容に合わせる（下の「いまの説明」を直して渡す。\`Fixes #番号\` の行は残す）
5. オーナーの判断が要ると分かったら、上の手順どおり issue に選択肢を書いて needs-human を付けて終わる

### レビューの結果

$(cat "$3" 2>/dev/null)

### いまの PR の説明

$(cat "$4" 2>/dev/null)
REWORK
}

# ── main の CI ──

# engine-ci の実行一覧（gh run list の JSON・新しい順）から、main が赤かを決める。
# 赤なら「実行の番号 試行回数」を出して 0、赤でなければ 1。
#   - 打ち切られた実行（cancelled）は飛ばし、最後に結果の出た実行を見る
#   - やり直している最中の実行（試行2回目以降で、まだ終わっていない）は赤とみなす。飛ばすと、赤を確かめている間だけ
#     1つ前の緑が最新に見える（issue #2916）
#   - 毎日の全 Heavy（schedule）が赤なら、その後に全 Heavy（schedule / workflow_dispatch）が緑になるまで赤とみなす。
#     push の実行は Heavy を省いて緑になることがあり、それで赤が隠れるため（issue #2710）
main_ci_red() { # 標準入力=JSON [{databaseId,status,conclusion,attempt,event}]
  local row
  row="$(jq -r '
    [ .[] | if .status != "completed" and (.attempt // 1) > 1 then .status = "completed" | .conclusion = "failure" else . end
          | select(.status=="completed" and (.conclusion=="success" or .conclusion=="failure"))
          | select(.event=="push" or .event=="schedule" or .event=="workflow_dispatch") ] as $done
    | ([ $done[] | select(.event!="push") ][0]) as $full
    | ($done[0]) as $last
    | (if $full != null and $full.conclusion=="failure" then $full
       elif $last != null and $last.conclusion=="failure" then $last else empty end)
    | "\(.databaseId) \(.attempt // 1)"')" || return 1
  [ -n "$row" ] || return 1
  echo "$row"
}

# ── PR の CI ──

# 赤い実行のログ（gh run view --log-failed）から、落ちたテストの名前と理由だけを抜き出す。
# 朝に「どの帯がどの値で外れたか」を issue で読めるようにするため（issue #2712）。スタックトレースと標準出力は捨てる。
ci_failed_tests() { # 標準入力=ログ
  awk -F'\t' '
    {
      line = $0
      if (NF >= 3) { line = $3; for (i = 4; i <= NF; i++) line = line "\t" $i }
      sub(/^[0-9][0-9TZ:.-]* /, "", line)
      if (!sub(/^\[xUnit\.net [0-9:.]+\] */, "", line)) { on = 0; next }
      if (line ~ / \[FAIL\]$/) {
        sub(/ \[FAIL\]$/, "", line); sub(/^KokoSim\.Engine\.Tests\./, "", line)
        print "- " line; on = 1; n = 0; next
      }
      if (line ~ /^(Stack Trace|Output):/) on = 0
      if (on && n < 8 && line != "") { print "    " line; n++ }
    }' | head -60
}

# PR の CI が赤のとき、赤いのが Heavy（統計回帰）だけなら、外れた検査を issue に書いて needs-human に戻す（issue #2712）。
# セッションは Heavy を回さないので、帯が外れたことに気づくのはここが最初になる。Heavy 以外も赤なら 1 を返す（agent-failed のまま）。
hold_on_heavy_red() { # $1=num $2=PR番号 $3=run $4=コメントの下書きを置くファイル
  local num="$1" pr="$2" run="$3" body="$4" jobs
  [ -n "$run" ] || return 1
  [ "$(gh run view "$run" --json jobs --jq '[.jobs[] | select(.conclusion=="failure") | .name] | length > 0 and all(startswith("heavy"))' 2>/dev/null)" = "true" ] || return 1
  jobs="$(gh run view "$run" --json jobs --jq '[.jobs[] | select(.conclusion=="failure") | .name] | join("、")' 2>/dev/null)"
  {
    echo "夜間エージェントです。実装は PR #${pr} にありますが、CI の統計回帰（Heavy）が赤なのでマージしていません。"
    echo
    echo "## 外れた検査"
    echo
    echo '```'
    gh run view "$run" --log-failed 2>/dev/null | ci_failed_tests
    echo '```'
    echo
    echo "- 落ちたジョブ: ${jobs}"
    echo "- CI: $(gh run view "$run" --json url --jq .url 2>/dev/null)"
    echo
    echo "## 決めてほしいこと"
    echo
    echo "1. 効きを弱めるか、ほかの係数で合わせて、今の範囲に収める"
    echo "2. 範囲（data/balance-targets.yaml など）のほうを動かす"
    echo "3. この直しをやめる"
    echo
    echo "どれにするかをここに書いて needs-human を外すと、次の夜に PR の変更を取り込んで続けます。"
  } > "$body"
  gh issue comment "$num" --body-file "$body" >/dev/null 2>&1 || return 1
  gh issue edit "$num" --add-label needs-human >/dev/null 2>&1 || true
  return 0
}

# 前回ランの残り（同名のリモートブランチ・その open PR）を退避ブランチへ移す。REPO ロック内で呼ぶ。
# 出力: 何も無ければ空。退避したら「<退避ブランチ>|<前回の PR 番号（無ければ空）>|<セッションへの指示文>」。失敗したら FAILED。
# 退避ブランチへの push が成功してから元を消す順なので、途中で落ちても作業は必ずどちらかに残る。
set_aside_previous_branch() { # $1=num $2=branch
  local num="$1" branch="$2" sha prev pr err
  sha="$(git -C "$REPO_DIR" ls-remote origin "refs/heads/$branch" 2>/dev/null | cut -f1)"
  [ -z "$sha" ] && return 0
  prev="${branch}-prev"
  if [ -n "$(git -C "$REPO_DIR" ls-remote origin "refs/heads/$prev" 2>/dev/null)" ]; then
    prev="${branch}-prev-$(date +%Y%m%d%H%M%S)"
  fi
  # 退避の push は検査のフックを通さない（コンパイルの通らない途中の作業ほど、ここで止まって失われる・issue #2708）
  # push にはコミットの実体が手元に要る。GitHub の画面だけで進めたブランチは手元に無いので、先に取る（issue #3003）
  if ! err="$(git -C "$REPO_DIR" fetch -q origin "refs/heads/$branch" 2>&1)" \
     || ! err="$(git -C "$REPO_DIR" push --no-verify -q origin "$sha:refs/heads/$prev" 2>&1)"; then
    echo "[set_aside] 退避できない: ${branch} から ${prev} へ: ${err}" >&2
    echo "FAILED"; return 0
  fi
  pr="$(owner_pr "$branch" open)"
  if [ -n "$pr" ]; then
    gh pr close "$pr" --comment "自動: 夜間エージェントが続きから着手するため閉じる。作業はブランチ \`${prev}\`（${sha}）に残した。" >/dev/null 2>&1 || true
  fi
  if ! git -C "$REPO_DIR" push --no-verify -q origin --delete "$branch" >/dev/null 2>&1; then
    echo "FAILED"; return 0
  fi
  local from="前回の作業"
  [ -n "$pr" ] && from="前回の PR #${pr}（閉じた）の作業"
  echo "$prev|$pr|${from}がブランチ \`$prev\` にある。まず \`git fetch origin $prev\` して差分と、下に付けた PR・issue のコメント（レビューの指摘・オーナーの判断）を読むこと。使える部分は取り込み（cherry-pick か merge）、指摘と判断を反映して続きから仕上げる。古い前提で不要になった部分は捨ててよい。"
}
