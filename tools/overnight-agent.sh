#!/usr/bin/env bash
# 夜間 Issue 自動消化エージェント（並列ワーカー版）
#
# open な issue を複数ワーカーで並列に解決する。1 issue = 1 プロセス（毎回まっさらなコンテキスト）。
# セッション（claude -p）の責務は「実装→テスト緑→WIPコミット→（UIなら）実機確認→push→PR作成」まで。
# **CI 待ち・rebase・マージはこのスクリプトのマージ係が行う**（内側セッションの
# 「CI待ちで消滅」「Monitor待ちで消滅」を構造的に根絶する）。
# **未コミットのまま消滅したセッションへの構造的保険（issue #433）**: 実機確認待ち（Play モード・
# スクショ完了待ち）は内側セッションが最も消滅しやすい区間で、テンプレは手順4でその前の WIP
# コミットを必須化したが、モデルの従順さに完全には依存できない。process_issue はセッション終了後、
# PR 未作成なら auto_wip_commit() で worktree の未コミット変更（DLL 等の生成物を除く）を
# 自動で [WIP] コミットしてから、下の退避ネット（#348）に渡す。
#
# 並列モデル:
#   - ISSUE_WORKERS 本のワーカーが issue を並列に実装する（既定 3）。
#   - area:unity の issue は 1 ワーカー（worker 0）に集約し直列化する（検証 Editor は 1 台・UI 衝突対策）。
#   - 手の空いたワーカーは、ほかの終わりを待たずに自分で一覧を取り直し、自分の担当の次の1件を取って続ける
#     （claim_next・issue #3408）。担当は変えない（2本以上なら worker 0 は unity だけ・残りは engine 系だけ。
#     相手側は取らない）。選ぶのと着手済みに記録するのは1つのロックの中。着手済み・ほかの割当は取らない。
#     取れないときは、ほかが作業中の間だけ REWATCH_INTERVAL 秒（既定600）ごとに見直す。全員が手空きで新着が無ければ終わる。
#     STOP・HALT・MAX_ISSUES では取り直さない。一覧の取得に失敗したら次の見直しでやり直す。
#   - engine 系はワーカー間に分散。衝突は「マージ直前の rebase＋再テスト」で機械検出し、
#     コンフリクト時は needs-human 送り（main は壊さない）。ただし試合結果の指紋（determinism-baseline.txt）
#     だけの衝突は main 側を採って続け、rebase 後のコードで作り直す（rebase_onto_main・issue #1255）。
#   - 試合の解決を変える engine の束を流す夜は ISSUE_WORKERS=2（Unity 1本＋engine 1本の直列）を推奨。
#     engine を並列にすると、指紋は自動で解けても帯（Heavy）が合成で外れうる。
#   - マージは専用のマージ係（run_merger・1つだけ）が行う。ワーカーは合格した PR を待ち列（LOG_DIR/mergeq）に
#     入れたらすぐ次の issue へ進む。以前はワーカーがロックを握ったまま CI を待ち、もう1本も着手・片付けで
#     止まって、一晩の作業時間の約3分の1が待ちだった（2026-12-23 の夜の実測）。
#   - 列に2件以上あれば、最大 BUNDLE_MAX 件を1つのブランチに重ね、再テストと CI を**まとめて1回**で済ませる
#     （merge_bundle）。main には1件＝1コミットのまま入る。1件ずつ CI を待つと、着手が速くなったぶん CI が混んで
#     （ふだん約20分が40〜87分）、合格した24件が列にたまった（2026-12-24 の夜の実測）。
#     赤なら半分に割って原因の件を絞る。重ねたときに衝突した件と、1件だけのときは、従来の道を通る
#     （merge_sequence: rebase→禁止物除去→ローカル再テスト→CI 待ち→squash マージ）。
#   - 夜間の個別 PR（issue/N-agent）の CI は Heavy を回さない（tools/ci-gate.sh）。まとめ PR で回す。
#     1件ずつマージするときは、マージ係が run-heavy ラベルを付けて回す。
#   - DLL（Assets/Plugins/KokoSim/KokoSim.Engine.dll）と Resources/KokoSimData の YAML 複製は Git 管理外の
#     生成物（issue #785）。各 worktree では post-checkout / post-rewrite フックと check-unity-compile.sh
#     が作る。万一ブランチに紛れ込んだらマージ工程で追跡から外す。
#   - main の直近 CI が failure なら以降のマージを停止（赤 main への積み増し防止）。
#   - PR ができたら、マージ工程の前に**別セッション（既定 Opus）がレビュー**する（review_pr）。
#     実装セッションと文脈を共有しない新しい claude -p が差分・issue・設計書を読み、
#     BLOCK なら PR に指摘をコメントし、同じ作業役の設定で1回だけやり直させて再レビューする。それでも BLOCK なら
#     needs-human（マージしない）。判定不能もマージしない。
#
# 読ませる文章と権限:
#   - issue・PR の文章は tools/owner-issue-text.py が**所有者の書いたものだけ**に絞ってプロンプトへ入れる。
#     セッションには gh issue view / gh pr view を禁じ、ほかの issue も同じ道具で読ませる。
#   - PR はブランチ名だけで探さず、所有者が作った・このリポジトリのブランチの PR に限る（owner_pr）。
#     マージはレビューした後に手元で積んだコミットに固定する（--match-head-commit）。
#   - レビュー役は Read / Grep / Glob だけ。コマンドは実行できず、設定ファイルの許可も読まない（--restricted）。
#
# レビューの設定:
#   OVERNIGHT_REVIEW_MODEL=claude-sonnet-5-5 bash tools/overnight-agent.sh  # レビュー担当のモデルを変える
#   REVIEW_TIMEOUT=1800 bash tools/overnight-agent.sh                        # レビュー1件の上限秒数
#   SKIP_REVIEW=1 bash tools/overnight-agent.sh                              # レビューを飛ばす（従来の動き）
#   SKIP_REWORK=1 bash tools/overnight-agent.sh                              # 差し戻しの後のやり直しをしない
#
# 最後に、検証用 Editor で main の EditMode テスト（画面側・CI では回らない）を全部1回回す（issue #2709）。
# 失敗があれば issue を立てる（同じ題の issue が開いていればコメントを足す）。STOP・kill で止めたときは回さない。
#   SKIP_EDITMODE=1 bash tools/overnight-agent.sh    # 回さない
#   EDITMODE_TIMEOUT=7200 bash tools/overnight-agent.sh  # 待つ上限の秒数
#
# 使い方:
#   bash tools/overnight-agent.sh                    # open issue を消化し尽くすまで並列処理
#   ISSUE_WORKERS=2 bash tools/overnight-agent.sh    # 並列数を変える（既定 3。1 で従来相当の直列）
#   MAX_ISSUES=5 bash tools/overnight-agent.sh        # 一晩の総着手件数上限
#   DRY_RUN=1 bash tools/overnight-agent.sh           # 処理予定とワーカー割当だけ表示
#   ISSUE_TIMEOUT=5400 bash tools/overnight-agent.sh  # 1件あたりの制限秒数（既定 5400）
#   FOREGROUND=1 bash tools/overnight-agent.sh         # 前面実行（デバッグ用）
#
# 既定ではターミナルから切り離して起動する（nohup）。進捗: tail -f out/overnight/current.log
# 止め方は2つ:
#   touch out/overnight/STOP                 # いまの issue を最後まで処理してから止まる（マージ待ちの分もマージする）
#   kill $(cat out/overnight/current.pid)    # すぐ止まる。ワーカーと実行中の claude も止め、以後はマージしない。
#                                            # 作業中だった分は worktree に残し、次のランが退避して続きから始める
# 前のランがまだ動いている間は起動しない（同じ worktree を2つのランが触らないように・issue #2707）。
# 朝の結果: out/overnight/<日時>/SUMMARY.md
set -u

export PATH="$HOME/.local/bin:/usr/local/share/dotnet:$PATH"

SELF_DIR="$(cd "$(dirname "$0")/.." && pwd)"
. "$SELF_DIR/tools/overnight-lib.sh"

# 前のランの本体かワーカーが残っていれば起動しない。見るのは人が起動した最初の1回だけ（下の再実行では見ない）
if [ -z "${OVERNIGHT_DETACHED:-}${OVERNIGHT_CAFFEINATED:-}${DRY_RUN:-}" ]; then
  alive="$(running_overnight_pids "$SELF_DIR/out/overnight")"
  if [ -n "$alive" ]; then
    echo "前の夜間エージェントがまだ動いています (PID ${alive})。起動しません。" >&2
    echo "  すぐ止める:  kill ${alive}" >&2
    echo "  いまの issue が終わったら止める:  touch out/overnight/STOP" >&2
    exit 1
  fi
fi

# ターミナルから切り離して再実行（閉じても SIGHUP で死なないように）
if [ -z "${OVERNIGHT_DETACHED:-}" ] && [ -z "${DRY_RUN:-}" ] && [ -z "${FOREGROUND:-}" ]; then
  mkdir -p "$SELF_DIR/out/overnight"
  RUNLOG="$SELF_DIR/out/overnight/current.log"
  : > "$RUNLOG"
  nohup env OVERNIGHT_DETACHED=1 bash "$0" "$@" < /dev/null > "$RUNLOG" 2>&1 &
  echo "$!" > "$SELF_DIR/out/overnight/current.pid"
  echo "夜間エージェント（並列版）をバックグラウンドで起動しました (PID $!)。"
  echo "このターミナルは閉じて大丈夫です。Mac は電源接続・蓋は開けたままで。"
  echo ""
  echo "  進捗を見る:  tail -f out/overnight/current.log"
  echo "  すぐ止める:  kill \$(cat out/overnight/current.pid)   （作業中の分は worktree に残る）"
  echo "  区切りで止める:  touch out/overnight/STOP   （いまの issue を終えてから止まる）"
  echo "  朝の結果:    out/overnight/<日時>/SUMMARY.md"
  exit 0
fi

# Mac をスリープさせない（caffeinate 配下で自動再実行。ディスプレイは消えてよい）
if [ -z "${OVERNIGHT_CAFFEINATED:-}" ] && [ -z "${DRY_RUN:-}" ] && command -v caffeinate >/dev/null; then
  exec caffeinate -is env OVERNIGHT_CAFFEINATED=1 "$0" "$@"
fi

REPO_DIR="$(cd "$(dirname "$0")/.." && pwd)"
# gh は「いまいるフォルダ」でリポジトリを判定する。リポジトリの外（~ 等）から起動すると
# issue 一覧が取れず「対象0件」で即終了するので、ここで必ずリポジトリへ移る。
cd "$REPO_DIR" || { echo "リポジトリへ移動できません: $REPO_DIR" >&2; exit 1; }
WT_ROOT="${REPO_DIR}-worktrees"
STAMP="$(date +%Y%m%d-%H%M%S)"
RUN_START="$(date +%s)"
LOG_DIR="$REPO_DIR/out/overnight/$STAMP"
PROMPT_TEMPLATE="$REPO_DIR/tools/overnight-prompt.template.md"
OWNER="trickaaaaaa"                                  # この人の issue・文章・PR だけを扱う（tools/owner-issue-text.py と同じ）
OWNER_TEXT="$REPO_DIR/tools/owner-issue-text.py"
VERIFY_DIR="${VERIFY_DIR:-${REPO_DIR}-verify}"       # 検証専用チェックアウト
DOTNET="${DOTNET:-/usr/local/share/dotnet/dotnet}"
# 生成物（DLL / Resources/KokoSimData 複製）の pathspec。Git 管理外（.gitignore 済み・issue #785）だが、
# `git add -f` 等で紛れ込んだ場合に備えて WIP 自動退避から除外し、マージ工程で追跡から外す。
GEN_FILES="Assets/Plugins/KokoSim/KokoSim.Engine.dll :(glob)Assets/Resources/KokoSimData/**/*.yaml Assets/Resources/KokoSimData/_index.txt"

CLAUDE_BIN="${CLAUDE_BIN:-$HOME/.local/bin/claude}"
MODEL="${OVERNIGHT_MODEL:-claude-sonnet-5-5}"          # 既定は Sonnet。model:opus ラベルで昇格
OPUS_MODEL="claude-opus-5-5"
FALLBACK_MODEL="${OVERNIGHT_FALLBACK:-claude-sonnet-5}"
ISSUE_TIMEOUT="${ISSUE_TIMEOUT:-5400}"               # 1件あたりのハード上限（Unity実機確認込みで90分）
STALL_TIMEOUT="${STALL_TIMEOUT:-1500}"               # セッションの transcript が無進捗なら kill（既定25分）
# transcript はツールの結果が返るまで更新されない。Heavy の前面実行（約9分＋ビルド）や
# ベースライン再生成の間も無進捗に見えるので、Bash ツールの上限（10分）を十分に超える値にする（issue #1255）。
MAX_ISSUES="${MAX_ISSUES:-0}"                        # 0 = 無制限
ISSUE_WORKERS="${ISSUE_WORKERS:-3}"                  # 並列ワーカー数
[ "$ISSUE_WORKERS" -lt 1 ] && ISSUE_WORKERS=1
# 別セッションによる PR レビュー（マージ前ゲート）。実装セッションと文脈を共有しない新しいセッションで読ませる。
REVIEW_PROMPT_TEMPLATE="$REPO_DIR/tools/overnight-review-prompt.template.md"
REVIEW_MODEL="${OVERNIGHT_REVIEW_MODEL:-$OPUS_MODEL}"     # レビュー担当は Opus
REVIEW_FALLBACK="${OVERNIGHT_REVIEW_FALLBACK:-claude-sonnet-5-5}"
REVIEW_TIMEOUT="${REVIEW_TIMEOUT:-1800}"             # レビュー1件あたりの上限（既定30分）
SKIP_REVIEW="${SKIP_REVIEW:-}"                        # 1 でレビュー工程を飛ばす（従来の動き）
SKIP_REWORK="${SKIP_REWORK:-}"                        # 1 で差し戻しの後のやり直し（1回だけ）をしない

