# コマンドと検査の詳細

毎回要るものだけ CLAUDE.md「コマンド」に書き、残りと理由はここに置く。

```bash
dotnet test engine/ -c Release --filter "Category!=Heavy&Category!=Perf"    # 日常ループ（前半 約3分＋後半 約3分・2026-12-23実測・10コア）。並行して作業しているときは bash tools/run-fast-tests.sh 1 → 2（同時に1本だけ走る）
dotnet test engine/ -c Release --filter "Category=Heavy"     # 統計回帰（手元では全部回さず PR の CI に任せる。CI は14本に分けて回す・テストを足すと約45分・2026-12-25実測。1クラスだけなら bash tools/run-heavy.sh <クラス名>）
dotnet test engine/ -c Release --filter "Category=Perf"      # 時間計測の番人（Trace_OverheadDoesNotBlowUp と MetricScaleTimingTests の2本・数分。CI の合否には入れず perf.yml が毎日1回回す。issue #2031）
dotnet test engine/ -c Release                               # 全テスト実行
dotnet run --project engine/KokoSim.Balance -c Release -- \
  simulate --at-bats 10000 --seed 42 --report out/report.md   # 打席単位の一括シミュレーション＋統計レポート（--games は --at-bats の別名＝試合数ではない）
dotnet run --project engine/KokoSim.Balance -c Release -- \
  simulate-games --games 10000 --seed 42 --report out/games.md # フルゲーム単位（試合数）の統計レポート
  summer-profile --seeds 1,2,3,4,5 --report out/summer-profile.md # 夏の県大会10県の四死球率・打率・得点を実際の地方大会と比べる（issue #3434・約20秒）
dotnet run --project engine/KokoSim.Balance -c Release -- \
  ability-sweep --games 2000 --report out/ability-sweep.md  # 能力を1つずつ20/80に振り結果が動くか（約8分・issue #840）
dotnet run --project engine/KokoSim.Balance -c Release -- \
  ability-sweep --metrics --games 300 --only contact,discipline --report out/ability-metrics.md  # 能力×指標の表（5段・設計書24の全指標・設計書25 段階2）
dotnet run --project engine/KokoSim.Balance -c Release -- \
  ability-sweep --pairs --extremes --games 500 --report out/ability-pairs.md  # 組み合わせの四隅（yaml の pairs）と極端な値（表示1/99）の章だけ出す（設計書25 段階5）
dotnet run --project engine/KokoSim.Balance -c Release -- \
  ability-readability --games 500 --report out/ability-readability.md  # 主指標を何年で読めるか・ほかの能力との混ざり（約8分・設計書25 段階6）
  trait-talk-probe --teams 60 --games 48   # 特徴の会話の目印の候補が、翌年も同じ側に出るか（約1分・設計書24 §14.3）
  trait-talk --schools 12 --fame 50 --opponent 50   # 育てながら3年、会話が年に何回・どの話題で出て、能力と合っているか（約20秒）
dotnet run --project engine/KokoSim.Balance -c Release -- \
  monkey --seed 42 --minutes 1 --report out/monkey.md  # 乱打して壊れ方を探す（試合・セーブ・全国・設計書26・issue #2077）。--replay mk1:... で1件を再現
```

- テストは必ず `-c Release` で回す（issue #361）。フルゲームシムは Debug だと約17倍遅く、日常ループが5分超になる。
  CI（fast/heavy）も `tools/sync-engine-dll.sh` も Release ビルド＝Debug で回す場面はない。
  engine に `#if DEBUG` / `Debug.Assert` は無いので検証内容も変わらない
- 統計回帰（`[Trait("Category","Heavy")]`）はバランス係数・確率モデルを変えたら必ず通す（不変条件#5）。回すのは PR の CI でよい＝緑を待ってからマージする
  要るかどうかは `bash tools/needs-heavy.sh`（終了コード0＝要る・理由を1行表示）で判定する。data/（球場の3D素材 data/stadiums/ は除く）・試合結果の指紋
  （determinism-baseline.txt）・指紋で測っていない engine（Match/ 以外）・Heavy のテスト自体を触ったら要る。
  試合の解決（Match/）だけで指紋が不変なら帯は動かない＝省いてよい（日常ループの緑が前提）。**CI も同じ判定で省く**（PR と main への push で「要る」ときだけ回す。main は、PR で全 Heavy に合格した中身と同じなら「要る」でも省く。main は最後に緑だった実行からの差分で判定＝続けてマージして打ち切られた分も次に入る・issue #2710。main で毎日1回（03:00 JST）全 Heavy を回し、赤なら Issue が自動で立つ。issue #1867）
- **能力感度の検査**（`AbilitySensitivityTests`・Heavy）は、帯が測らない「能力を変えたとき結果が動くか／逆向きでないか」を見張る。
  期待は `data/balance-targets.yaml` の `ability_sensitivity`、既知の不具合は `known_defects` に issue 番号付きで載せる（直ったら外す＝外し忘れは赤になる）。
  新しく赤くなった能力は新しい穴。解決式・能力の効き（`ability_effect`）・采配AIを触ったら、`ability-sweep` の表で意図どおりか確かめる
- **`Assets/` の C# を触ったら `bash tools/check-unity-compile.sh`（Editor 不要・約10秒）を必ず回す**（issue #349）。
  engine の CI は `engine/ data/ global.json` にしか発火せず、**Assets だけを触る変更は engine テストが
  全部緑でも壊れたまま main に入る**（実例: PR #344 の CS0103 で Unity が12時間コンパイル不能／
  PR #390 の交代パネル二重表示）。`bash tools/install-git-hooks.sh` を一度実行すると pre-push で自動化される。
- **engine DLL（`Assets/Plugins/KokoSim/KokoSim.Engine.dll`）と `Assets/Resources/KokoSimData/` の YAML 複製は Git 管理外の生成物**（issue #785）。
  ゲームは YAML を `KokoSim.Unity.Shell.DataFiles`（Resources の TextAsset）からだけ読む＝ファイル IO で読まない（ブラウザ版で読めない・#1323）。
  並行 PR がマージのたびにバイナリ DLL で衝突していたため外した。**コミットするものは無い**（`git add -f` 禁止。Unity CI が検出する）。
  作るのは `bash tools/sync-engine-dll.sh`。clone 直後は `bash tools/install-git-hooks.sh` が一度回し、以降は
  checkout / pull / rebase の後にフックが engine/・data/ の変化を見て自動で回す。`check-unity-compile.sh` と Unity CI も検査前に作る。
  engine を編集中に Unity で確かめたいときだけ手で回す
- **`determinism-baseline.txt` が rebase で衝突したら手で直さない**。片側を採って rebase を終え、
  `bash tools/regen-determinism-baseline.sh` で作り直してコミットする（2本の PR が両方再生成すると必ず衝突する。issue #785）
  CI 側（`.github/workflows/unity-ci.yml`）は Unity ライセンスの Secret が入るまでスキップされる
