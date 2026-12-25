#!/usr/bin/env python3
"""Assets/ の追跡ファイルと .meta が1対1でそろっているかを見る（issue #2720）。

使い方: python3 tools/check-unity-meta.py [リポジトリの場所]

.meta をコミットし忘れると、Unity を開いた環境ごとに別の GUID の .meta ができて、未追跡のまま残り、
後のブランチの切り替えや pull を止める。そろっていなければ一覧を出して終了コード1。
  - .meta の無いファイル・フォルダ（.gitignore で .meta を外しているものは除く）
  - 実体の無い .meta（実体が .gitignore 済みの生成物＝engine DLL・YAML の複製は除く）
  - 隠しファイル・末尾 ~ は Unity が読まないので見ない
"""
import os
import subprocess
import sys


def problems(repo):
    out = subprocess.run(["git", "-C", repo, "ls-files", "-z", "Assets"], capture_output=True, check=True).stdout
    files = {p for p in out.decode().split("\0") if p and not hidden(p)}
    dirs = {"/".join(p.split("/")[:i]) for p in files for i in range(2, p.count("/") + 1)}
    assets = {p for p in files if not p.endswith(".meta")} | dirs
    metas = files - assets
    missing = {p + ".meta" for p in assets} - metas
    orphan = {m[:-len(".meta")] for m in metas} - assets
    missing -= ignored(repo, missing)
    orphan -= ignored(repo, orphan)
    return sorted(missing), sorted(p + ".meta" for p in orphan)


def hidden(path):
    return any(c.startswith(".") or c.endswith("~") for c in path.split("/"))


def ignored(repo, paths):
    if not paths:
        return set()
    # 終了コード1は「1つも無視されていない」。--no-index が無いと、追跡済みのものを答えない
    r = subprocess.run(["git", "-C", repo, "check-ignore", "--no-index", "-z", "--stdin"],
                       input="\0".join(sorted(paths)).encode(), capture_output=True)
    if r.returncode not in (0, 1):
        sys.exit("git check-ignore が失敗: " + r.stderr.decode())
    return set(r.stdout.decode().split("\0")) - {""}


def main():
    repo = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(os.path.abspath(__file__)), "..")
    missing, orphan = problems(repo)
    for title, rows in (("コミットされていない .meta（Unity で開いて作られたものを git add する）", missing),
                        ("実体の無い .meta（git rm する）", orphan)):
        if rows:
            print("%s: %d 本" % (title, len(rows)))
            for p in rows:
                print("  " + p)
    if missing or orphan:
        return 1
    print("OK: Assets のファイルと .meta がそろっている")
    return 0


if __name__ == "__main__":
    sys.exit(main())