command -v gh >/dev/null || { echo "gh が見つかりません" >&2; exit 1; }
[ -x "$CLAUDE_BIN" ] || { echo "claude CLI が見つかりません: $CLAUDE_BIN" >&2; exit 1; }
[ -f "$OWNER_TEXT" ] || { echo "所有者の文章を取り出す道具がありません: $OWNER_TEXT" >&2; exit 1; }
[ -f "$PROMPT_TEMPLATE" ] || { echo "プロンプトテンプレートがありません: $PROMPT_TEMPLATE" >&2; exit 1; }
[ -n "$SKIP_REVIEW" ] || [ -f "$REVIEW_PROMPT_TEMPLATE" ] || { echo "レビュー用テンプレートがありません: $REVIEW_PROMPT_TEMPLATE" >&2; exit 1; }
[ -x "$DOTNET" ] || { echo "dotnet が見つかりません: $DOTNET" >&2; exit 1; }

# 処理対象: needs-human / agent-failed を除く、所有者本人の open issue。
# post-1.0（1.0リリース後に回す）も拾う（2026-11-18 オーナー決定「全部夜間で回す」。ship-blocker が
# 尽きるのを待つと永遠に始まらないため）。ただし並びの最後＝必須の件を先に片付けてから着手する。
# バランスを揺らす件を並列で回すと互いの帯を壊し合うので、post-1.0 を流す夜は ISSUE_WORKERS=1 を推奨。
# 出力は "番号\tタイトル\tISUNITY"（ISUNITY=1 なら area:unity 付き）。
# 並びは ship-blocker（1.0までに必須）→ bug → その他 → post-1.0、同じ段の中は番号昇順。
# 取得上限は十分大きく取る。gh は新しい順に切るので、上限を超えると**古い ship-blocker から**漏れる
# （2026-11-21: 上限100・open 120件で #1080・#1205〜#1218 が対象から消えていた。issue #1255）。
fetch_issues() {
  gh issue list --state open --limit 1000 --author "$OWNER" --json number,title,labels --jq '
    [ .[] | select( ( [.labels[].name] | (index("needs-human") or index("agent-failed")) ) | not ) ]
    | sort_by( ([.labels[].name]) as $l
        | (if ($l | index("ship-blocker")) then 0 elif ($l | index("post-1.0")) then 3
           elif ($l | index("bug")) then 1 else 2 end),
          .number )
    | .[] | "\(.number)\t\(.title)\t\(if ([.labels[].name] | index("area:unity")) then 1 else 0 end)"'
}

# このブランチの PR 番号（無ければ空）。ブランチ名だけで照合すると、同じ名前のブランチを持つ fork の PR を
# 拾いうるので、所有者が作った・このリポジトリのブランチの PR に限る。
owner_pr() { # $1=branch $2=open|merged|all
  gh pr list --head "$1" --state "${2:-open}" --limit 20 --json number,author,isCrossRepository --jq \
    "[.[] | select(.author.login == \"$OWNER\" and (.isCrossRepository | not))][0].number // empty" 2>/dev/null
}

if [ -n "${DRY_RUN:-}" ]; then
  issues="$(fetch_issues)"
  if [ -z "$issues" ]; then echo "処理対象の issue がありません。"; exit 0; fi
  echo "並列ワーカー数: $ISSUE_WORKERS"
  echo ""
  assign_issues "$issues" "$ISSUE_WORKERS" | awk -F'\t' '{printf "  [worker %s] #%s  %s\n", $1, $2, $3}'
  exit 0
fi

mkdir -p "$LOG_DIR" "$WT_ROOT"
PID_FILE="$REPO_DIR/out/overnight/current.pid"          # 本体
WORKERS_FILE="$REPO_DIR/out/overnight/current.workers"  # ワーカー（二重起動の確認に使う）
echo "$$" > "$PID_FILE"; : > "$WORKERS_FILE"
SUMMARY="$LOG_DIR/SUMMARY.md"
SYS_NOTES="$LOG_DIR/summary-sys.md"
: > "$SYS_NOTES"
PROCESSED="$LOG_DIR/processed.txt"; : > "$PROCESSED"
COUNTER="$LOG_DIR/counter.txt"; echo 0 > "$COUNTER"
HALT="$LOG_DIR/HALT"
# STOP は、置いたときに動いているランだけに効く。前のランが読まずに終わった分はここで消す（issue #2918）
if [ -f "$REPO_DIR/out/overnight/STOP" ]; then
  rm -f "$REPO_DIR/out/overnight/STOP"; echo "前のランで置かれたまま残っていた STOP を消した。"
fi
REPO_LOCK="$LOG_DIR/.repolock"      # REPO_DIR の .git を触る操作のロック（テストや CI を待つ間は握らない）
CTR_LOCK="$LOG_DIR/.ctrlock"        # カウンタ/processed 追記用の軽量ロック

# ワーカー用: 自分の summary ファイルへ追記（NOTE_TARGET は各ワーカーが設定）
NOTE_TARGET="$SYS_NOTES"
note() { echo "$1" | tee -a "$NOTE_TARGET"; }

# 一晩の総着手件数を +1 して現在値を返す（ロック付き）。処理済み番号も記録する。
bump_and_mark() { # $1=issue番号
  lock "$CTR_LOCK"
  echo "$1" >> "$PROCESSED"
  local c; c="$(cat "$COUNTER")"; c=$((c+1)); echo "$c" > "$COUNTER"
  unlock "$CTR_LOCK"
  echo "$c"
}
count_now() { cat "$COUNTER"; }

# main の直近 CI（完了済み）が failure なら真。赤 main への積み増しを止める。
# ただし初回の赤は落ちたジョブだけ1回再実行して確かめる（2026-11-10: 時間計測の
# Trace_OverheadDoesNotBlowUp が1本だけ落ちて夜間ランが54分で HALT した。再実行で緑）。
# その計測テストは issue #2031 で Category=Perf に移し、perf.yml（別 workflow）が毎日1回回す＝この
# engine-ci の判定には入らない。再実行の仕組みは、ほかのゆらぎで落ちたときのためにそのまま残す。
# 再実行は最大 CI_RERUN_WAIT 秒待つ。2回目も赤なら本物の赤として真を返す。
CI_RERUN_WAIT="${CI_RERUN_WAIT:-1500}"
# 実行の一覧を取れない間は「赤でない」と決めず、取り直す。MAIN_CI_FETCH_WAIT 秒たっても取れなければ、
# 赤と同じく真を返してマージを止める（issue #3083）。止めた理由は MAIN_CI_WHY に入れる。
MAIN_CI_FETCH_WAIT="${MAIN_CI_FETCH_WAIT:-1800}"
main_ci_failing() {
  local row id attempt runs tried=0
  MAIN_CI_WHY="main の直近 CI が赤"
  until runs="$(gh run list --branch main --workflow engine-ci --limit 60 \
        --json databaseId,status,conclusion,attempt,event 2>/dev/null)"; do
    if [ "$tried" -ge "$MAIN_CI_FETCH_WAIT" ]; then
      MAIN_CI_WHY="main の CI の結果を取得できない（${MAIN_CI_FETCH_WAIT}秒待った）"; return 0
    fi
    sleep "$PR_CI_POLL"; tried=$((tried+PR_CI_POLL))
  done
  # どの実行を見るかは main_ci_red（tools/overnight-lib.sh）が決める: 打ち切られた実行は飛ばす・
  # 毎日の全 Heavy の赤は、全 Heavy が緑になるまで赤のまま（issue #1255・#2710）
  row="$(printf '%s' "$runs" | main_ci_red)" || return 1
  id="${row%% *}"; attempt="${row#* }"
  if [ "${attempt:-1}" -le 1 ] && gh run rerun "$id" --failed >/dev/null 2>&1; then
    echo "main CI が赤（run ${id}）。落ちたジョブを1回だけ再実行して確かめる…"
    local waited=0 st
    sleep 30; waited=30
    while [ "$waited" -lt "$CI_RERUN_WAIT" ]; do
      st="$(gh run view "$id" --json status,conclusion --jq '"\(.status) \(.conclusion)"' 2>/dev/null)"
      case "$st" in
        "completed success") echo "再実行で緑（フレーク）。続行"; return 1 ;;
        completed*) return 0 ;;
      esac
      sleep 60; waited=$((waited+60))
    done
    return 0  # 待ち切れなければ安全側（赤扱い）
  fi
  return 0
}

# PR の CI（engine-ci・Heavy シャード）を、push した rebase 後のコミットについて待つ（issue #2383）。
# 手元で Heavy を回さない代わりのマージ条件。fast も heavy も緑で、heavy が実際に走ったときだけ 0 を返す
# （gate の判定が手元とずれて heavy を省いていたら、緑でも「統計回帰を見ていない」ので通さない）。
# 理由（成功以外）は標準出力の最後の行に出す。 返り値: 0=緑 / 1=赤 / 2=判定できない（起動しない・時間切れ等）
PR_CI_APPEAR_WAIT="${PR_CI_APPEAR_WAIT:-300}"   # push から CI の実行が現れるまで
FAST_TEST_WAIT="${FAST_TEST_WAIT:-3600}"        # マージ前の再テストで、ほかのワーカーのテストが空くのを待つ
PR_CI_WAIT="${PR_CI_WAIT:-3600}"                # CI が終わるまで（実測は約17〜20分）
PR_CI_POLL="${PR_CI_POLL:-30}"
wait_pr_ci() { # $1=コミット
  local sha="$1" waited=0 row id="" st heavy
  while :; do
    # 同じコミットの実行が複数あれば新しいもの。gh が失敗した回は何も分からないので、次の回まで待つ。
    # 「起動しない」と決めるのは、取得できて実行が無く、それまでに一度も見つけていないときだけ（issue #2915）
    if row="$(gh run list --workflow engine-ci --commit "$sha" --event pull_request --limit 1 \
          --json databaseId,status,conclusion --jq '.[0] | select(. != null) | "\(.databaseId) \(.status) \(.conclusion)"' 2>/dev/null)" && [ -z "$row" ] && [ -z "$id" ]; then
      [ "$waited" -lt "$PR_CI_APPEAR_WAIT" ] || { echo "CI が起動しない（${PR_CI_APPEAR_WAIT}秒待った）"; return 2; }
    fi
    if [ -n "$row" ]; then
      id="${row%% *}"; st="${row#* }"
      case "$st" in
        "completed success")
          # 件数を取れなかった回は決めずに、次の回でもう一度見る
          if heavy="$(gh run view "$id" --json jobs --jq '[.jobs[] | select((.name | startswith("heavy")) and .conclusion=="success")] | length' 2>/dev/null)"; then
            [ "${heavy:-0}" -gt 0 ] && return 0
            echo "CI は緑だが Heavy が走っていない（run ${id}）"; return 2
          fi ;;
        "completed failure") echo "CI が赤（run ${id}）"; return 1 ;;
        completed*) echo "CI が最後まで走っていない（run ${id}: ${st#completed }）"; return 2 ;;
      esac
    fi
    [ "$waited" -lt "$PR_CI_WAIT" ] || { echo "CI が ${PR_CI_WAIT}秒で終わらない（run ${id:-を取得できない}）"; return 2; }
    sleep "$PR_CI_POLL"; waited=$((waited+PR_CI_POLL))
  done
}

# Unity 側の CI（unity-ci: 使っている字がフォントに全部あるか・生成物の混入）が赤なら真。理由を標準出力に出す。
# 手元の再テストには無い検査なので、見ないと赤のまま main に入る（2026-12-24 の夜、フォントに無い字の入った
# PR #2902 がマージ待ちまで進んでいた）。起動しない・終わらないときは止めない（赤と分かったものだけ止める）。
UNITY_CI_WAIT="${UNITY_CI_WAIT:-1800}"
unity_ci_red() { # $1=コミット $2=変えたファイルの一覧
  local waited=0 row seen=""
  # unity-ci.yml の起動条件（paths）と同じ
  printf '%s\n' "$2" | grep -qE '^(Assets/|Packages/|ProjectSettings/|engine/KokoSim\.Engine/|data/|tools/(sync-engine-dll\.sh|check-font-coverage\.py)$)' || return 1
  while [ "$waited" -lt "$UNITY_CI_WAIT" ]; do
    # gh が失敗した回と、一度見つけた後に空が返った回は、待ち続ける（wait_pr_ci と同じ・issue #2915）
    if row="$(gh run list --workflow unity-ci --commit "$1" --event pull_request --limit 1 \
          --json databaseId,status,conclusion --jq '.[0] | select(. != null) | "\(.databaseId) \(.status) \(.conclusion)"' 2>/dev/null)" && [ -z "$row" ] && [ -z "$seen" ]; then
      [ "$waited" -lt "$PR_CI_APPEAR_WAIT" ] || return 1
    fi
    [ -n "$row" ] && seen=1
    case "$row" in
      *"completed failure") echo "Unity 側の CI が赤（run ${row%% *}）"; return 0 ;;
      *" completed "*) return 1 ;;
    esac
    sleep "$PR_CI_POLL"; waited=$((waited+PR_CI_POLL))
  done
  return 1
}

