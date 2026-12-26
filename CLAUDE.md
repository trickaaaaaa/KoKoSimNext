# CLAUDE.md — KokoSimNext 開発ガイド

高校野球監督シミュレーションゲーム（フリーゲーム「高校野球シミュレーション4」の精神的後継・**独自タイトル**）。
方針は「元祖に忠実＋現代化」。Unity で開発するが、**ゲームロジックはすべて Unity 非依存の純 C# エンジン**に置く。

このファイルには全作業に効く決まりだけを短く書く。特定の領域だけの決まりは `.claude/rules/` に `paths:` 付きで置く
（UI・3Dキャラ・engine テスト・能力の検証。該当ファイルを触ると自動で読み込まれる）。

## 不変条件（違反するコードを書かない）

1. **二層構造**: 打席・打球・守備の解決は必ず物理層（初速・角度・回転・時間）で計算する。表示能力値を直接確率に使わない。
   解決式が `Player` の能力を読むときは必ず `ToBatter(effect)` / `ToFielder(effect)` / `AbilityEffectCoefficients.Pitcher` /
   `c.AbilityEffect.Batting(...)` 等を通す（生の Lv を `(X−50)×slope` に入れない・設計書21）。変換式は一箇所に集約する
2. **決定論**: 乱数はすべてシード付き `IRandomSource` を注入する。`System.Random` の直接 new や `Guid` 由来の乱数は禁止。同シード同結果を保つ
3. **エンジン純度**: `engine/` に `UnityEngine` への参照を持ち込まない。時刻・IO・乱数はすべて注入する
4. **データ駆動**: 係数・球種・イベント・校名・球場は `data/` の YAML に置く（係数の正典）。ただし実ゲームと Balance CLI は
   YAML でなく **C# 既定**（`new XxxCoefficients()`）で走る。**係数を変えるときは YAML と C# 既定を同じ値に揃えてコミットする**
   （`CoefficientsDefaultsConsistencyTests` が固定。意図的な乖離だけ `ExcludedMembers` に理由を添えて載せる）
5. **統計回帰**: バランスに影響する変更は、統計回帰テスト（Heavy）で `data/balance-targets.yaml` の許容帯を満たすこと

## リポジトリ構成

- `engine/` … `KokoSim.Engine`（ドメインロジック）／`KokoSim.Engine.Tests`／`KokoSim.Balance`（シミュレーション CLI）
- `data/` … YAML 一式
- `Assets/` … Unity の画面と3D（engine は DLL で取り込む）
- `tools/` … 開発スクリプト
- `docs/design/` … 設計書

## コマンド（ほかのコマンドと理由は `docs/design/COMMANDS.md`）

```bash
bash tools/run-fast-tests.sh 1     # 日常ループ前半（試合）。各 約3分・同時に1本だけ走る
bash tools/run-fast-tests.sh 2     # 日常ループ後半（それ以外）
bash tools/needs-heavy.sh          # Heavy が要る変更か（終了コード0＝要る）
bash tools/check-unity-compile.sh  # Assets の C# を触ったら必ず（Editor 不要・約10秒）
python3 tools/check-unity-meta.py  # Assets にファイルを足した・消したら必ず
```

- テストは必ず `-c Release` で回す（Debug は約17倍遅い）
- Heavy は手元で全部回さず PR の CI に任せる。要る変更は、CI の緑を待ってからマージする
- `Assets/` に足したファイルは、対の `.meta` も一緒にコミットする
- engine DLL（`Assets/Plugins/KokoSim/KokoSim.Engine.dll`）と `Assets/Resources/KokoSimData/` の YAML は Git 管理外の生成物。
  `git add -f` しない。作るのは `bash tools/sync-engine-dll.sh`
- ゲームは YAML を `KokoSim.Unity.Shell.DataFiles` からだけ読む（ファイル IO はブラウザ版で動かない）
- `determinism-baseline.txt` の衝突は手で直さない。片側を採って rebase を終え、`bash tools/regen-determinism-baseline.sh` で作り直す

## コーディング規約

- コード（型名・変数・コミット）は英語、コメント・ドキュメント・レポートは日本語
- 用語の対訳は用語集に従う
- 1機能=1テスト以上。物理計算は既知の値との突き合わせテストを必ず持つ
- 作業単位は小さく: 1タスク=1コミットサイズ。完了前に必ず日常ループを通す

## 用語集

`docs/design/GLOSSARY.md` にある。長いので `grep` で要る行だけ引く。新しい対訳は表に足してから使う。

- **選手は「投手である」という属性を持たない**。判定は `PitcherRoleResolver.LeansPitcher` だけに置く（設計書01 §1.1a）

## 進め方

- 着手時: 該当する設計書の該当章を読む → 実装計画を短く提示 → テストから書く
- 統計レポート（Balance CLI の出力）は `out/` に置き、調整の根拠として会話に貼る
- 未決事項を見つけたら実装で勝手に決めず、`docs/design/OPEN-QUESTIONS.md` に追記して報告する

## 設計書索引（`docs/design/design-NN-*.md`。詳しい索引は `docs/design/INDEX.md`）

大きい設計書は `grep -n '^#'` で見出しを取り、要る章だけ読む。

- **選手と試合**: 01 選手モデル・打席解決／02 能力スケール・球種・精神・走塁・育成式／09 采配／10 特殊能力／11 敵AI／
  12 詳細プレー表現／13 球場／14 ルール網羅／15 1球単位の進行／21 能力の効き／23 性格・相性・結束
- **育成と運営**: 03 週ターン・練習・イベント／04 監督メタ・スカウト・合宿／05 大会・学校生成／20 ドラフト
- **画面と3D**: 06 UI設計／22 スコアブック（データ画面）／19 デーゲーム（試合中の画面）／16 旧リスタイル／08 3Dの方針／18 選手キャラクター
- **検証と計画**: 07 フェーズ計画／17 デバッグモード／24 選手成績の分析／25 能力の効きの検証／26 モンキーテスト
- **発売**: `docs/release/steam-roadmap*`
