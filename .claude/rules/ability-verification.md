---
paths:
  - "engine/KokoSim.Engine/Players/**"
  - "engine/KokoSim.Engine/Match/**"
  - "engine/KokoSim.Balance/AbilitySweep.cs"
  - "engine/KokoSim.Balance/GrowthShape.cs"
  - "engine/KokoSim.Engine/Season/TrainingMenu.cs"
  - "data/coefficients.yaml"
  - "data/skills.yaml"
  - "data/balance-targets.yaml"
  - "docs/design/design-25*"
---
# 能力の効きの検証（設計書25）

能力・補正・解決式を足したり変えたりするときに従う。目的は「効いていない／逆向き／効きすぎ／組み合わせで消える」を
画面より先にテストで見つけること。

## 新しい能力を足すときの手順（順番を守る）

1. **意味・影響する結果・向き・中間の値を先に決める**。設計書25 §4 の形で節を書く（読む場所・中間の値・主指標と向き・頭打ち）
   - **育ち方も決める**: 「生まれつき／専用の練習／実戦」のどれで伸びるか（設計書25 §4.8）。既存メニューの副効果に足さない
     （見える能力と一緒に伸びて丸い選手しかできず、成績からも読み分けられなくなる）
2. `Player`（または `PitcherAttributes`）にプロパティを足し、解決式で読む。効きの入口を通す（不変条件1）
   - **隠し能力（#2043 の子）はプロパティを足さない**。定義表 `HiddenTraitCatalog.All` に1行足し（設計書25 §2.7）、σ・打ち切りを
     `data/coefficients.yaml` の `roster:` と C#既定の両方に置き、解決式は `Hidden.Get(定義)` で読む。生成・セーブ・写し・指紋・台帳は表から回る
     （セーブの版数は上げない）。項は**平均の選手で0になる形**にする（物理量は値そのもの・Lv は `effect(Lv) − effect(平均)`）
3. 中間の値を計算した所で、1球トレースの袋に1行入れる（設計書25 §2.5）。入力の能力は `AtBatSession.TraceInputs`、
   途中の値は `AtBatSession.TraceMids` に `.Add("名前", 値)` を1行（乱数を使わない値・解決済みの値の写しだけ。`CaptureTrace` のときだけ呼ばれる）。
   名前は台帳の Id に合わせる。`trace --ability <id>=<値>` で入力の袋に出ること、`trace-diff` の表に出ることを確かめる
4. 能力の台帳（`AbilityCatalog`）に1行。極端な値（`ExtremeLow`／`ExtremeHigh`）は、Lv の能力なら既定（表示1／99）のまま。
   物差しの外の値（弾道・性格）・km/h・調子のように値域が違うものは `A(...)` に `extremeLow:`／`extremeHigh:` を渡す
   （`AbilityExtremeTests` が表示1／99 になることを見張る。全能力の極端な値は `ability-sweep --extremes` と Heavy が自動で回す）。
   台帳に足すと、試合結果の指紋の **"varied" カードの50行だけ**が変わる（能力をばらばらにした見張り用のカード・issue #2711）＝
   `bash tools/regen-determinism-baseline.sh` で作り直す。ほかの6カードの行が変わったら、それは回帰。1試合の中では効かない能力なら
   `VariedCardCoverageTests` の除外に理由を書く
5. `ability-sweep --metrics --only <id>` で表を見る。**どの指標も動かなければ手順2に戻る**
6. `data/balance-targets.yaml` の `ability_sensitivity.abilities.<id>.metrics` に指標の期待を書く。`min` は
   `ability-sweep --metrics --steps 2 --games 1000 --only <id>` の実測の約半分。均一チームでは見えない能力だけ、`inert_exempt` に理由を書く。
   変化球だけ・高めだけに効く能力は、切り口で絞ったキー（`PC7@G16`・`PB13@G18.High`。設計書24 §8.3）を主指標にする
   （理由は3種類だけ＝設計書25 §2.4）。効く状況が要るなら `AbilitySweep.Scenes` に場面を足す（相手を書き換えるなら `opponentPrelude`）
   効かないはずの所（例: 変化球だけに効く能力の対ストレートの指標）は `{ expect: invariant, max_abs: … }` で書く
   （20→80 の差の絶対値の上限・揺れの5倍以上で漏れの大きさ以下。設計書25 §2.3・issue #2119）
