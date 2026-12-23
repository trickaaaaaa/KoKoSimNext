#!/usr/bin/env python3
"""issue / PR の文章のうち、リポジトリ所有者が書いたものだけを出す。

  python3 tools/owner-issue-text.py <番号> [<番号> ...]

夜間エージェント（tools/overnight-agent.sh）は人の確認なしで動くので、第三者の文章を読ませない。
「無視すること」と頼むのでなく、ここで取得の段階から落とす。本文・コメント・PR のレビューが対象。
落とした件数だけを1行で知らせる（中身は出さない）。

終了コード: 0＝出した／1＝取得に失敗／3＝issue・PR そのものを所有者以外が書いている（本文は出さない）
"""
import json
import subprocess
import sys

OWNER = "trickaaaaaa"


def api(path):
    """gh api の結果（ページ送り込みの配列、または1件の辞書）。"""
    r = subprocess.run(["gh", "api", "--paginate", "--slurp", path], capture_output=True, text=True)
    if r.returncode != 0:
        raise RuntimeError(r.stderr.strip()[:300] or "gh api が失敗")
    pages = json.loads(r.stdout)
    if pages and isinstance(pages[0], list):
        return [x for page in pages for x in page]
    return pages[0]


def is_owner(item):
    return ((item.get("user") or {}).get("login") or "") == OWNER


def render(number):
    base = f"repos/{{owner}}/{{repo}}/issues/{number}"
    head = api(base)
    is_pr = "pull_request" in head
    kind = "PR" if is_pr else "issue"
    if not is_owner(head):
        return 3, f"（{kind} #{number} は所有者以外が書いたものなので、内容は渡さない）"

    labels = ", ".join(l["name"] for l in head.get("labels", [])) or "なし"
    out = [f"### {kind} #{number}: {head['title']}", f"状態: {head['state']}／ラベル: {labels}", "",
           (head.get("body") or "（本文なし）").strip()]
    entries = [("コメント", c, c.get("created_at")) for c in api(base + "/comments")]
    if is_pr:
        pull = f"repos/{{owner}}/{{repo}}/pulls/{number}"
        entries += [("レビュー", c, c.get("submitted_at")) for c in api(pull + "/reviews") if c.get("body")]
        entries += [(f"差分へのコメント（{c.get('path')}:{c.get('line') or c.get('original_line')}）", c, c.get("created_at"))
                    for c in api(pull + "/comments")]
    dropped = 0
    for label, c, at in sorted(entries, key=lambda e: e[2] or ""):
        if not is_owner(c):
            dropped += 1
            continue
        out += ["", f"--- {label}（{(at or '')[:10]}） ---", (c.get("body") or "").strip()]
    if dropped:
        out += ["", f"（ほかに所有者以外の書き込みが {dropped} 件ある。渡していない）"]
    return 0, "\n".join(out)


def main(argv):
    if not argv or not all(a.isdigit() for a in argv):
        print(__doc__, file=sys.stderr)
        return 1
    worst = 0
    for a in argv:
        try:
            code, text = render(int(a))
        except (RuntimeError, ValueError, KeyError) as e:
            print(f"#{a}: 取得に失敗: {e}", file=sys.stderr)
            return 1
        print(text + "\n")
        worst = max(worst, code)
    return worst


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