# ── 試合結果の指紋（determinism-baseline.txt）の衝突を機械で解く（issue #1255） ──
# 試合の解決を変える PR はみな指紋を作り直すので、2本続けてマージすると必ず rebase で衝突する
# （CLAUDE.md「手で直さない。片側を採って rebase を終え、作り直してコミット」）。以前は needs-human に
# 送っていたため、engine の束を夜に流すと2本目以降が全部止まっていた。
# 衝突が指紋だけなら main 側を採って rebase を続け、後で merge_sequence が作り直す。
# 返り値: 0=rebase 完了 / 1=指紋以外の衝突（呼び出し側で abort）
BASELINE_PATH="engine/KokoSim.Engine.Tests/Match/Game/determinism-baseline.txt"
rebase_onto_main() { # $1=wt $2=log
  local wt="$1" log="$2" conf guard=0
  git -C "$wt" rebase refs/remotes/origin/main >>"$log" 2>&1 && return 0
  while [ "$guard" -lt 50 ]; do
    guard=$((guard+1))
    conf="$(git -C "$wt" diff --name-only --diff-filter=U 2>/dev/null)"
    if [ -n "$conf" ]; then
      [ "$conf" = "$BASELINE_PATH" ] || return 1
      echo "[merge] 指紋の衝突だけ → main 側を採って続行" >>"$log"
      git -C "$wt" checkout --ours -- "$BASELINE_PATH" >>"$log" 2>&1 || return 1
      git -C "$wt" add -- "$BASELINE_PATH" >>"$log" 2>&1 || return 1
    fi
    GIT_EDITOR=true git -C "$wt" rebase --continue >>"$log" 2>&1 && return 0
    # 指紋だけのコミットは main 側を採ると空になる → 落として続ける
    if [ -z "$(git -C "$wt" diff --name-only --diff-filter=U 2>/dev/null)" ] \
       && [ -z "$(git -C "$wt" status --porcelain --untracked-files=no 2>/dev/null)" ]; then
      git -C "$wt" rebase --skip >>"$log" 2>&1 && return 0
    fi
    [ -d "$(git -C "$wt" rev-parse --git-path rebase-merge 2>/dev/null)" ] \
      || [ -d "$(git -C "$wt" rev-parse --git-path rebase-apply 2>/dev/null)" ] || return 1
  done
  return 1
}

# ── マージ工程: rebase→禁止物除去→ガード→ローカル再テスト→CI 待ち→squash マージ ──
# 呼ぶのはマージ係（run_merger）だけ＝同時に2つ走らない。REPO ロックは REPO_DIR の .git を触る間だけ取る
# （テストや CI を待つ間に握っていると、ワーカーの着手と片付けまで止まる）。
# 返り値ではなく note で結果を残す。呼び出しは PR が存在するときのみ。
merge_sequence() { # $1=num $2=title $3=wt $4=branch $5=log
  local num="$1" title="$2" wt="$3" branch="$4" log="$5"
  # 以降の PR 操作はこの番号で行う（ブランチ名で渡すと、同名ブランチの別の PR に当たりうる）
  local prnum; prnum="$(owner_pr "$branch" open)"
  if [ -z "$prnum" ]; then
    note "- 🔴 #$num $title — マージ対象の PR が見つからない（ブランチ ${branch}）"
    return
  fi

  # 赤 main への積み増し防止
  if main_ci_failing; then
    touch "$HALT"
    note "- 🛑 #$num ${MAIN_CI_WHY}。以降のマージを停止（朝に main を点検し復旧を）"
    return
  fi

  local fetched=1
  lock "$REPO_LOCK"
  git -C "$REPO_DIR" fetch origin +refs/heads/main:refs/remotes/origin/main -q 2>/dev/null || fetched=0
  unlock "$REPO_LOCK"
  if [ "$fetched" = 0 ]; then
    note "- 🔴 #$num $title — origin/main 取得に失敗（マージ見送り）"
    return
  fi

  # コミットし忘れた新しいファイルがあると、下の検査がそれを拾って緑になり、コンパイルできないコミットが main に
  # 入る（issue #2917）。[WIP] コミットにして（finish_issue が PR のブランチへ push する）人に戻す。
  local forgot
  forgot="$(forgotten_files "$wt")"
  if [ -n "$forgot" ]; then
    commit_leftovers "$wt" "$log" "[WIP] files left uncommitted by the session" || true
    gh issue edit "$num" --add-label needs-human >/dev/null 2>&1 || true
    gh pr comment "$prnum" --body "自動: コミットされていない新しいファイルが作業フォルダに残っていたため、マージを止めました。要るものか確かめてください（[WIP] コミットにして、このブランチへ足します）。

$(printf '%s\n' "$forgot" | sed 's/^/- /')" >/dev/null 2>&1 || true
    note "- 🟡 #$num $title — コミットし忘れたファイルがある→needs-human（マージ見送り）: $(printf '%s\n' "$forgot" | head -5 | tr '\n' ' ')（計 $(printf '%s\n' "$forgot" | wc -l | tr -d ' ') 件）"
    return
  fi

  # rebase 前に未コミットの変更を捨てる（issue #416）。セッションが未コミットの変更を
  # 残していると、dirty tree のままだと rebase が
  # 「unstaged changes」で拒否され、下の分岐が本物のコンフリクトと誤判定して PR を
  # クローズしてしまう（2026-08-03 の夜間ランで #396/#397 が誤クローズされた実害）。
  # セッションの成果は push 済みコミットが全てなので、ここで捨ててよい。
  git -C "$wt" reset --hard -q HEAD >/dev/null 2>&1 || true

  # この PR が指紋を作り直していたか（rebase で main 側を採ると差分から消えるので、rebase の前に見る）
  local touched_baseline=0
  git -C "$wt" diff --name-only 'refs/remotes/origin/main...HEAD' 2>/dev/null | grep -qx "$BASELINE_PATH" && touched_baseline=1

  # 最新 main の上へ rebase（cut 後に他 PR が landed していても巻き戻しを混ぜない）
  if ! rebase_onto_main "$wt" "$log"; then
    git -C "$wt" rebase --abort >/dev/null 2>&1 || true
    gh pr close "$prnum" --comment "自動: 最新 main へ rebase 時にコンフリクト。手動確認のため保留します。" >/dev/null 2>&1 || true
    gh issue edit "$num" --add-label needs-human >/dev/null 2>&1 || true
    note "- 🟡 #$num $title — rebase コンフリクト→needs-human（他 PR と同一箇所を編集した可能性）"
    return
  fi

  # 指紋を作り直していた PR は、rebase 後のコードで作り直す（main 側の指紋と合成した結果を凍結し直す）。
  # 指紋を触っていない PR は作り直さない＝意図せず試合結果を変えていれば下の非Heavy 再テストで赤になる。
  if [ "$touched_baseline" = 1 ]; then
    if ! ( cd "$wt" && DOTNET="$DOTNET" bash tools/regen-determinism-baseline.sh ) >>"$log" 2>&1; then
      gh issue edit "$num" --add-label agent-failed >/dev/null 2>&1 || true
      note "- 🔴 #$num $title — rebase 後の指紋の作り直しに失敗→agent-failed（ログ: ${log}）"
      return
    fi
    if [ -n "$(git -C "$wt" status --porcelain -- "$BASELINE_PATH" 2>/dev/null)" ]; then
      git -C "$wt" add -- "$BASELINE_PATH" >>"$log" 2>&1
      git -C "$wt" commit -q -m "Regenerate determinism baseline after rebase onto main" >>"$log" 2>&1 || true
      echo "[merge] rebase 後に指紋を作り直してコミット" >>"$log"
    fi
  fi

  # 生成物（DLL / Resources/KokoSimData 複製）は Git 管理外（issue #785）。紛れ込んでいたら追跡から外す
  # （作業ツリーのファイルは残す＝Unity 検査で使う）。
  if [ -n "$(git -C "$wt" ls-files -- $GEN_FILES 2>/dev/null)" ]; then
    # --ignore-unmatch が無いと、3つのうち1つでも該当が無い時点で何も外さずに失敗する（issue #2713）
    git -C "$wt" rm -r -q --cached --ignore-unmatch -- $GEN_FILES >/dev/null 2>&1 || true
    git -C "$wt" commit -q -m "chore: untrack generated engine DLL / YAML copies (#785)" >/dev/null 2>&1 || true
    # 外せていなければマージしない
    if [ -n "$(git -C "$wt" ls-files -- $GEN_FILES 2>/dev/null)" ]; then
      gh issue edit "$num" --add-label needs-human >/dev/null 2>&1 || true
      note "- 🟡 #$num $title — 生成物（DLL / YAML 複製）を追跡から外せない→needs-human（マージ見送り）"
      return
    fi
  fi

  # 禁止物ガード: フォントバイナリ / 静的フォント資産 / CI 定義の改変はマージしない
  local fonts wf bad
  fonts="$(git -C "$wt" ls-files 'Assets/Fonts/*.ttc' 'Assets/Fonts/*.ttf' 'Assets/Fonts/*.otf' 'Assets/UI/KokoSimFont.asset' 2>/dev/null | grep -v '^$' || true)"
  wf="$(git -C "$wt" diff --name-only 'refs/remotes/origin/main...HEAD' 2>/dev/null | grep -E '^\.github/workflows/' || true)"
  bad="$(printf '%s\n%s\n' "$fonts" "$wf" | grep -v '^$' || true)"
  if [ -n "$bad" ]; then
    local badline; badline="$(printf '%s' "$bad" | tr '\n' ' ')"
    gh pr close "$prnum" --comment "自動ガード: 禁止物（フォント同梱 / CI 定義改変）を検出し自動クローズ。最新 main から切り直して再実装を。" >/dev/null 2>&1 || true
    gh issue edit "$num" --add-label needs-human >/dev/null 2>&1 || true
    note "- 🛡 #$num 禁止物混入を検出→PR クローズ＋needs-human（${badline}）"
    return
  fi

  # rebase 後のブランチを更新（pre-push フックの Unity 検査は check-unity-compile.sh が
  # このブランチの engine/ から DLL を作り直してから走る＝旧 DLL での誤検知は起きない。issue #432/#785）
  if ! git -C "$wt" push --force-with-lease -q origin "$branch" >>"$log" 2>&1; then
    note "- 🔴 #$num $title — rebase 後の push に失敗（マージ見送り。ログ: ${log}）"
    return
  fi

  # ローカル再テスト（CI と同じ発火条件＝engine/data/global.json を触ったときだけ）。
  # 手元で回すのは非Heavy だけ。Heavy が要る変更は、下で PR の CI の緑を待つ（issue #2383）。
  local ci_paths
  ci_paths="$(git -C "$wt" diff --name-only 'refs/remotes/origin/main...HEAD' 2>/dev/null | grep -E '^(engine/|data/|global\.json$)' || true)"
  if [ -n "$ci_paths" ]; then
    local fast_rc
    TEST_ROOT="$wt" TEST_LOCK_WAIT="$FAST_TEST_WAIT" DOTNET="$DOTNET" bash "$REPO_DIR/tools/run-fast-tests.sh" >>"$log" 2>&1; fast_rc=$?
    if [ "$fast_rc" = 75 ]; then
      gh issue edit "$num" --add-label needs-human >/dev/null 2>&1 || true
      note "- 🟡 #$num $title — ほかのテストが ${FAST_TEST_WAIT}秒空かず再テストできない→needs-human（マージ見送り）"
      return
    elif [ "$fast_rc" != 0 ]; then
      gh issue edit "$num" --add-label agent-failed >/dev/null 2>&1 || true
      note "- 🔴 #$num $title — rebase 後の non-Heavy 再テストが赤→agent-failed（ログ: ${log}）"
      return
    fi
    # Heavy は帯が動きうる変更のときだけ（判定は tools/needs-heavy.sh＝試合結果の指紋・データ・
    # 指紋で測っていない engine を見る）。CI も同じ判定で Heavy を省く（issue #1867）ので、省いた分の
    # 取りこぼしは main の毎日1回の全 Heavy（03:00 JST）が拾う。それが赤なら上の「main の直近 CI が赤」
    # ガードで以降のマージが止まる（次に全 Heavy＝schedule / workflow_dispatch が緑になるまで）。
    local heavy_why
    if heavy_why="$(bash "$REPO_DIR/tools/needs-heavy.sh" refs/remotes/origin/main "$wt")"; then
      # 手元では回さない（issue #2383: ワーカーどうしで Heavy が重なり、過負荷で時間切れ・誤検知が起きた）。
      # 上で push した rebase 後のコミットの CI（Heavy シャード）を待つ。
      local ci_why ci_rc
      echo "[merge] ${heavy_why} → PR の CI を待つ" >>"$log"
      # 夜間の個別 PR の CI は、run-heavy ラベルが無いと Heavy を省く（tools/ci-gate.sh）。ラベルを付けてから
      # 空のコミットを push して、ラベルの付いた状態の CI を新しいコミットで走らせる（同じコミットのままだと、
      # Heavy を省いて緑になった前の実行と見分けられない）。squash マージなので main には残らない。
      if ! gh pr edit "$prnum" --add-label run-heavy >>"$log" 2>&1 \
         || ! git -C "$wt" commit -q --no-verify --allow-empty -m "Run the statistical tests before merging" >>"$log" 2>&1 \
         || ! git -C "$wt" push --no-verify -q origin "$branch" >>"$log" 2>&1; then
        gh issue edit "$num" --add-label needs-human >/dev/null 2>&1 || true
        note "- 🟡 #$num $title — Heavy の CI を起こせない→needs-human（マージ見送り。ログ: ${log}）"
        return
      fi
      ci_why="$(wait_pr_ci "$(git -C "$wt" rev-parse HEAD)")"; ci_rc=$?
      if [ "$ci_rc" = 1 ] && hold_on_heavy_red "$num" "$prnum" "$(printf '%s' "$ci_why" | sed -n 's/.*run \([0-9][0-9]*\).*/\1/p')" "$LOG_DIR/issue-$num-heavy.md"; then
        note "- 🟡 #$num $title — PR #${prnum} は CI の Heavy が赤→needs-human（外れた検査は issue のコメント）"
        return
      elif [ "$ci_rc" = 1 ]; then
        gh issue edit "$num" --add-label agent-failed >/dev/null 2>&1 || true
        note "- 🔴 #$num $title — rebase 後の ${ci_why}→agent-failed"
        return
      elif [ "$ci_rc" != 0 ]; then
        gh issue edit "$num" --add-label needs-human >/dev/null 2>&1 || true
        note "- 🟡 #$num $title — ${ci_why}→needs-human（マージ見送り）"
        return
      fi
    else
      echo "[merge] Heavy 省略: ${heavy_why}" >>"$log"
    fi
  fi

  # Assets/ の C# を触ったら Unity コンパイル検査（issue #349）。
  # ci.yml の発火条件は engine/ data/ global.json だけで Assets/ は入っていないため、
  # Assets だけを触る PR は CI もローカルテストも走らない。加えて内側セッションの
  # Unity 実機確認はブリッジ不応答時にスキップ可なので、無検査でマージされてしまう。
  # 実際に PR #344 が using 漏れ（CS0103）のまま入り Unity が丸ごと落ちた。
  # check-unity-compile.sh は Editor を起動せず約10秒で Assets 全体をコンパイルする。
  # 終了コード 2（雛形 csproj が無い＝検査不能）も止めて needs-human にする（理由は下の分岐）。
  local unity_paths
  # engine の public API を変えるだけの PR も Assets を壊しうる（DLL 経由。issue #1232）ので、engine 本体の .cs も対象
  unity_paths="$(git -C "$wt" diff --name-only 'refs/remotes/origin/main...HEAD' 2>/dev/null | grep -E '^(Assets/.*|engine/KokoSim\.Engine/.*)\.cs$' || true)"
  if [ -n "$unity_paths" ]; then
    local ucheck urc
    ucheck="$(TEMPLATE_DIR="$REPO_DIR" DOTNET="$DOTNET" bash "$REPO_DIR/tools/check-unity-compile.sh" "$wt" 2>&1)"
    urc=$?
    printf '%s\n' "$ucheck" >>"$log"
    if [ "$urc" = "1" ]; then
      gh issue edit "$num" --add-label agent-failed >/dev/null 2>&1 || true
      local firsterr; firsterr="$(printf '%s\n' "$ucheck" | grep -m1 'error CS' | sed 's/^ *//')"
      gh pr comment "$prnum" --body "自動ガード: Unity（Assets/）のコンパイルが通りません。マージを止めました。

\`\`\`
${ucheck}
\`\`\`

再現: \`bash tools/check-unity-compile.sh\`（Editor 不要・約10秒）" >/dev/null 2>&1 || true
      note "- 🔴 #$num $title — Unity コンパイル検査が赤→agent-failed（${firsterr}）"
      return
    elif [ "$urc" = "2" ]; then
      # 検査不能（雛形 csproj 不在）は**マージを止める**（issue #349）。
      # 以前は「環境要因で夜が全滅するのを避ける」ため続行していたが、それだと Assets を触る PR が
      # 黙って無検査で main に入る＝この issue で塞ぎたかった穴がそのまま残る。雛形は検証用 Editor が
      # 一度開いていれば必ずあるので、無いこと自体が環境の異常＝人が見るべき状態。
      gh issue edit "$num" --add-label needs-human >/dev/null 2>&1 || true
      gh pr comment "$prnum" --body "自動ガード: Unity（Assets/）のコンパイル検査を実行できませんでした（雛形 csproj 不在）。マージを止めました。

Assets/ を触る変更を無検査で main へ入れないための停止です。検証用 Unity で一度プロジェクトを開くと
Assembly-CSharp.csproj が生成され、\`bash tools/check-unity-compile.sh\` が通るようになります。" >/dev/null 2>&1 || true
      note "- 🟡 #$num $title — Unity コンパイル検査が実行不能（雛形 csproj 不在）→needs-human"
      return
    fi
  fi

  local unity_why
  if unity_why="$(unity_ci_red "$(git -C "$wt" rev-parse HEAD)" "$(git -C "$wt" diff --name-only 'refs/remotes/origin/main...HEAD' 2>/dev/null)")"; then
    gh issue edit "$num" --add-label agent-failed >/dev/null 2>&1 || true
    note "- 🔴 #$num $title — ${unity_why}→agent-failed（PR #${prnum}）"
    return
  fi

  # マージ（main 未保護なので即マージ。Fixes 行で issue クローズ）。
  # gh の終了コードは信用しない: マージ成功後に --delete-branch だけ失敗すると非ゼロになり
  # 「マージ成功なのに🔴」と誤報するため、PR の実状態(MERGED)で判定する。
  # PR 番号はこの工程の頭で open のものを取ってある（--state all だと、同じ issue の前の夜にマージ済みの
  # 同名ブランチ PR を拾い、今夜のマージが失敗しても「マージ済み」と誤報しうる）。
  # マージするのは、いま手元で検査を通したコミットだけ（その後に push されたものは入れない）。
  # push の直後は PR の先頭がまだ古いことがあるので、開いたままなら少し待ってやり直す。
  local try
  lock "$REPO_LOCK"   # --delete-branch が手元のブランチも消そうとする
  for try in 1 2 3; do
    gh pr merge "$prnum" --squash --delete-branch --match-head-commit "$(git -C "$wt" rev-parse HEAD)" >>"$log" 2>&1
    [ "$(gh pr view "$prnum" --json state --jq .state 2>/dev/null)" = "OPEN" ] || break
    sleep 10
  done
  unlock "$REPO_LOCK"
  if [ -n "$prnum" ] && [ "$(gh pr view "$prnum" --json state --jq .state 2>/dev/null)" = "MERGED" ]; then
    note "- ✅ #$num $title — マージ済み（PR #${prnum}）"
    git push origin --delete "$branch" >/dev/null 2>&1 || true   # 消し残ったリモートブランチの掃除
  else
    note "- 🔴 #$num $title — squash マージに失敗（ログ: ${log}・朝に確認を）"
  fi
}

# ── 別セッションによる PR レビュー（マージ前ゲート） ──
# 実装セッションと文脈を共有しない新しい claude -p に差分・issue・設計書を読ませ、最終行の
# 「VERDICT: PASS / BLOCK」で判定する。レビュー担当は**読むだけ**: 使える道具は Read / Grep / Glob だけで、
# コマンドを実行する道具を渡さない。--restricted で利用者・プロジェクトの設定（許可の一覧）も読ませない
# （以前は --allowedTools で絞っていたが、許可は設定ファイルの分と足し算になるので絞りきれなかった）。
# 差分と issue・PR の文章はこのスクリプトがファイルにして渡す（所有者の書いたものだけ）。
# 結果のコメント投稿とラベル付けもこのスクリプトが行う。
# 返り値: 0=PASS（マージ工程へ）/ 1=BLOCK / 2=レビュー不能（判定行が無い・タイムアウト等）。
# 1 と 2 はどちらもマージしない（人が見ていない変更を判定なしで入れないため）。
# ロック外で走る＝ワーカー間で並列にレビューできる。
review_pr() { # $1=num $2=pr $3=wt $4=log
  local num="$1" pr="$2" wt="$3" log="$4"
  local rlog="${log%.log}-review.log" out="${log%.log}-review.md" ctx="${log%.log}-review-input" prompt
  mkdir -p "$ctx"
  # 差分は手元のブランチから取る＝マージ工程が rebase して入れるのと同じコミット
  if ! python3 "$OWNER_TEXT" "$num" > "$ctx/issue.md" 2>"$rlog" \
     || ! python3 "$OWNER_TEXT" "$pr" > "$ctx/pr.md" 2>>"$rlog" \
     || ! git -C "$wt" diff 'refs/remotes/origin/main...HEAD' > "$ctx/diff.patch" 2>>"$rlog" \
     || [ ! -s "$ctx/diff.patch" ]; then
    gh pr comment "$pr" --body "自動: 夜間レビューに渡す材料（issue・PR の文章か差分）を用意できませんでした。人が差分を見てからマージしてください。" >/dev/null 2>&1 || true
    return 2
  fi
  git -C "$wt" log --stat --format='%h %s' 'refs/remotes/origin/main..HEAD' > "$ctx/commits.txt" 2>/dev/null || true
  prompt="$(sed -e "s/__ISSUE__/${num}/g" -e "s/__PR__/${pr}/g" -e "s#__CONTEXT_DIR__#${ctx}#g" "$REVIEW_PROMPT_TEMPLATE")"

  ( cd "$wt" && in_own_group "$CLAUDE_BIN" -p "$prompt" \
      --model "$REVIEW_MODEL" --fallback-model "$REVIEW_FALLBACK" \
      --restricted --tools "Read,Grep,Glob" --strict-mcp-config --permission-mode dontAsk \
      --add-dir "$ctx" ) < /dev/null > "$out" 2>> "$rlog" &
  local pid=$! watchdog
  ( sleep "$REVIEW_TIMEOUT"; stop_session "$pid" ) & watchdog=$!
  wait "$pid" 2>/dev/null
  stop_helper "$watchdog"
  stop_group "$pid"

  # 判定は「最後の空でない行」だけを見る（本文中に VERDICT の文字列が出ても拾わない）。
  # 手本どおり ``` で囲んで返すと最後の行が ``` になるので、バッククォートと **・CR を先に消してから
  # 空行を除く（以前は空行を除いてから消していたので、最後が空文字になり判定不能＝needs-human。issue #1255）。
  local verdict
  verdict="$(tr -d '\r`*' < "$out" 2>/dev/null | sed 's/^[[:space:]]*//;s/[[:space:]]*$//' | grep -v '^$' | tail -1)"
  case "$verdict" in
    "VERDICT: PASS")  gh pr comment "$pr" --body-file "$out" >/dev/null 2>&1 || true; return 0 ;;
    "VERDICT: BLOCK") gh pr comment "$pr" --body-file "$out" >/dev/null 2>&1 || true; return 1 ;;
  esac
  gh pr comment "$pr" --body "自動: 夜間レビューが判定を出せませんでした（タイムアウトまたは出力形式の崩れ）。人が差分を見てからマージしてください。