7. **育成の相関を見る**（設計書25 段階7・issue #2065）: `growth-shape --years 3 --seed 42 --report out/growth-shape.md` で、
   新しい能力がほかの能力と卒業時に強く相関していないか（§3 の見張り・`growth_shape.correlation_watch`）、尖った型
   （`growth_shape.archetypes`）が残っているかを見る。新しい能力に練習メニューを足したら、その能力を使う尖った型を yaml に1行足す。
   見張りは今は表示のみ（閾値は実測を見て監督と決める）。足し終えたら `correlation_watch.baseline` には**載せない**（後から足した能力として見張り続ける）

**テストが無い状態で「実装完了」と言わない**。台帳と期待を書き忘れると日常ループが赤くなる（設計書25 §2.2）。

組み合わせで消える・向きが変わるおそれがある能力（同じ結果に2つの能力が効く・相手の能力で効きが変わる）は、
`ability_sensitivity.pairs` に組を1行足す（`opponent:` で相手側に当てる）。判定は向きの変化だけ・縮み方は `ability-sweep --pairs` で見る。

## 足す前に考えること

- **能力の数を増やすこと自体を目的にしない**。「今ある能力では表せない、プレイヤーが結果で見分けられる違いか」を先に問う。
  似た能力に割るより、今ある能力の効き方を直すほうが良いことが多い
- **結果に効かない能力を作らない**（「将来使うかもしれない」で置かない）。隠し能力も、見えないだけで因果ははっきりさせる
- 見えない能力は、**主指標が球・打球を分母にする指標で読めるもの**を選ぶ（設計書24 §13。打席が分母だと控え選手では最後まで読めない）

## 変えるときに見ること

- 1つの能力が複数の経路に効くときは、設計書25 §4 の表に全部書く（二重に効いていないか・向きが混ざっていないかを表で見る）
- `Math.Clamp`・上限・tanh の飽和を足すときは、その能力の5段の並びが頭打ちになっていないかを `ability-sweep --metrics` で確かめる
- 中間の値に向きの逆転がある能力（例: 最速は速いほど変化量が小さい）は、理由を設計書25 §4 に書く

## 帯がずれたとき（係数探しは機械に任せる・issue #2069）

能力を足した・効きを変えた結果、帯（`data/balance-targets.yaml`）の平均が少しずれたら、手で係数を動かして測り直す前に:

1. **前提を確かめる**: `AbilitySensitivityTests`（効いていない・逆向き）が緑であること。赤のまま係数で合わせると不具合を隠す
2. **対応表 `data/calibration-map.yaml` に、その帯を動かす係数があるか見る**。動かしてよい係数・範囲・向きは人が決めて表に書く。
   表に無い係数は動かさない
3. `auto-calibrate` で探す（既定は差分を出すだけ。帯の外の帯だけ探す）:
   `dotnet run --project engine/KokoSim.Balance -c Release -- auto-calibrate --budget-sec 900 --report out/auto-calibrate.md`
   - 時間切れ（終了コード2）なら同じコマンドに `--resume` を付けて続きから（試した値は `out/auto-calibrate-trials.json`）
   - 全部の帯が帯の中（終了コード0）なら `--resume --apply` で YAML と C# 既定へ書く → 一致テスト・指紋の作り直し・Heavy
4. **人に戻す（`needs-human`）のは**: 表に係数が無い／範囲の端でも届かない／帯どうしがぶつかって入らない／確かめで外れた（終了コード3）。
   レポートの表（係数の前後・帯の値の前後・メモ）をそのまま issue に貼る
