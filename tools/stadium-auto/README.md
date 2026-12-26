# 決勝球場の3Dモデルの自動化

依頼文づくり → claude.ai の「デザイン」で制作 → ダウンロード → 寸法の検査 → `data/stadiums/` への取り込みまでを1コマンドで通す。

## 最初の1回だけ

```bash
( mkdir -p ~/.cache/kokosim-stadium-auto && cd ~/.cache/kokosim-stadium-auto && npm init -y && npm i playwright-core@1.61.1 )
node tools/stadium-auto/chat.js login   # 開いた Chrome で claude.ai にログインする（人がやる）
```

ログイン状態は `~/.cache/kokosim-claude-design-profile` に残る（このフォルダは共有しない。不要になったら消す）。
ほかに Google Chrome・Blender・Python の Pillow を使う。

## 1球場の手順

1. 実物を調べて `features/<県>.md` を書く（見本は `akita.md`。分からないことは書かない。出典を残す）
2. `python3 tools/stadium-auto/run.py <県>`（15〜30分。検査に落ちた項目は自動で手直しを頼む）
   まとめて作るときは `python3 tools/stadium-auto/batch.py --jobs 3 <県> <県> ...`（途中で止めても続きから進む）
3. `out/stadium/auto/<県>/sheet.png` をオーナーに見せる。直すなら `run.py <県> --note "直す内容"`
4. OK が出たら `python3 tools/stadium-auto/wire.py <県>`（`data/stadiums.yaml` の `model:` と C#既定 `Stadium.SummerFinals` を揃えて書く）
5. `python3 tools/duel-backdrop-all.py <県>` で対決ビューの背景の絵（観客の入り3段）を描く（約3分。忘れると `StadiumBackdropTests` が赤）
6. `SummerFinalDefaults_MatchTheRepositoryYaml` を通し、Unity で「球場メッシュを焼く」→ 試合の絵を撮る

## 分かっていること

- 単独の Claude Design は claude.ai の「新規作成 → デザイン」に移った（2026-12）。画面が変わると `chat.js` は止まる
- MTL の色は画面の色（sRGB）で書いてもらい、取り込みは `--mtl-color srgb`。以前のモデルは線形で届いていた（`linear` が既定）
- node が Intel 版だと Chrome も Intel 版で起動して極端に遅くなる（`chat.js` は arm64 を指定して起動する）
- バックネットの支柱を中央に置くと、対決画面で打者の真後ろに柱が立つ（検査が見つける）