ログ: \`${rlog}\` / \`${out}\`" >/dev/null 2>&1 || true
  return 2
}

# 未コミットの変更を退避直前に自動で WIP コミットする（issue #433）。実機確認待ち（Play モード・
# スクショ完了待ち）は内側セッションが最も消滅しやすい区間で、そこで未コミットのまま消えると
# 退避ネット（#348・下の「未 push の作業を失わないための退避」）はコミット済みしか救えず
# worktree ごと全損する（実例: #393、45分の実装が跡形もなく消えた）。gen_files（DLL /
# Resources/KokoSimData 複製）は対象から除外する（.gitignore 済みだが、念のため明示的に外す。
# ここで巻き込むと退避 PR に生成物が混ざる）。PR が既にある場合は呼ばない
# （merge_sequence が別途 reset --hard するため）。
auto_wip_commit() { # $1=wt $2=log $3=num
  local wt="$1" log="$2" num="$3"
  if commit_leftovers "$wt" "$log" "[WIP] auto-evacuate uncommitted changes at session end"; then
    note "- 💾 #$num 未コミットの変更を自動 WIP コミットした（下の退避へ）"
  fi
}

# 作業役の claude を1回動かして、終わるまで待つ（上限の秒数・無進捗の監視・残った子の掃除つき）。
# 結果は SESSION_TIMED_OUT / SESSION_STALLED に入れる。最初の実装と、差し戻しの後のやり直しで使う。
SESSION_TIMED_OUT=0; SESSION_STALLED=0
run_session() { # $1=num $2=wt $3=prompt $4=model $5=fallback $6=log
  local num="$1" wt="$2" prompt="$3" model="$4" fb="$5" log="$6"
  # exec で claude をサブシェルに置き換える＝$pid が「殻」ではなく claude 本体を指すようにする。
  # これをしないと kill "$pid" は殻だけ殺し、claude が孤児(PPID=1)として生き残って API 枠を握り続ける。
  ( cd "$wt" && in_own_group "$CLAUDE_BIN" -p "$prompt" \
      --model "$model" --fallback-model "$fb" \
      --dangerously-skip-permissions \
      --disallowedTools "Bash(gh issue view *)" "Bash(gh pr view *)" ) < /dev/null > "$log" 2>&1 &
  local pid=$! watchdog stallmon timed_out=0
  # kill は本体＋その子(node 等)の両方に送る（取り逃し防止）
  # 時間切れの印はファイルで残す（見張りが止める作業中かどうかを kill -0 で見ると、止め終わる前に判定が走って 0 になる）
  local timeout_flag="$LOG_DIR/timedout-$num"
  rm -f "$timeout_flag"
  ( sleep "$ISSUE_TIMEOUT"; touch "$timeout_flag"; stop_session "$pid" ) & watchdog=$!

  # stall 監視: セッションの transcript(JSONL)が STALL_TIMEOUT 無進捗ならハングとみなし kill する。
  # ハードな 90 分タイムアウトより遥かに早く抜けて次の issue へ進める（ハング API 待ちの救済）。
  # transcript は ~/.claude/projects/<worktree パスの / と . を - に置換した名前>/ に置かれる。
  local tdir="$HOME/.claude/projects/$(echo "$wt" | sed 's#[/.]#-#g')"
  local stall_flag="$LOG_DIR/stalled-$num"
  rm -f "$stall_flag"
  (
    while kill -0 "$pid" 2>/dev/null; do
      sleep 60
      jf="$(ls -t "$tdir"/*.jsonl 2>/dev/null | head -1)"
      [ -z "$jf" ] && continue          # まだ transcript が無い（起動直後）→ 監視継続
      age=$(( $(date +%s) - $(stat -f %m "$jf" 2>/dev/null || echo 0) ))
      if [ "$age" -ge "$STALL_TIMEOUT" ]; then
        touch "$stall_flag"
        stop_session "$pid"
        break
      fi
    done
  ) & stallmon=$!

  wait "$pid" 2>/dev/null
  # 子を先に止めると claude が自分で正常終了することがある＝wait の成否でなく印で決める
  [ -f "$timeout_flag" ] && timed_out=1
  stop_helper "$watchdog"
  stop_helper "$stallmon"
  stop_group "$pid"    # claude が残した子孫（裏のテスト・node 等）の最終掃除。専用のグループで起動してあるのでグループごと止める
  SESSION_TIMED_OUT="$timed_out"; SESSION_STALLED=0; [ -f "$stall_flag" ] && SESSION_STALLED=1
  return 0
}

# レビューで差し戻された PR を、同じ作業場所・同じブランチで1回だけやり直させて、もう一度レビューする
# （オーナー決定 2026-12-24）。返り値は review_pr と同じ（0=PASS / 1=BLOCK / 2=判定不能）。やり直しが進まなければ 1。
# 1回きり＝2度目も差し戻しなら朝に人が見る。SKIP_REWORK=1 で従来どおり差し戻したまま朝へ回す。
rework_once() { # $1=num $2=pr $3=wt $4=branch $5=log $6=model $7=fallback $8=最初の指示文
  local num="$1" pr="$2" wt="$3" branch="$4" log="$5" model="$6" fb="$7" prompt="$8"
  local review="${log%.log}-review.md" rlog="${log%.log}-rework.log" labels before after
  before="$(git -C "$wt" rev-parse HEAD 2>/dev/null) $(gh pr view "$pr" --json body --jq .body 2>/dev/null)"
  prompt="${prompt}

$(rework_instructions "$pr" "$branch" "$review" "${log%.log}-review-input/pr.md")"
  : > "$rlog"
  run_session "$num" "$wt" "$prompt" "$model" "$fb" "$rlog"
  labels="$(gh issue view "$num" --json labels --jq '[.labels[].name] | join(",")' 2>/dev/null)"
  case ",$labels," in *,needs-human,*|*,agent-failed,*) return 1 ;; esac
  [ "$(owner_pr "$branch" open)" = "$pr" ] || return 1   # PR を閉じた・別の PR を作った
  # push し忘れたコミットを失わない（レビューとマージは手元のコミットを見る）
  git -C "$wt" push --no-verify -q origin "HEAD:refs/heads/$branch" >>"$rlog" 2>&1 || true
  # コードも PR の説明も変わっていなければ、もう一度レビューしても同じ
  after="$(git -C "$wt" rev-parse HEAD 2>/dev/null) $(gh pr view "$pr" --json body --jq .body 2>/dev/null)"
  [ "$after" != "$before" ] || return 1
  review_pr "$num" "$pr" "$wt" "$rlog"
}

# ── 1 issue の処理（ワーカー内から呼ばれる。並列で複数走る） ──
process_issue() { # $1=num $2=title
  local num="$1" title="$2"

  # 途中停止 / 上限チェック
  if [ -f "$REPO_DIR/out/overnight/STOP" ] || [ -f "$HALT" ]; then return; fi
  if [ "$MAX_ISSUES" -gt 0 ] && [ "$(count_now)" -ge "$MAX_ISSUES" ]; then return; fi

  local c; c="$(bump_and_mark "$num")"
  if [ "$MAX_ISSUES" -gt 0 ] && [ "$c" -gt "$MAX_ISSUES" ]; then return; fi

  local branch="issue/${num}-agent" log

  # モデル選択
  local issue_model="$MODEL"
  if gh issue view "$num" --json labels --jq '[.labels[].name] | join(",")' 2>/dev/null | grep -q "model:opus"; then
    issue_model="$OPUS_MODEL"
  fi
  local fb="$FALLBACK_MODEL"
  [ "$fb" = "$issue_model" ] && fb="$OPUS_MODEL"

  echo "=== [$c] issue #$num: $title (model: ${issue_model}) ==="

  # 所有者の書いた本文・コメントだけを取り出す。取れなければ着手しない（セッションに自分で読ませない）。
  local issue_text
  if ! issue_text="$(python3 "$OWNER_TEXT" "$num" 2>&1)"; then
    note "- 🔴 #$num $title — issue の文章を取得できなかった（着手せずスキップ）: $(echo "$issue_text" | tail -1)"
    return
  fi

  # 前回ランの作業が同じブランチ名で残っていたら、退避名へ移して続きから取り組ませる。
  # ここまで来た issue は needs-human が外れている＝オーナーが判断を返した／差し戻しを解いた後なので、
  # 以前のように「open PR があるからスキップ」すると判断待ちが解けた issue を毎回取りこぼす。
  # 作業は消さない（退避ブランチに残す）。新しいセッションは main から切った同名ブランチで始め、
  # 退避ブランチを取り込んで続ける＝push が non-fast-forward で弾かれない（--force は禁止のまま）。
  local wt="$WT_ROOT/issue-$num" base_sha
  log="$LOG_DIR/issue-$num.log"; : > "$log"
  local resume_note="" left_prev
  lock "$REPO_LOCK"
  # 先に手元の残り（前回のランが途中で切れた worktree・push していないブランチ）を片付ける。作業が残っていれば
  # 退避ブランチへ push してから消し、退避できない・別のブランチの手作業なら消さずに見送る（issue #2708）
  if ! left_prev="$(clear_local_leftovers "$REPO_DIR" "$wt" "$branch" "$log")"; then
    unlock "$REPO_LOCK"
    note "- 🔴 #$num $title — 手元に残っている作業を片付けられないため着手しない: ${left_prev}"
    return
  fi
  resume_note="$(set_aside_previous_branch "$num" "$branch")"
  unlock "$REPO_LOCK"
  if [ "$resume_note" = "FAILED" ]; then
    note "- 🔴 #$num $title — 前回のブランチを退避できなかった（作業を失わないためスキップ）"
    return
  fi
  [ -n "$resume_note" ] && note "- ♻️ #$num 前回の作業を退避して続きから着手（${resume_note%%|*}）"
  if [ -n "$left_prev" ]; then
    note "- ♻️ #$num 前回の中断で手元に残っていた作業を退避した（${left_prev}）"
    local left_text="前回の中断で手元に残っていた作業がブランチ \`$left_prev\` にある（途中の状態・コンパイルが通らないことがある）。\`git fetch origin $left_prev\` して差分を読み、使える部分を取り込んで続きから仕上げる。"
    if [ -n "$resume_note" ]; then resume_note="${resume_note} ${left_text}"; else resume_note="$left_prev||${left_text}"; fi
  fi

  # worktree を最新 main の正確な tip から切る（ref 操作は REPO ロックで直列化）
  lock "$REPO_LOCK"
  if ! git -C "$REPO_DIR" fetch origin +refs/heads/main:refs/remotes/origin/main -q 2>/dev/null; then
    unlock "$REPO_LOCK"
    note "- 🔴 #$num $title — origin/main の取得に失敗（古い main で切らないためスキップ）"
    return
  fi
  base_sha="$(git -C "$REPO_DIR" rev-parse refs/remotes/origin/main)"
  if ! git -C "$REPO_DIR" worktree add -q "$wt" -b "$branch" "$base_sha" 2>/dev/null; then
    unlock "$REPO_LOCK"
    note "- 🔴 #$num $title — worktree 作成に失敗"
    return
  fi
  unlock "$REPO_LOCK"

  CUR_NUM="$num"; CUR_WT="$wt"; CUR_LOG="$log"   # 止められたときに、どの作業を残したかを書く（on_worker_stop）

  # ── セッション実行（ロック外＝並列。PR 作成で終了。CI待ち/マージはしない設計） ──
  local prompt t_start
  prompt="$(sed -e "s/__ISSUE__/$num/g" -e "s#__VERIFY_DIR__#${VERIFY_DIR}#g" "$PROMPT_TEMPLATE")

## Issue の本文とコメント（所有者の書いたものだけ。取得時に絞ってある）

${issue_text}"
  if [ -n "$resume_note" ]; then
    local rest="${resume_note#*|}" prev_pr prev_text=""
    prev_pr="${rest%%|*}"
    [ -n "$prev_pr" ] && prev_text="$(python3 "$OWNER_TEXT" "$prev_pr" 2>/dev/null)"
    prompt="${prompt}

## 前回の作業（必読）
${rest#*|}

${prev_text}"
  fi
  t_start="$(date +%s)"

  run_session "$num" "$wt" "$prompt" "$issue_model" "$fb" "$log"
  local timed_out="$SESSION_TIMED_OUT" stalled="$SESSION_STALLED"

  local t_end dur; t_end="$(date +%s)"
  dur="$(( (t_end - t_start) / 60 ))分$(( (t_end - t_start) % 60 ))秒"

  # セッション結果の逆引き
  local state labels pr
  state="$(gh issue view "$num" --json state --jq .state 2>/dev/null)"
  labels="$(gh issue view "$num" --json labels --jq '[.labels[].name] | join(",")' 2>/dev/null)"
  pr="$(owner_pr "$branch" open)"

  # PR 未作成のまま終了 → 残った未コミット変更を退避直前に自動 WIP コミット（issue #433）。
  # PR がある場合は merge_sequence が別途 reset --hard するのでここでは触らない。
  [ -z "$pr" ] && auto_wip_commit "$wt" "$log" "$num"

  if echo "$labels" | grep -q needs-human; then
    note "- 🟡 #$num $title — ユーザー判断待ち（issue のコメント参照）[${dur}]"
  elif echo "$labels" | grep -q agent-failed; then
    note "- 🔴 #$num $title — 実装失敗（${log}）[${dur}]"
  elif [ "$state" = "CLOSED" ]; then
    note "- ✅ #$num $title — 既にクローズ済み [${dur}]"
  elif [ -n "$pr" ]; then
    # PR ができている → マージ工程（ロック内で直列）
    # 別セッションのレビューを通ったものだけマージ工程へ（A案: BLOCK なら朝に人が見る）
    local rc=0
    if [ -z "$SKIP_REVIEW" ]; then
      review_pr "$num" "$pr" "$wt" "$log"; rc=$?
      if [ "$rc" = 1 ] && [ -z "$SKIP_REWORK" ]; then
        note "- 🔁 #$num $title — PR #${pr} はレビューで差し戻し。1回だけやり直させる [${dur}]"
        rework_once "$num" "$pr" "$wt" "$branch" "$log" "$issue_model" "$fb" "$prompt"; rc=$?
        t_end="$(date +%s)"; dur="$(( (t_end - t_start) / 60 ))分$(( (t_end - t_start) % 60 ))秒"
      fi
    fi
    if [ "$rc" = 0 ]; then
      if queue_merge "$num" "$title" "$wt" "$branch" "$log"; then
        # ここから先（マージと後片付け）はマージ係の仕事。この worktree にはもう触らない
        note "- ⏩ #$num $title — PR #${pr} 作成・レビュー通過。マージ待ちへ [${dur}]"
        CUR_NUM=""; CUR_WT=""
        return
      fi
      touch "$HALT"
      note "- 🛑 #$num $title — PR #${pr} はレビューを通ったが、マージ係が動いていないためマージできない。以後は着手しない [${dur}]"
    elif [ "$rc" = 1 ]; then
      gh issue edit "$num" --add-label needs-human >/dev/null 2>&1 || true
      gh issue comment "$num" --body "自動: PR #${pr} は夜間レビューで差し戻しになりました（指摘は PR のコメント参照）。マージしていません。" >/dev/null 2>&1 || true
      note "- 🔍 #$num $title — PR #${pr} はレビューで差し戻し→needs-human（指摘は PR コメント）[${dur}]"
    else
      gh issue edit "$num" --add-label needs-human >/dev/null 2>&1 || true
      note "- 🟡 #$num $title — PR #${pr} のレビューが判定を出せず→マージせず needs-human（${log%.log}-review.log）[${dur}]"
    fi
  elif [ "$stalled" = 1 ]; then
    note "- 🔴 #$num $title — stall 検知で kill（transcript が ${STALL_TIMEOUT}秒 無進捗＝ハング。${log}）[${dur}]"
  elif [ "$timed_out" = 1 ]; then
    note "- 🔴 #$num $title — タイムアウト（${ISSUE_TIMEOUT}秒。${log}）[${dur}]"
  elif [ -d "$wt" ] && [ -n "$(git -C "$wt" log --oneline refs/remotes/origin/main..HEAD 2>/dev/null)" ]; then
    note "- 🔴 #$num $title — 未完了（作業は下の退避で残す。${log}）[${dur}]"
  else
    note "- 🔴 #$num $title — 未完了（変更なし。${log}）[${dur}]"
  fi

  local why="PR 作成前に終了"
  [ -n "$pr" ] && why="PR はあるがマージしていない"
  if echo "$labels" | grep -q needs-human; then why="判断待ち（needs-human）"
  elif echo "$labels" | grep -q agent-failed; then why="実装失敗（agent-failed）"
  elif [ "$stalled" = 1 ]; then why="stall 検知で kill"
  elif [ "$timed_out" = 1 ]; then why="タイムアウト"
  fi
  finish_issue "$num" "$title" "$wt" "$branch" "$log" "$why"
}

# ── 1 issue の後片付け（マージに回さなかった分はワーカー、回した分はマージ係が呼ぶ） ──
finish_issue() { # $1=num $2=title $3=wt $4=branch $5=log $6=作業が残っていたときに書く理由
  local num="$1" title="$2" wt="$3" branch="$4" log="$5" why="$6"

  # ── 未 push の作業を失わないための退避（issue #348） ──
  # この後の branch -D は**結果に関係なく無条件で走る**。以前は退避処理が最後の else 分岐の
  # 中にしか無かったため、needs-human / agent-failed / stall / timeout で終わった場合は
  # ローカルにコミットがあっても消えていた（#318 は実装完成・全緑のまま消滅し、
  # git fsck の dangling commit から救出した）。分岐の外へ出して常に通す。
  # マージ済みなら origin/main..HEAD が空になるのでこの条件で自然に除外される。
  # squash マージ済みでもブランチのコミットは origin/main..HEAD に残るので、PR の実状態で除外する。
  # ただし「同じブランチ名のマージ済み PR がある」だけで除外してはいけない。同じ issue を別の夜に
  # 続けると同名ブランチ（issue/N-agent）を使い回すため、前の夜にマージした PR が見えてしまい、
  # 今夜の作業が退避されずに消えた（実例: #1789。前夜の測定 PR #1800 がマージ済みだったため、
  # タイムアウト時の WIP コミットが push されず worktree ごと消え、git fsck から救出した）。
  # マージされた PR の先頭が今の HEAD を含む（HEAD がその祖先）ときだけ「マージ済み」とみなす。
  # 判定できない（オブジェクトが手元に無い等）ときは退避する側に倒す。
  # まとめ PR で入った件は、自分の PR がマージ済みにならない（閉じる）ので、呼び出し側が BUNDLE_LANDED=1 で伝える。
  local merged_heads already_merged="${BUNDLE_LANDED:-0}" h head_sha
  head_sha="$(git -C "$wt" rev-parse HEAD 2>/dev/null)"
  merged_heads="$(gh pr list --head "$branch" --state merged --limit 20 --json headRefOid,author,isCrossRepository \
    --jq ".[] | select(.author.login == \"$OWNER\" and (.isCrossRepository | not)) | .headRefOid" 2>/dev/null)"
  for h in $merged_heads; do
    if [ -n "$head_sha" ] && { [ "$h" = "$head_sha" ] || git -C "$wt" merge-base --is-ancestor "$head_sha" "$h" 2>/dev/null; }; then
      already_merged=1; break
    fi
  done
  if [ "$already_merged" = 0 ] && [ -d "$wt" ] && [ -n "$(git -C "$wt" log --oneline refs/remotes/origin/main..HEAD 2>/dev/null)" ]; then
    lock "$REPO_LOCK"
    # 既に open の PR がある（マージ工程で弾かれた等）ならブランチを push し直すだけでよい。
    # 閉じた・マージ済みの PR（前の夜の同名ブランチ）へ push しても PR には載らず、
    # 「保全した」と報告しながら誰も見ない場所に置くだけになるので open に限る。
    local existing; existing="$(owner_pr "$branch" open)"
    if [ -n "$existing" ]; then
      git -C "$wt" push --no-verify origin "$branch" >>"$log" 2>&1 \
        && note "- 💾 #$num 作業は PR #${existing} に push 済みで保全（理由: ${why}）" \
        || note "- 🔴 #$num $title — 既存 PR #${existing} への push に失敗（${log}）"
    elif git -C "$wt" push --no-verify -u origin "$branch" >>"$log" 2>&1; then
      ( cd "$wt" && gh pr create --draft --head "$branch" \
          --title "[退避] ${title}" \
          --body "夜間エージェントの作業を自動退避した draft PR（理由: ${why}）。

このブランチはローカルの後片付けで削除されるため、失わないよう push している。
issue のコメント・PR の差分を見て、続行するか捨てるか判断を。続行するなら ready 化を。

Refs #${num}" >/dev/null 2>&1 ) \
        && note "- 💾 #$num 未 push の作業を draft PR に退避した（理由: ${why}・朝に検証を）"
    else
      note "- 🔴 #$num $title — 退避 push に失敗（${log}）"
    fi
    unlock "$REPO_LOCK"
  fi

  # 後片付け（worktree とローカルブランチ。リモートはマージ側に委ねる）。
  # 退避の push が失敗した等で、どこにも残っていない作業があるなら消さずに場所を書く（issue #2708）。
  # 次のランが clear_local_leftovers で退避し直す。
  lock "$REPO_LOCK"
  local why_left
  if [ "$already_merged" = 0 ] && why_left="$(unsaved_work "$wt")"; then
    note "- 📂 #$num $title — ${why_left}が残っているので worktree を消していない: ${wt}"
  else
    keep_shots "$REPO_DIR" "$wt" 2>/dev/null
    git -C "$REPO_DIR" worktree remove --force "$wt" 2>/dev/null || true
    git -C "$REPO_DIR" branch -D "$branch" >/dev/null 2>&1 || true
  fi
  unlock "$REPO_LOCK"
  CUR_NUM=""; CUR_WT=""
}

# ── マージ係: 待ち列の PR を、入った順にまとめてマージする ──
# 列は MERGE_Q の「<時刻>-<issue番号>」というファイル（1行に1項目: 番号・題・worktree・ブランチ・ログ）。
# ワーカーが全部終わると本体が END を置く。END が見えて列が空なら抜ける。
MERGE_Q="$LOG_DIR/mergeq"
MERGE_POLL="${MERGE_POLL:-5}"
MERGER_PID=""
queue_merge() { # $1=num $2=title $3=wt $4=branch $5=log   返り値: 0=列に入れた
  [ -n "$MERGER_PID" ] && kill -0 "$MERGER_PID" 2>/dev/null || return 1
  # 書きかけを読まれないように、別名で書いてから名前を変える
  printf '%s\n' "$1" "$2" "$3" "$4" "$5" > "$MERGE_Q/.new-$1" \
    && mv "$MERGE_Q/.new-$1" "$MERGE_Q/$(date +%s)-$1"
}
read_queued() { # $1=列のファイル → Q_NUM Q_TITLE Q_WT Q_BRANCH Q_LOG
  { IFS= read -r Q_NUM; IFS= read -r Q_TITLE; IFS= read -r Q_WT; IFS= read -r Q_BRANCH; IFS= read -r Q_LOG; } < "$1"
}
# 片付いた件を列から外す（記録として mergeq-done に残す）
take_off_queue() { # $1=列のファイル名
  mkdir -p "$LOG_DIR/mergeq-done" && mv "$MERGE_Q/$1" "$LOG_DIR/mergeq-done/$1"
}
# 1件をマージする（まとめない道）
merge_one() { # $1=列のファイル名
  [ -f "$HALT" ] && return 0   # 止めた後は列に残す（note_unmerged が書き残す・issue #2916）
  read_queued "$MERGE_Q/$1"
  CUR_QUEUED="$MERGE_Q/$1"; CUR_NUM="$Q_NUM"; CUR_WT="$Q_WT"; CUR_LOG="$Q_LOG"
  merge_sequence "$Q_NUM" "$Q_TITLE" "$Q_WT" "$Q_BRANCH" "$Q_LOG"
  finish_issue "$Q_NUM" "$Q_TITLE" "$Q_WT" "$Q_BRANCH" "$Q_LOG" "マージできなかった"
  take_off_queue "$1"; CUR_QUEUED=""
}
# 渡された件を全部片付ける。2件以上ならまとめて試し、赤なら半分に割る
merge_files() { # $@=列のファイル名
  local f n=0 half first="" second=""
  [ "$#" -gt 0 ] || return 0
  if [ "$#" -eq 1 ]; then merge_one "$1"; return 0; fi
  merge_bundle "$@"
  case $? in
    0) set -- $BUNDLE_OUT ;;            # 入った。残りは衝突した件だけ
    1) for f in $BUNDLE_IN; do n=$((n+1)); done
       half=$(( (n + 1) / 2 )); n=0
       for f in $BUNDLE_IN; do
         n=$((n+1)); if [ "$n" -le "$half" ]; then first="$first $f"; else second="$second $f"; fi
       done
       set -- $BUNDLE_OUT               # 再帰で BUNDLE_* が書き換わる前に取っておく
       merge_files $first
       merge_files $second ;;
    3) set -- $BUNDLE_OUT
       for f in $BUNDLE_IN; do hold_bundled "$f"; done ;;
    *) ;;                               # まとめられない。全部1件ずつ
  esac
  for f in "$@"; do merge_one "$f"; done
}
run_merger() {
  self_pid
  trap on_worker_stop TERM INT HUP
  NOTE_TARGET="$LOG_DIR/summary-merge.md"
  local files ended
  while :; do
    ended=0; [ -f "$MERGE_Q/END" ] && ended=1   # 列より先に見る（逆だと、見た後に入った最後の1件を残して抜ける）
    files="$(ls "$MERGE_Q" 2>/dev/null | grep '^[0-9]' | head -"$BUNDLE_MAX")"
    [ -f "$HALT" ] && files=""   # 止めた後はマージしない。処理中のワーカーが列に入れられるよう、END までは残る
    if [ -z "$files" ]; then
      [ "$ended" = 1 ] && return
      sleep "$MERGE_POLL"; continue
    fi
    merge_files $files
  done
}

# ── まとめてマージする ──
# 待っている PR を最新 main の上に1件＝1コミットで重ね、再テスト・Unity コンパイル検査・CI を1回で済ませて、
# rebase マージで main に入れる。元の PR は閉じる（コミットの題に PR 番号と issue 番号が残る）。
# 途中で止められても、元の PR・ブランチ・worktree・列のファイルには入れ終わるまで触らない＝作業は減らない。
BUNDLE_MAX="${BUNDLE_MAX:-8}"            # 一度に重ねる上限。多いほど CI は減るが、赤のときの割り直しが増える
BUNDLE_CI_WAIT="${BUNDLE_CI_WAIT:-5400}" # まとめ PR の CI を待つ上限（混んだ夜は1回87分かかった）
MERGE_RETRY_WAIT="${MERGE_RETRY_WAIT:-10}"
BUNDLE_WT="$WT_ROOT/night-bundle-$(basename "$LOG_DIR")"
BUNDLE_SEQ=0; BUNDLE_BASE=""; BUNDLE_IN=""; BUNDLE_OUT=""; BUNDLE_REGEN=0; BUNDLE_PR=""; BUNDLE_BRANCH=""; BUNDLE_LANDED=0

# 列の1件を、まとめ用の worktree に1コミットで重ねる。 返り値: 0=重ねた / 1=この件は1件ずつの道へ
add_to_bundle() { # $1=列のファイル名 $2=ログ
  local log="$2" sha pr title conf msg="$LOG_DIR/bundle-msg.txt" files word
  read_queued "$MERGE_Q/$1"
  pr="$(owner_pr "$Q_BRANCH" open)"; [ -n "$pr" ] || return 1
  sha="$(git -C "$Q_WT" rev-parse HEAD 2>/dev/null)"; [ -n "$sha" ] || return 1
  [ -z "$(forgotten_files "$Q_WT")" ] || return 1   # コミットし忘れは、1件ずつの道が退避して人に戻す（issue #2917）
  files="$(git -C "$BUNDLE_WT" diff --name-only "$BUNDLE_BASE...$sha" 2>/dev/null)"
  # 禁止物（フォント・CI の定義・生成物）は1件ずつの道のガードに任せる
  printf '%s\n' "$files" | grep -qE '^(\.github/workflows/|Assets/Fonts/.*\.(ttc|ttf|otf)$|Assets/UI/KokoSimFont\.asset$|Assets/Plugins/KokoSim/KokoSim\.Engine\.dll$|Assets/Resources/KokoSimData/(.*\.yaml|_index\.txt)$)' && return 1
  # フックは切る（重ねるたびに DLL を作り直さない。検査の前に check-unity-compile.sh が作る）
  if ! git -C "$BUNDLE_WT" -c core.hooksPath=/dev/null merge --squash "$sha" >>"$log" 2>&1; then
    conf="$(git -C "$BUNDLE_WT" diff --name-only --diff-filter=U 2>/dev/null)"
    # 指紋だけの衝突は、重ねた後のコードで作り直すので片側を採る（rebase_onto_main と同じ扱い）
    if [ "$conf" != "$BASELINE_PATH" ] || ! git -C "$BUNDLE_WT" checkout --ours -- "$BASELINE_PATH" >>"$log" 2>&1 \
       || ! git -C "$BUNDLE_WT" add -- "$BASELINE_PATH" >>"$log" 2>&1; then
      echo "[bundle] #$Q_NUM は衝突（$(printf '%s' "$conf" | tr '\n' ' ')）→ 後で1件ずつ" >>"$log"
      git -C "$BUNDLE_WT" reset -q --hard HEAD >>"$log" 2>&1
      return 1
    fi
  fi
  title="$(gh pr view "$pr" --json title --jq .title 2>/dev/null | sed "s/ *(#$Q_NUM)\$//")"
  word=Refs   # PR が issue を閉じると書いているときだけ閉じる（材料だけの PR は Refs のまま）
  gh pr view "$pr" --json body --jq .body 2>/dev/null | grep -qiE "(fix(es|ed)?|close[sd]?|resolve[sd]?):? +#$Q_NUM([^0-9]|\$)" && word=Fixes
  printf '%s (#%s) (#%s)\n\n%s #%s\n\nCo-Authored-By: Claude <noreply@anthropic.com>\n' \
    "${title:-$Q_TITLE}" "$Q_NUM" "$pr" "$word" "$Q_NUM" > "$msg"
  # main と同じ中身（差分なし）ならコミットできない → 1件ずつの道へ
  if ! git -C "$BUNDLE_WT" commit -q --no-verify -F "$msg" >>"$log" 2>&1; then
    git -C "$BUNDLE_WT" reset -q --hard HEAD >>"$log" 2>&1; return 1
  fi
  printf '%s\n' "$files" | grep -qx "$BASELINE_PATH" && BUNDLE_REGEN=1
  return 0
}

# まとめ用の worktree を片付ける。理由があれば、まとめ PR を閉じてブランチも消す（元の PR はそのまま）
drop_bundle() { # $1=閉じる理由（空なら PR とブランチは触らない）
  if [ -n "$1" ] && [ -n "$BUNDLE_PR" ]; then
    gh pr close "$BUNDLE_PR" --comment "自動: $1。元の PR はそのまま残っている。" >/dev/null 2>&1 || true
  fi
  if [ -n "$1" ] && [ -n "$BUNDLE_BRANCH" ]; then
    git -C "$REPO_DIR" push --no-verify -q origin --delete "$BUNDLE_BRANCH" >/dev/null 2>&1 || true
  fi
  lock "$REPO_LOCK"
  git -C "$REPO_DIR" worktree remove --force "$BUNDLE_WT" >/dev/null 2>&1 || true
  unlock "$REPO_LOCK"
  BUNDLE_PR=""; BUNDLE_BRANCH=""
}

# 返り値: 0=main に入れた（衝突した件は BUNDLE_OUT）/ 1=検査が赤（重ねた件は BUNDLE_IN）/
#         2=まとめられない（全部1件ずつの道へ）/ 3=CI が終わらない（まとめ PR は開いたまま・朝へ回す）
merge_bundle() { # $@=列のファイル名（2件以上）
  local f log n=0 nums="" ok=1 why rc heavy=0 sha body try state="" landed pr changed
  BUNDLE_SEQ=$((BUNDLE_SEQ+1)); BUNDLE_IN=""; BUNDLE_OUT=""; BUNDLE_REGEN=0; BUNDLE_PR=""; BUNDLE_BRANCH=""
  log="$LOG_DIR/bundle-$BUNDLE_SEQ.log"
  [ -f "$HALT" ] && return 2
  # 赤と分かったここで HALT を置く。1件ずつの道の判定に任せると、間に結果が変わって（再実行が打ち切られた・
  # gh が失敗した等）赤いままマージへ進みうる（issue #2916）
  if main_ci_failing; then
    touch "$HALT"
    note "- 🛑 ${MAIN_CI_WHY}。以降のマージを停止（朝に main を点検し復旧を）"
    return 2
  fi

  lock "$REPO_LOCK"
  git -C "$REPO_DIR" worktree remove --force "$BUNDLE_WT" >/dev/null 2>&1 || true
  git -C "$REPO_DIR" fetch origin +refs/heads/main:refs/remotes/origin/main -q 2>>"$log" \
    && git -C "$REPO_DIR" worktree add -q --detach "$BUNDLE_WT" refs/remotes/origin/main >>"$log" 2>&1 || ok=0
  unlock "$REPO_LOCK"
  if [ "$ok" = 0 ]; then drop_bundle ""; return 2; fi
  BUNDLE_BASE="$(git -C "$BUNDLE_WT" rev-parse HEAD)"   # 以後は動かない基準を使う（ワーカーが origin/main を更新する）

  for f in "$@"; do
    if add_to_bundle "$f" "$log"; then BUNDLE_IN="$BUNDLE_IN $f"; nums="$nums #$Q_NUM"; n=$((n+1)); else BUNDLE_OUT="$BUNDLE_OUT $f"; fi
  done
  if [ "$n" -lt 2 ]; then drop_bundle ""; return 2; fi

  if [ "$BUNDLE_REGEN" = 1 ]; then
    if ! ( cd "$BUNDLE_WT" && DOTNET="$DOTNET" bash tools/regen-determinism-baseline.sh ) >>"$log" 2>&1; then
      note "- 🔀 まとめた${nums} は指紋の作り直しに失敗。分けてやり直す（ログ: ${log}）"; drop_bundle ""; return 1
    fi
    if [ -n "$(git -C "$BUNDLE_WT" status --porcelain -- "$BASELINE_PATH" 2>/dev/null)" ]; then
      git -C "$BUNDLE_WT" add -- "$BASELINE_PATH" >>"$log" 2>&1
      git -C "$BUNDLE_WT" commit -q --no-verify -m "Regenerate determinism baseline after stacking${nums}" >>"$log" 2>&1
    fi
  fi

  # 速い順に確かめる: Unity コンパイル（約10秒）→ 非Heavy（数分）→ CI
  changed="$(git -C "$BUNDLE_WT" diff --name-only "$BUNDLE_BASE" HEAD)"
  if printf '%s\n' "$changed" | grep -qE '^(Assets/.*|engine/KokoSim\.Engine/.*)\.cs$'; then
    TEMPLATE_DIR="$REPO_DIR" DOTNET="$DOTNET" bash "$REPO_DIR/tools/check-unity-compile.sh" "$BUNDLE_WT" >>"$log" 2>&1; rc=$?
    if [ "$rc" = 1 ]; then note "- 🔀 まとめた${nums} は Unity コンパイル検査が赤。分けてやり直す（ログ: ${log}）"; drop_bundle ""; return 1; fi
    if [ "$rc" != 0 ]; then drop_bundle ""; return 2; fi   # 検査できない → 1件ずつの道が理由を書く
  fi
  why="engine・data を触らない"
  if printf '%s\n' "$changed" | grep -qE '^(engine/|data/|global\.json$)'; then
    TEST_ROOT="$BUNDLE_WT" TEST_LOCK_WAIT="$FAST_TEST_WAIT" DOTNET="$DOTNET" bash "$REPO_DIR/tools/run-fast-tests.sh" >>"$log" 2>&1; rc=$?
    if [ "$rc" = 75 ]; then drop_bundle ""; return 2; fi
    if [ "$rc" != 0 ]; then note "- 🔀 まとめた${nums} は非Heavy が赤。分けてやり直す（ログ: ${log}）"; drop_bundle ""; return 1; fi
    why="$(bash "$REPO_DIR/tools/needs-heavy.sh" "$BUNDLE_BASE" "$BUNDLE_WT")" && heavy=1
  fi

  sha="$(git -C "$BUNDLE_WT" rev-parse HEAD)"
  body="$LOG_DIR/bundle-$BUNDLE_SEQ.md"
  {
    echo "夜間エージェントのマージ係が、レビューに通った${n}件を1つに重ねて確かめるための PR。通ると自動で main に入る（1件＝1コミット・rebase マージ）。"
    echo; git -C "$BUNDLE_WT" log --reverse --format='- %s' "$BUNDLE_BASE..HEAD"
    echo; echo "${why}"
    echo; echo "🤖 Generated with [Claude Code](https://claude.com/claude-code)"
  } > "$body"
  BUNDLE_BRANCH="night-bundle/$(basename "$LOG_DIR")-$BUNDLE_SEQ"
  if ! git -C "$BUNDLE_WT" push --no-verify -q origin "HEAD:refs/heads/$BUNDLE_BRANCH" >>"$log" 2>&1; then drop_bundle ""; return 2; fi
  gh pr create --base main --head "$BUNDLE_BRANCH" --title "夜間の合格分${n}件をまとめて入れる" --body-file "$body" >>"$log" 2>&1
  BUNDLE_PR="$(owner_pr "$BUNDLE_BRANCH" open)"
  if [ -z "$BUNDLE_PR" ]; then drop_bundle "まとめ PR を作れなかった"; return 2; fi
  note "- 📦${nums} をまとめて確かめる（PR #${BUNDLE_PR}・Heavy $([ "$heavy" = 1 ] && echo あり || echo なし)）"

  if [ "$heavy" = 1 ]; then
    why="$(PR_CI_WAIT="$BUNDLE_CI_WAIT" wait_pr_ci "$sha")"; rc=$?
    if [ "$rc" = 1 ]; then
      note "- 🔀 まとめ PR #${BUNDLE_PR} は${why}。分けてやり直す"; drop_bundle "CI が赤なので、分けてやり直す"; return 1
    elif [ "$rc" != 0 ]; then
      # 分けると CI がさらに混むので、開いたまま朝へ回す
      note "- 🟡 まとめ PR #${BUNDLE_PR}（${nums# }）は${why}→朝に確認（通っていれば rebase でマージする）"
      drop_bundle ""; return 3
    fi
  fi
  if why="$(unity_ci_red "$sha" "$changed")"; then
    note "- 🔀 まとめ PR #${BUNDLE_PR} は${why}。分けてやり直す"; drop_bundle "Unity 側の CI が赤なので、分けてやり直す"; return 1
  fi

  lock "$REPO_LOCK"
  for try in 1 2 3; do
    gh pr merge "$BUNDLE_PR" --rebase --match-head-commit "$sha" >>"$log" 2>&1
    state="$(gh pr view "$BUNDLE_PR" --json state --jq .state 2>/dev/null)"
    [ "$state" = "OPEN" ] || break
    sleep "$MERGE_RETRY_WAIT"
  done
  unlock "$REPO_LOCK"
  if [ "$state" != "MERGED" ]; then
    note "- 🔀 まとめ PR #${BUNDLE_PR} をマージできない。1件ずつやり直す（ログ: ${log}）"; drop_bundle "マージできなかった"; return 2
  fi
  landed="$BUNDLE_PR"
  git -C "$REPO_DIR" push --no-verify -q origin --delete "$BUNDLE_BRANCH" >/dev/null 2>&1 || true
  BUNDLE_LANDED=1
  for f in $BUNDLE_IN; do
    read_queued "$MERGE_Q/$f"
    pr="$(owner_pr "$Q_BRANCH" open)"
    note "- ✅ #$Q_NUM $Q_TITLE — マージ済み（PR #${pr}・まとめ PR #${landed}）"
    [ -n "$pr" ] && gh pr close "$pr" --comment "自動: まとめ PR #${landed} で main に入れた。" >/dev/null 2>&1
    git -C "$REPO_DIR" push --no-verify -q origin --delete "$Q_BRANCH" >/dev/null 2>&1 || true
    # コミットの Fixes で閉じるが、閉じ損ねた issue に次の夜また着手しないよう確かめる
    if git -C "$BUNDLE_WT" log --format=%B "$BUNDLE_BASE..HEAD" 2>/dev/null | grep -qx "Fixes #$Q_NUM" \
       && [ "$(gh issue view "$Q_NUM" --json state --jq .state 2>/dev/null)" = "OPEN" ]; then
      gh issue close "$Q_NUM" --comment "まとめ PR #${landed} で main に入れた。" >/dev/null 2>&1 || true
    fi
    finish_issue "$Q_NUM" "$Q_TITLE" "$Q_WT" "$Q_BRANCH" "$Q_LOG" ""
    take_off_queue "$f"
  done
  BUNDLE_LANDED=0
  drop_bundle ""
  return 0
}

# CI が終わらず朝へ回す1件。次の夜にまた着手しないよう needs-human を付け、作業は PR に残す
hold_bundled() { # $1=列のファイル名
  read_queued "$MERGE_Q/$1"
  gh issue edit "$Q_NUM" --add-label needs-human >/dev/null 2>&1 || true
  finish_issue "$Q_NUM" "$Q_TITLE" "$Q_WT" "$Q_BRANCH" "$Q_LOG" "まとめ PR の CI が終わらない"
  take_off_queue "$1"
}
# 列に残ったまま終わる分を書き残す（kill で止めた・マージ係が途中で落ちた）
note_unmerged() {
  local f
  for f in "$MERGE_Q"/[0-9]*; do
    [ -f "$f" ] || continue
    read_queued "$f"
    note "- ⏸ #$Q_NUM $Q_TITLE — マージ待ちのまま終わった。PR は開いたまま・作業は worktree に残っている: ${Q_WT}"
  done
}

# ── 停止の指示（kill）を受けたとき（issue #2707） ──
CUR_NUM=""; CUR_WT=""; CUR_LOG=/dev/null; CUR_QUEUED=""
drop_own_locks() {
  local l
  for l in "$REPO_LOCK" "$CTR_LOCK"; do
    [ "$(cat "$l" 2>/dev/null)" = "$MYPID" ] && rm -f "$l"
  done
}
# ワーカーとマージ係: 実行中の git / gh の1手が終わったところでここへ来る（bash は手前のコマンドの終わりを待って trap を走らせる）。
# claude と見張りを止め、作業中の分を worktree に残して抜ける。マージにも次の issue にも進まない。
on_worker_stop() {
  trap '' TERM INT HUP
  stop_descendants "$MYPID"
  if [ -n "$CUR_NUM" ] && [ -d "$CUR_WT" ]; then
    # rebase の途中なら触らない（変更は worktree にそのまま残る）
    [ -d "$(git -C "$CUR_WT" rev-parse --git-path rebase-merge 2>/dev/null)" ] \
      || commit_leftovers "$CUR_WT" "$CUR_LOG" "[WIP] stopped by request" || true
    note "- 🛑 #$CUR_NUM 停止の指示で中断した。作業は worktree に残っている: ${CUR_WT}（マージの途中だった場合は PR の状態も確認）"
    [ -n "$CUR_QUEUED" ] && rm -f "$CUR_QUEUED"   # マージ係の作業中の1件。ここで書いたので、列の残りには数えない
  fi
  drop_own_locks
  # まとめている途中: 元の PR と列は手つかずなので、まとめ PR だけを片付ける
  if [ -n "$BUNDLE_PR" ]; then
    if [ "$(gh pr view "$BUNDLE_PR" --json state --jq .state 2>/dev/null)" = "MERGED" ]; then
      note "- 📦 まとめ PR #${BUNDLE_PR} は main に入った後で止まった。中の件は、マージ待ちと書かれていてもマージ済み（PR は手で閉じる）"
    else
      note "- 📦 停止の指示で、まとめ PR #${BUNDLE_PR} を閉じた（中の件はマージ待ちのまま残る）"
      drop_bundle "停止の指示を受けたため閉じる"
    fi
  fi
  exit 143
}
# 本体: ワーカーへ伝え、claude・テスト・待ちなどは止める。git / gh だけは1手の終わりまで待つ。
STOP_GRACE="${STOP_GRACE:-120}"
on_main_stop() {
  trap '' TERM INT HUP
  touch "$HALT"
  NOTE_TARGET="$SYS_NOTES"; note "- 🛑 停止の指示を受けた。以後はマージしない。"
  local p waited=0 left all="${pids:-} $MERGER_PID"
  for p in $all; do kill -TERM "$p" 2>/dev/null; done
  for p in $all; do stop_descendants "$p" keep-git; done
  while :; do
    left=""
    for p in $all; do kill -0 "$p" 2>/dev/null && left="$left $p"; done
    [ -z "$left" ] && break
    if [ "$waited" -ge "$STOP_GRACE" ]; then
      for p in $left; do stop_descendants "$p"; kill -KILL "$p" 2>/dev/null; done
      note "- 🔴 ${STOP_GRACE}秒待っても止まらないワーカーを強制的に止めた (PID${left})"
      break
    fi
    sleep 1; waited=$((waited+1))
  done
  : > "$WORKERS_FILE"
  note_unmerged
  write_summary
  echo "停止した。サマリ: $SUMMARY"
  exit 143
}

# ── 手の空いたワーカーが次の1件を取る（issue #3408） ──
# 取得は呼び出し側（ロックの外・gh は遅い）、「選ぶ」と「着手済みに記録する」は CTR_LOCK の中で1回にまとめる
# （engine 側が2本以上で同時に取り直しても、同じ issue を選ばない）。
# 取らないもの: 着手済み（processed）・割当ファイル（assign-*.txt）に載っている分＝ほかのワーカーの手持ち。
# 担当は割当と同じ: 2本以上なら worker 0 は area:unity だけ・残りは engine 系だけ（engine の並列を増やさない）。
# 並びは fetch_issues のまま（ship-blocker → bug → その他 → post-1.0）。
# 戻り値 0=取った（CLAIM_LINE に「番号<TAB>タイトル<TAB>ISUNITY」）／1=取れなかった（CLAIM_OTHERS_BUSY=1 ならほかが作業中）。
# 取れなかったときは自分の作業中の印（busy-N）を外す。取った印・外す判定・ほかの確認を同じロックの中で行う。
REWATCH_INTERVAL="${REWATCH_INTERVAL:-600}"          # 取れる issue が無いとき、ほかが作業中の間に一覧を見直す間隔（秒）
FETCH_FAIL_MAX="${FETCH_FAIL_MAX:-3}"                # 一覧の取得が続けて失敗して、ほかも手空きなら終わる回数
claim_next() { # $1=worker番号 $2=取得が成功したか(1/0) $3=issues
  local w="$1" ok="$2" issues="$3" want f line="" others=0
  if [ "$ISSUE_WORKERS" -le 1 ]; then want=-1; elif [ "$w" -eq 0 ]; then want=1; else want=0; fi
  lock "$CTR_LOCK"
  if [ "$ok" = 1 ] && [ -n "$issues" ]; then
    line="$(printf '%s\n' "$issues" | awk -F'\t' -v want="$want" '
      FILENAME != "-" { if (!($1 in skip)) skip[$1]; next }
      NF && !($1 in skip) && (want < 0 || $3 == want) { print; exit }
    ' "$PROCESSED" "$LOG_DIR"/assign-*.txt - 2>/dev/null)"
  fi
  if [ -n "$line" ]; then
    echo "${line%%$'\t'*}" >> "$PROCESSED"
    : > "$LOG_DIR/busy-$w"
  else
    rm -f "$LOG_DIR/busy-$w"
  fi
  for f in "$LOG_DIR"/busy-*; do
    [ -e "$f" ] && [ "$f" != "$LOG_DIR/busy-$w" ] && others=1
  done
  unlock "$CTR_LOCK"
  CLAIM_LINE="$line"; CLAIM_OTHERS_BUSY="$others"
  [ -n "$line" ]
}

# 見直しの間隔だけ待つ。STOP・HALT・ほかが全員手空きになったら早く返す。
# sleep は背景に置いて wait する＝kill（on_worker_stop）がすぐ効き、孤児の sleep を残さない
rewatch_wait() { # $1=worker番号 $2=待つ秒数
  local waited=0 sp f busy
  while [ "$waited" -lt "$2" ]; do
    if [ -f "$REPO_DIR/out/overnight/STOP" ] || [ -f "$HALT" ]; then return; fi
    busy=0
    for f in "$LOG_DIR"/busy-*; do [ -e "$f" ] && [ "$f" != "$LOG_DIR/busy-$1" ] && busy=1; done
    [ "$busy" -eq 0 ] && return
    sleep 2 & sp=$!
    wait "$sp"
    waited=$((waited+2))
  done
}

# ── ワーカー: 自分の割当ファイルを上から直列処理し、終えたら次の1件を自分で取る ──
run_worker() { # $1=worker番号 $2=割当ファイル
  local w="$1" list="$2"
  self_pid   # このワーカー（サブシェル）の PID をロックの持ち主として使う
  trap on_worker_stop TERM INT HUP   # 本体の trap はサブシェルへ引き継がれないので、ここで置く
  # 追記のみ。ここで空にするとラウンド2以降が前のラウンドの結果を消す（2026-11-24 の夜に SUMMARY が空になった）。
  # 空にするのはラウンドループの前で1回だけ。
  NOTE_TARGET="$LOG_DIR/summary-w$w.md"
  local num title _u issues ok fails=0
  while IFS=$'\t' read -r num title _u; do
    [ -z "$num" ] && continue
    process_issue "$num" "$title"
  done < "$list"
  # 割当を終えた。ほかの終わりを待たず、一覧を取り直して続ける
  while :; do
    if [ -f "$REPO_DIR/out/overnight/STOP" ] || [ -f "$HALT" ]; then break; fi
    # 上限に達したら取り直さない（取れない issue を選び続けて空回りしない）
    if [ "$MAX_ISSUES" -gt 0 ] && [ "$(count_now)" -ge "$MAX_ISSUES" ]; then break; fi
    ok=1; issues="$(fetch_issues 2>/dev/null)" || ok=0   # 失敗を「新着なし」と取り違えない
    if claim_next "$w" "$ok" "$issues"; then
      fails=0
      IFS=$'\t' read -r num title _u <<< "$CLAIM_LINE"
      echo "--- worker $w: 手が空いたので次の issue #$num を取る ---"
      process_issue "$num" "$title"
      continue
    fi
    if [ "$ok" = 1 ]; then fails=0; else fails=$((fails+1)); fi
    if [ "$CLAIM_OTHERS_BUSY" -eq 0 ]; then
      # 全員が手空き。取得に成功して無ければ終わり。失敗なら、数回やり直してから終わる
      if [ "$ok" = 1 ] || [ "$fails" -ge "$FETCH_FAIL_MAX" ]; then break; fi
      sleep 1 & wait $!
      continue
    fi
    rewatch_wait "$w" "$REWATCH_INTERVAL"
  done
  rm -f "$LOG_DIR/busy-$w"
}

# ── SUMMARY 組み立て（ヘッダ＋ワーカー別＋システム＋合計） ──
write_summary() {
  local w=0 total_min
  {
    echo "# 夜間エージェント実行結果 ($STAMP)"
    echo ""
    while [ "$w" -lt "$ISSUE_WORKERS" ]; do
      if [ -s "$LOG_DIR/summary-w$w.md" ]; then
        echo "## ワーカー $w"
        cat "$LOG_DIR/summary-w$w.md"
        echo ""
      fi
      w=$((w+1))
    done
    if [ -s "$LOG_DIR/summary-merge.md" ]; then
      echo "## マージ"
      cat "$LOG_DIR/summary-merge.md"
      echo ""
    fi
    if [ -s "$SYS_NOTES" ]; then
      echo "## システム"
      cat "$SYS_NOTES"
      echo ""
    fi
    total_min="$(( ($(date +%s) - RUN_START) / 60 ))"
    echo "総所要時間: $(( total_min / 60 ))時間$(( total_min % 60 ))分（着手 $(count_now) 件・並列 ${ISSUE_WORKERS}）"
  } > "$SUMMARY"
}

# ── 画面側のテスト（EditMode）を main で1回回す（issue #2709） ──
# CI には Unity のライセンスが無く、ここ以外では回らない。検証用 Editor を長く占有するので、ワーカーが全部終わってから回す。
SKIP_EDITMODE="${SKIP_EDITMODE:-}"
EDITMODE_TIMEOUT="${EDITMODE_TIMEOUT:-7200}"
EDITMODE_ISSUE_TITLE="夜間: main の画面側のテスト（EditMode）が失敗している"
run_editmode_on_main() {
  [ -n "$SKIP_EDITMODE" ] && return
  [ -d "$VERIFY_DIR" ] || return
  NOTE_TARGET="$SYS_NOTES"
  local log="$LOG_DIR/editmode.log" out="$LOG_DIR/editmode" rc line existing body
  git -C "$REPO_DIR" fetch origin +refs/heads/main:refs/remotes/origin/main -q 2>/dev/null || true
  if ! VERIFY_DIR="$VERIFY_DIR" bash "$REPO_DIR/tools/verify-checkout.sh" origin/main >>"$log" 2>&1 \
     || ! VERIFY_DIR="$VERIFY_DIR" python3 "$REPO_DIR/tools/verify-editor.py" refresh --timeout 900 >>"$log" 2>&1; then
    note "- 🟡 画面側のテストを回せなかった（検証用 Editor を main に切り替えられない。${log}）"
    return
  fi
  VERIFY_DIR="$VERIFY_DIR" python3 "$REPO_DIR/tools/run-editmode-tests.py" --all --timeout "$EDITMODE_TIMEOUT" --out "$out" >>"$log" 2>&1
  rc=$?
  line="$(grep '本中 合格' "$log" | tail -1)"
  case "$rc" in
    0) note "- 🧪 画面側のテスト: ${line}" ;;
    1)
      body="$out/issue.md"
      { echo "夜間エージェントが main の画面側のテスト（EditMode）を全部回し、失敗がありました。CI では回らないテストです。"; echo
        cat "$out/result.md"; echo
        echo "## 完了条件"
        echo "- [ ] 失敗したテストが合格する: \`python3 tools/run-editmode-tests.py <クラス名>\`"
        echo "- [ ] 直す所が実装かテストかを書く（テストの期待が古いだけなら、期待を直す）"
      } > "$body"
      existing="$(gh issue list --state open --author "$OWNER" --limit 200 --json number,title \
        --jq "[.[] | select(.title == \"$EDITMODE_ISSUE_TITLE\")][0].number // empty" 2>/dev/null)"
      if [ -n "$existing" ]; then
        gh issue comment "$existing" --body-file "$body" >/dev/null 2>&1 || true
        note "- 🔴 画面側のテスト: ${line} → #${existing} に結果を足した"
      else
        gh issue create --title "$EDITMODE_ISSUE_TITLE" --body-file "$body" \
          --label bug --label area:unity --label ship-blocker >/dev/null 2>&1 \
          && note "- 🔴 画面側のテスト: ${line} → issue を立てた" \
          || note "- 🔴 画面側のテスト: ${line}（issue を立てられなかった。${out}/result.md）"
      fi ;;
    *) note "- 🟡 画面側のテストを最後まで回せなかった: $(tail -1 "$log")" ;;
  esac
}

# ── ラウンドループ: 割当→並列実行→再取得（新着があれば続行） ──
pids=""
trap on_main_stop TERM INT HUP
w=0; while [ "$w" -lt "$ISSUE_WORKERS" ]; do : > "$LOG_DIR/summary-w$w.md"; w=$((w+1)); done
mkdir -p "$MERGE_Q"; : > "$LOG_DIR/summary-merge.md"
run_merger &
MERGER_PID=$!
echo "$MERGER_PID" > "$WORKERS_FILE"
round=1
while :; do
  [ -f "$REPO_DIR/out/overnight/STOP" ] && { rm -f "$REPO_DIR/out/overnight/STOP"; SKIP_EDITMODE=1; NOTE_TARGET="$SYS_NOTES"; note "- 🛑 STOP ファイル検出。終了。"; break; }
  [ -f "$HALT" ] && { NOTE_TARGET="$SYS_NOTES"; note "- 🛑 HALT（main が赤、またはマージ係の停止）。終了。"; break; }
  # 上限に達したら再取得しない。上限で着手しなかった issue は processed に入らないので、
  # 次の再取得で毎回「新着」に見え、何もしないラウンドを延々と回していた（2026-11-24 の夜に約2,100周）。
  if [ "$MAX_ISSUES" -gt 0 ] && [ "$(count_now)" -ge "$MAX_ISSUES" ]; then
    NOTE_TARGET="$SYS_NOTES"; note "- 🔢 着手上限（MAX_ISSUES=${MAX_ISSUES}）に達した。終了。"; break
  fi
  round_start_count="$(count_now)"

  issues="$(fetch_issues)"
  # 処理済みを除外
  if [ -s "$PROCESSED" ]; then
    issues="$(echo "$issues" | awk -F'\t' 'NR==FNR{p[$1];next} !($1 in p)' "$PROCESSED" -)"
  fi
  if [ -z "$issues" ]; then
    [ "$round" -gt 1 ] && { NOTE_TARGET="$SYS_NOTES"; note "- 🌙 再取得したが新着なし。終了。"; }
    break
  fi
  [ "$round" -gt 1 ] && { NOTE_TARGET="$SYS_NOTES"; note "- 🔄 再取得で新着 issue を検出（ラウンド ${round}）"; }

  # 割当ファイルを作る（1本なら取得の並びのまま・2本以上は unity→worker0、engine 系→残りへ分散。assign_issues）
  w=0; while [ "$w" -lt "$ISSUE_WORKERS" ]; do : > "$LOG_DIR/assign-$w.txt"; w=$((w+1)); done
  assign_issues "$issues" "$ISSUE_WORKERS" | while IFS="$(printf '\t')" read -r aw rest; do
    printf '%s\n' "$rest" >> "$LOG_DIR/assign-$aw.txt"
  done

  # 並列起動
  # 作業中の印（busy-N）は先に全員ぶん付ける。後から付けると、先に終わったワーカーが「ほかは手空き」と見て終わる
  rm -f "$LOG_DIR"/busy-*
  w=0; while [ "$w" -lt "$ISSUE_WORKERS" ]; do : > "$LOG_DIR/busy-$w"; w=$((w+1)); done
  w=0; pids=""
  while [ "$w" -lt "$ISSUE_WORKERS" ]; do
    run_worker "$w" "$LOG_DIR/assign-$w.txt" &
    pids="$pids $!"
    w=$((w+1))
  done
  echo "$pids $MERGER_PID" > "$WORKERS_FILE"
  for p in $pids; do wait "$p"; done
  pids=""; echo "$MERGER_PID" > "$WORKERS_FILE"

  # 保険: 1件も着手しないラウンドは、同じ割当で回し直しても進まない（上限・STOP 以外の理由でも空回りさせない）。
  if [ "$(count_now)" -eq "$round_start_count" ]; then
    NOTE_TARGET="$SYS_NOTES"; note "- 🌙 このラウンドは1件も着手しなかった。終了。"; break
  fi

  round=$((round + 1))
done

# 列に残っている分のマージが終わるのを待つ（STOP で止めたときも、合格した分はマージしてから終わる）
touch "$MERGE_Q/END"
wait "$MERGER_PID"
MERGER_PID=""; : > "$WORKERS_FILE"
NOTE_TARGET="$SYS_NOTES"; note_unmerged

run_editmode_on_main
write_summary

# 昼の作業やサブエージェントが残した worktree のうち、PR がマージ済みで変更も使用中のプロセスも無いものを片付ける。
# 夜間分は上で都度消しているので、ここで拾うのは主に .claude/worktrees/agent-* の残骸（1個約400MB）。
( cd "$REPO_DIR" && bash tools/prune-worktrees.sh --apply ) >> "$LOG_DIR/prune-worktrees.log" 2>&1 || true

echo ""
echo "===================================="
echo "全処理終了。サマリ: $SUMMARY"
cat "$SUMMARY"
