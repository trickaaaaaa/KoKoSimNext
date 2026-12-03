# 設計書25 — 能力の効きの検証（隠し能力の前提）

状態: 段階0＝承認済み（2026-12-02）。段階1（台帳と載せ忘れの検査）・段階2（能力×指標の表）・段階3（期待値と Heavy）・段階4（1球トレースの袋）＝実装済み。段階5〜6は issue #1983〜#1984。

## 0. 目的

設計書24 §13 で、能力を「見える能力」と「見えない能力（成績から読み取る）」に分けると決めた。
見えない能力を足して解決式に組み込むと、次の不具合が画面から見つけにくくなる。

- 能力を足したのに結果にほとんど効いていない
- 上げると意図と逆向きに動く
- 別の補正に上書きされる・打ち消される・頭打ちで消える
- 特定の条件では読まれない
- 二重に効く・一部だけ効きすぎる
- 組み合わせたときだけおかしくなる

この設計書は、**能力を1行足せば「効いているか・どの指標に出るか・向きは正しいか」が自動で検査される仕組み**を定める。
目標は設計書24 §0 と同じ:「能力値が高い＝必ず強い」にはしないが、「能力値が何の意味も持たない」状態にも絶対にしない。
プレイヤーが成績を見て「この投手はなぜ遅いのに三振が取れるのか」を発見できる＝因果が一貫していて、追跡できる状態を保つ。

新しい検査の仕組みは作らない。今ある3つを「能力の台帳」1つで繋ぐ。

| 既にあるもの | 役割 | 場所 |
|---|---|---|
| 能力の掃引 | 能力を1つ振って試合を回す（約42条件・20/80） | `engine/KokoSim.Balance/AbilitySweep.cs`、Heavy `AbilitySensitivityTests` |
| 詳細指標 | 試合の記録から約90指標を計算する（設計書24） | `GameEventFactory`・`MetricCalculator`・`MetricCatalog` |
| 1球トレース | 1球ごとの観測（設計書17） | `PitchTrace`・`trace` コマンド・F1 HUD |

どれも測るだけで解決式を変えないので、統計帯と決定論の指紋は動かない。

## 1. 言葉

| 言葉 | 意味 |
|---|---|
| 能力 | `Player`・`PitcherAttributes`・`PitchSlot` が持つ数値。見える能力も見えない能力も含む |
| 中間の値 | 解決式の途中で計算する量。空振り確率・コンタクトの質・満初速・反応球速・タイミングのズレ・期待打球角度など |
| 指標 | `MetricCatalog` の指標（設計書24）。プレイヤーが成績画面で見るもの |
| 主指標 | その能力が動かすはずの指標。見えない能力なら「プレイヤーが読む手がかり」になる指標 |
| 揺れ | 同じ能力でも試合ごとの運で出る差。検査は「揺れの何倍動いたか」で判定する |

## 2. 汎用にするための作り

### 2.1 能力の台帳（AbilityCatalog）を単一ソースにする

`engine/KokoSim.Engine/Players/AbilityCatalog.cs`。能力1つ＝1行。

| 項目 | 中身 | 例 |
|---|---|---|
| Id／表示名 | 掃引・yaml・トレースで共通の名前 | `discipline`／選球眼 |
| 見える・見えない | `AbilityVisibility(Shown/Hidden)` | 弾道・選球眼は Hidden（#1914 実装済み。画面側の判定は `AbilityKinds.IsHidden` で、台帳の Hidden と一致をテストで固定） |
| 対象 | 全員／捕手／投手／バッテリー | 全員 |
| 単位と水準 | Lv（20/35/50/65/80、極端は表示1/99）／km/h／有無 | Lv |
| 当て方 | `Func<Player, double, Player>` | `(p, v) => p with { Discipline = Disp(v) }` |
| 入口 | どの効きを通るか（打撃／守備／外野守備／肩／走塁／投球／通さない） | 打撃 |

- 今の `AbilitySweep.Conditions` のうち能力の行は、台帳から作る。
- 台帳に無い「場面」だけ掃引側に残す（走力80の走者での盗塁、変化球の本数、バッテリーの相性）。
- 特殊能力の行は、手書きをやめて `Skill` の定義から作る（できるかは段階1で確かめる）。
- 画面は台帳を読まず、engine の `AbilityKinds.IsHidden`（弾道・選球眼）で表示を切り替える（#1914 で決定）。台帳の Hidden と食い違えば `AbilityCatalogCoverageTests` が赤くなる。性格・投手センスは別の経路（見極めの見立て）で出すので対象外。

### 2.2 載せ忘れをテストが知らせる（日常ループ）

`CoefficientsDefaultsConsistencyTests` の除外リストと同じ流儀。

- `Player`・`PitcherAttributes`・`PitchSlot` の数値のプロパティは、**台帳に載っているか、理由つきの除外リストに載っているか**のどちらか。
  新しい能力のプロパティを足して台帳に書かなければ赤。
  除外の例: `SelfGrowthJitter`（試合で効かない）、`BuntSuccessBonus`・`ChanceHitFactor`（性格から焼き込む値）、`InjuryResistance`。
- 台帳の能力は、yaml に**指標の期待が1つ以上あるか、`known_defects` に載っているか**のどちらか（段階3で有効にする）。
- yaml の Id は台帳に実在する（今の `AbilitySensitivityTargets_AreBoundToKnownConditions` を広げる）。
- この設計書の §4 に、台帳の全 Id の節がある。

### 2.3 期待・組み合わせ・健全範囲は yaml に書く

`data/balance-targets.yaml` の `ability_sensitivity` を広げる。コードは触らない。

```yaml
abilities:
  discipline:
    offense: { expect: up, min_runs: 0.5 }      # 今のまま
    metrics:                                    # 足す。キーは MetricCatalog の Id
      C3:  { expect: down, min: … }             # O-Swing%
      A16: { expect: up,   min: … }             # BB%
pairs:                                          # 組み合わせ。足すのは1行
  - { a: contact, b: power }
extremes:                                       # 極端な値での健全範囲
  batting_average: { min: …, max: … }
```

指標は `MetricCatalog` から取るので、新しい指標を足せば表の列に自動で出る。
`min` は段階2の実測を見てから入れる（今の `min_runs` と同じく、実測の約半分）。

### 2.4 期待を書かなくても効く検査

台帳の能力すべてに、期待の有無と関係なく次を掛ける。

| 検査 | 赤になる条件 |
|---|---|
| 無効化 | 20→80 で、得点と全指標のどれも揺れの3倍を超えて動かない（数十個の指標のどれか1つでも動けば通すので、実質は「結果がまったく同じ」だけを捕まえる粗い網。弱い効きは指標の期待の最小幅・段の逆転が見る） |
| 極端な値 | 表示1／99 で健全範囲を外れる・例外が出る・試合が終わらない（段階5） |
| 段階の逆転 | 期待を書いた指標が、隣り合う段で期待と逆向きに揺れの3倍を超えて動く（どちらかの段に揺れが無い指標は比べない） |

新しい能力は、台帳に1行足しただけで表に出る。主指標が分からないうちは、表を見てから期待を書けばよい。

段階3の実装（2026-12-02・#1981）:

| 検査 | テスト | 測り方 | 既知の不具合の書き方（known_defects の side） |
|---|---|---|---|
| 得点の向き（今まで） | `AbilitySensitivityTests` | 2点（20/80）・1000試合 | `offense`／`defense` |
| 指標の向きと最小幅 | 同上 | 同じ実測に指標を足しただけ（試合数は増えない） | `metric:<指標Id>` |
| 無効化 | 同上 `EveryCatalogAbility_MovesSomething` | 同上 | `inert` |
| 段の逆転 | `AbilityLadderTests`（CI は単独シャード `ability-ladder`） | 5段・500試合（指標の期待がある能力だけ） | `ladder:<指標Id>` |
| 期待の書き忘れ | `AbilityCatalogCoverageTests`（日常ループ） | — | — |

段の逆転のしきい値は 2σ から 3σ に上げた（#2000）。期待のある指標33個×隣り合う段4つ＝132回の比較を片側2σで判定すると、
σが10組の見積もり（t分布・自由度9）なので1回あたり約3.8%＝1回の実行で5件ほどが偶然で超える（効きの小さい期待は1段の動きが揺れの中）。
3σなら約0.7%で、「動いた」の基準（`MovedZ`・無効化・表）とそろう。両端の差で絞る案や1つ飛ばしの案は、効きの小さい指標を丸ごと見なくなる・段の数が減るので採らなかった。

known_defects の side は `offense`／`defense`／`inert`／`metric:<指標Id>`／`ladder:<指標Id>` のどれかで、その能力の期待に実在する Id でなければならない
（`AbilitySweep.KnownDefectProblems`・日常ループ。書き間違いは外し忘れとして永久に検出されないため）。期待の書き忘れ検査（`AbilityCatalogCoverageTests`）は、
known_defects のうち `inert` だけを「理由」として数える（得点の向きの既知の不具合は、指標の期待を書かない理由にならない）。

**無効化の検査から外す能力**は yaml の `inert_exempt` に理由つきで書く。理由は3種類に限る:
① 均一チームでは効く状況が無い（効く場面＝`AbilitySweep.Scenes` で測る。例: 盗塁は `steal_fast`）、
② 効きが1000試合の揺れより小さい（例: 走塁・投手センス）、
③ 効きが指標に無い量に出る（継投の回数・失策の個数）。
②は「弱い」という事実の記録なので、意図どおりかを決める issue を立てる（投手センスは #1989）。

`min` は Heavy と同じ測り方（`ability-sweep --metrics --steps 2 --games 1000 --seed 42`）の実測の約半分にした（今の `min_runs` と同じ流儀）。
相手チームも書き換える場面は `Condition.OpponentPrelude` で作る（例: `pitcher_sense_vs_runners`＝相手に走力80・盗塁80の走者）。

### 2.5 1球トレースは名前つきの値の袋にする

`PitchTrace` に能力ごとの項目を足していくと、能力が増えるたびに型・JSON・HUD を触ることになる。代わりに2つの袋を持たせる。

- 入力の袋: その球の実効能力（打者・投手）。名前→値。
- 途中の袋: 解決式の中間の値。名前→値。

解決式の側は、値を計算した所で1行足すだけ（`TraceBag.Add(名前, 値)`）。型・JSON の出力・`trace-diff` の集計は袋を回すので触らない。
トレースがオフのときは袋を作らない（今の「既定オフ・帯不変」を保つ）。袋に入れるのは乱数を使わない値と、解決済みの値の写しだけ。

**実装（段階4・issue #1982）**: 袋は `TraceBag`（`engine/KokoSim.Engine/Debugging/DebugTrace.cs`・追加順・同名は置き換え）で、`PitchTrace.Inputs`／`PitchTrace.Mids`。
JSONL では球の行の `in`／`mid` に、袋の名前をそのままキーにして出す（空なら出さない）。組むのは `AtBatSession.RecordPitch`
（`TraceInputs`／`TraceMids`。`CaptureTrace` のときだけ）。`trace --ability <id>=<値>`（複数可）は `AbilityCatalog.Get`／`AbilitySweep.UniformTeam`／`Mutate` で
遠征校（先攻）にだけ能力を当てた均一チームを作り、地元校（全員50）は同じトレースの中の対照になる（`--scenario` とは併用できない）。
`trace-diff` は `in`／`mid` の名前ごとの平均を A／B で並べる。

袋の名前（入力は `AbilityCatalog` の Id に合わせる。値は試合の中の実効の値＝効き・調子・スキル・疲労などを通した後）:

| 袋 | 名前 | 中身 |
|---|---|---|
| in | `contact`／`power`／`launch`／`discipline` | その球の打者の実効の能力（`BatterAttributes`・物理Lv） |
| in | `pitcher_stuff` | ストレートのときだけ。投げた球の球威（`PitchSlot.Power`・実効） |
| in | `pitcher_sharpness` | 変化球のときだけ。投げた球のキレ（`PitchSlot.Sharpness`・実効） |
| in | `pitcher_control` | 実効の制球 |
| in | `pitcher_velocity` | 実効の最速 km/h（疲労・調子を通した天井。反応への効きはここに入らず `reaction_kmh`） |
| mid | `reaction_kmh` | 反応球速（`PitchPlan.ReactionKmh`）。ピッチアウトでもこれだけは載る |
| mid | `whiff_p` | 空振り確率（`ContactModel.WhiffProbability`）。**その球を振ったとしたら**の値＝見送った球にも載る |
| mid | `timing_offset_mean` | タイミングのズレの平均（`ContactModel.TimingOffsetMean`） |
| mid | `mean_launch_angle` | 期待打球角度（`BattingCoefficients.MeanLaunchAngle`） |
| mid | `contact_quality` | コンタクトの質（`BattedBall.ContactQuality`）。通常のコンタクトで打球が出た球だけ |
| mid | `max_exit_kmh` | 満初速（`BattedBall.MaxExitVelocityKmh`）。同上 |

`whiff_p`・`timing_offset_mean`・`mean_launch_angle` は「その球を振ったら」の純関数の値を全部の球に載せる。球ごとの条件が揃うので `trace-diff` の平均を比べられる
（スイングした球だけの平均にすると、選球眼の違いで振る球そのものが変わる＝選択の偏りが入る）。

### 2.6 新しい能力を足すときにやること（この作りが出来たあと）

1. `Player`（または `PitcherAttributes`）にプロパティを足し、解決式で読む。効きの入口を通す（不変条件1）。途中の値を計算した所でトレースに1行。
2. 台帳に1行。
3. `ability-sweep --metrics --only <id>` で表を見る。どの指標も動かなければ 1 に戻る。
4. yaml に期待を書き、この設計書の §4 に節を足す。

2 と 4 を忘れると日常ループが赤くなる。掃引・レポート・Heavy のテスト・トレースの型・CI は触らない。

決まりとしての手順と「増やすことを目的にしない」は `.claude/rules/ability-verification.md` に置く。

## 3. 検査の体系（段階ごとに1 PR）

| 段階 | 中身 | 判定 |
|---|---|---|
| 0 | この設計書と決まり | — |
| 1 | 台帳を作り、掃引の条件を台帳から作る。載せ忘れの検査 | 置き換えの前後で掃引の数字が1つも変わらない |
| 2 | 掃引の試合を `GameEventFactory`→`MetricCalculator` に通し、能力×指標の表を出す（`ability-sweep --metrics`）。水準を5段に | 測るだけ |
| 3 | yaml に指標の期待を載せ、Heavy で見張る | §2.4 と主指標の向き・最小幅（#1981） |
| 4 | 1球トレースの袋。`trace --ability discipline=80` で能力を指定して回す | 結果が変わらないこと（既存の指紋テスト）（#1982） |
| 5 | 組み合わせ（`pairs:` の四隅）と極端な値（`extremes:`） | 相手が強い側でも向きが変わらない・効きが大きく縮まない（#1983） |
| 6 | 読み取りやすさの表（何球・何打席で読めるか、ほかの能力と混ざらないか） | 隠す能力を選ぶ材料。ここで初めて「次に何を隠すか」を決める（#1984） |

段階2のレポート（`ability-sweep --metrics`・`AbilityMetricMatrix.Report`）に出すもの:

- 能力（行）×指標（列）。20→80 の差を揺れの何倍かで出す。
- 5段の並び（単調か、途中で頭打ちか）。
- 指標（行）ごとに、効いている能力の順。
- 主指標の差が揺れを超えるのに要る球数・打球数・打席数の目安。

段階2の作り（実装済み）: 能力を変えたチームの全員に同じ `SourceId` を振り、チームを1人の選手として `MetricCalculator` に通す
（試合エンジンは SourceId を記録の名前付けにしか使わない＝試合は変わらない・`AbilityMetricMatrixTests` が見張る）。
揺れは試合を10組に分けた組ごとのばらつきから見積もる。最大値の指標（Max EV・最高球速）はこの方法で揺れを見積もれないので表から外す。

フルゲームで測る（打席単位にしない）。効きの縮小・調子・スキル・重圧を掛ける `GameEngine.BuildEffectiveMatchup` を通らないと、
「特定の条件で能力が読まれない」を見逃すため。

段階1で分かった測り方の注意（2026-12-02）:

- **50 の段は基準のセルを使い回さず、ほかの段と同じく書き換えたチームで測る**。能力によっては「ちょうど50なら乱数の引き方を変えない」
  分岐がある（例: 投手センス・捕手リードの変化球の重み付け抽選 `PitchPlan.cs:181`＝決定論ベースラインを守るため）。50 だけ別の試合になり、
  5段の並びが 50 で跳ねて見える。差（20→80）の判定はどちらも書き換えた側どうしなので影響しない。
- **均一チームでは起きない状況がある**。投手センスの球種の選び方はストレートと変化球の強さに差があるときだけ効き、盗塁の読み・牽制は
  誰も盗塁しない均一チームでは出番が無い。台帳の能力で 20 と 80 が1ビットも同じになったら、まず場面を疑い、掃引の場面
  （`AbilitySweep.Scenes`）に「その能力が効く状況」を足す。
- **性格の軸は「50 かどうか」で試合が変わる**。性格タイプが「普通」の選手は結束の顔ぶれに数えない（`Cohesion.cs:178`・Q57）ので、
  勤勉さを 50 から動かすだけで結束が変わる。20 と 80 は同じ結果になる。

## 4. 能力ごとの節

各能力について、読む場所・中間の値・主に動くはずの指標と向き・頭打ちになる所を書く。
「主指標と向き」は 2026-12-02 にオーナーが承認した（§7 判断1）。`min` は段階2の実測を見てから入れる。
向きは「能力を上げると」の向き。↑＝増える、↓＝減る。指標の Id は `MetricCatalog`。

行番号は 2026-12-02 時点。コードを動かしたら直す。

### 4.1 打撃

#### contact（ミート）— 入口: 打撃（`ToBatter`）

| 経路 | 読む場所 | 中間の値 | 向き |
|---|---|---|---|
| 空振り | `ContactModel.WhiffProbability`（ContactModel.cs:42） | 投打差 = 球威 − 0.030×(C−50) を tanh で飽和 | 空振り↓ |
| 打球の質 | `ContactModel.Resolve`（:198） | 質 = 基準 + 傾き×(C−50) + 投手側 + 揺れ、[0.05, 上限] で切る | 質↑ → 初速↑ |
| 角度の締まり | `Resolve`（:212） | 角度σ × max(下限, 1 − 傾き×(C−50)) | 角度の散らばり↓ |
| タイミング | `ContactModel.TimingOffsetMean`（:149） | ズレの平均 − 傾き×(C−50) | ズレ↓ → 方向だけ（初速には効かない） |

- 主指標（案）: C4 Contact% ↑、C7 SwStr% ↓、A17 K% ↓、B13 Exit Velocity ↑、A12 打率 ↑
- 頭打ち: 空振りの tanh（投打差が大きいと効きが縮む）、質の上下限。
- 実効値を動かすもの: 調子・当日の出来、スキル、重圧×精神力、主将、伝令、勢い、エンドラン、打撃姿勢、速球打ち・変化球打ち（`GameEngine.BuildEffectiveMatchup` GameEngine.cs:2978〜）。
- 角度の散らばりに2経路で効く（質の項 `1+(1−q)` と締まりの項 `LaunchAngleSigmaPerContact`）。締まりの項は「ミートは安打・パワーは本塁打」の分業のために足した意図的な経路（BattingCoefficients.cs:290 付近）。下限0.6 は物理ミート90で当たるが、効き0.50 の後の範囲（約29〜78）では届かない（§7 判断3）。

#### power（パワー）— 入口: 打撃

| 経路 | 読む場所 | 中間の値 | 向き |
|---|---|---|---|
| 満初速 | `ContactModel.Resolve`（:207） | 満初速 = 切片 + 0.50×P | 初速↑ |

- 主指標（案）: B13 Exit Velocity ↑、B5 Barrel% ↑、A14 長打率 ↑。B1 Hard% は満初速との比なので**動かないのが正しい**（設計書24 §3）。
- ポップフライの初速は固定値で、パワーは効かない（:245）。
- 物理以外: 采配AIの閾値、DH・投手交代の打撃平均。

#### launch（弾道）— 入口: 通さない（「型」扱い・設計書21）

| 経路 | 読む場所 | 中間の値 | 向き |
|---|---|---|---|
| 角度の中心 | `BattingCoefficients.MeanLaunchAngle`（BattingCoefficients.cs:419）を `Resolve`（:222）で読む | 期待打球角度（−5°〜26°の線形） | 角度↑ |

- 主指標（案）: B15 Launch Angle ↑、B7 FB% ↑、B6 GB% ↓
- 間接: 角度は引っ張り（`LaunchAnglePullDeg` :426）とポップフライ判定にも効く。
- 設計書24 §13 で表示を消すと決めた（#1914）。

#### discipline（選球眼）— 入口: 打撃

| 経路 | 読む場所 | 中間の値 | 向き |
|---|---|---|---|
| ゾーン外の追いかけ | `BatterDecision.SwingProbability`（BatterDecision.cs:69） | ゾーン外のスイング確率 − 傾き×(D−50) | ゾーン外を振る↓ |
| ゾーン内のスイング | 同（:61） | ゾーン内のスイング確率 + 傾き×(D−50) | ゾーン内を振る↑ |
| バントの見送り | `BuntResolver.TakeProbability`（BuntResolver.cs:393） | — | — |

- 主指標（案）: C3 O-Swing% ↓、C2 Z-Swing% ↑、A16 BB% ↑
- 「見極め」＝ストライクとボールを見分ける力。ボール球を振らないだけでなく、ストライクは振る（初期実装から・§7 判断2）。ゾーン内の効きはゾーン外の3分の1。
- 頭打ち: スイング確率は最後に [0.02, 0.98] で切る（:87）。
- 設計書24 §13 で表示を消すと決めた（#1914）。O-Swing% は球が分母なので読みやすい。

#### bunt（バント）— 入口: 打撃

- 読む場所: `BuntResolver`（:59, :120, :277）。成功率は [0.05, 0.98] で切る。
- 主指標（案）: 犠打の成功率 ↑（`MetricCatalog` に無い。掃引の `SacrificeBunts` で見る）

### 4.2 走塁

#### speed（走力）— 入口: 走塁

- 打者走者の一塁到達（`BatterAttributes.SpeedToFirstMps` → `FieldingResolver.BatterToFirstSeconds`）、野手の守備範囲と走者の速さ（`SprintSpeedMps`）、併殺・野選の確率（`BaserunningModel.cs:980, :991`）。
- 主指標（案）: A20 BABIP ↑（打者）、攻撃と守備の両方で得点（今の yaml のまま）

#### steal（盗塁）・baserunning（走塁）— 入口: 走塁

- 盗塁: `StealResolver.cs:106`、`StealReadModel.cs:22`、`PickoffResolver.cs:16`。
- 走塁: `HomePlayResolver.cs:104/562`、`BaserunningModel.cs:502`、`FlyReadModel.cs:42`。
- 主指標（案）: A25 盗塁成功率 ↑（steal）。baserunning は得点だけ。
- 注意: `BaserunningModel.cs:689` だけ `AbilityEffect.Phys()` で効きの縮小を通っていない（§6）。

### 4.3 守備

守備の能力は打者・投手の指標に直接は出ない（`MetricCatalog` の守備は A26 失策数だけ）。主指標は相手の得点と、相手の BABIP・失策で見る。

| 能力 | 入口 | 読む場所 | 主指標（案） |
|---|---|---|---|
| arm（肩） | 肩（1.0） | `FielderAttributes.ThrowSpeedMps` | 相手得点 ↓ |
| throw_accuracy（送球精度） | 守備／外野守備 | 散布σ（下限4cm）、前進捕球の減点（FieldingResolver.cs:550） | 失策 ↓ |
| fielding（守備） | 守備／外野守備 | 反応遅延、握り替え、内野の守備半径（上下限あり）、もたつき | 相手の BABIP ↓、相手得点 ↓ |
| catching（捕球） | 守備／外野守備 | 捕球エラー（FieldingResolver.cs:1444ほか）、捕逸・振り逃げ | 失策 ↓ |

外野手の守備3能力は表示70より上を半分に寝かせる（`OutfieldDefenseTopKnee`）。

### 4.4 捕手

#### catcher_lead（リード）— 入口: 投球

| 経路 | 読む場所 | 向き |
|---|---|---|
| 球威の上乗せ | `PitchSelection.Select`（PitchPlan.cs:136） | 球威↑ → 空振り↑ |
| 球種の選び方 | `ChoosePitch`（:164） | 投手の強い軸へ寄せる |
| 盗塁の読み | `StealReadModel.cs:33` | — |

- 主指標（案）: 投手側の PC7 SwStr% ↑、相手得点 ↓
- 読むのは `Player.Lead`（GameEngine.cs:999 と StealReadModel.cs:33）。`FielderAttributes.Lead` は #1986 で消した（§6）。
- バッテリーの相性で上下する（`BatteryChemistry.ApplyToLead`）。

#### catcher_arm・catcher_catching

捕手の肩は盗塁阻止、捕球は捕逸・振り逃げ。主指標は相手の盗塁成功率 ↓（`known_defects` に #838）。

### 4.5 投手

#### pitcher_velocity（最速 km/h）— 入口: 投球（反応だけ寝かせる・設計書21）

速さが**6経路**に効き、そのうち1つは向きが逆。

| 経路 | 読む場所 | 向き（投手から見て） |
|---|---|---|
| 球威 | `ArmStuff(反応球速)`（PitchPlan.cs:135） → 空振り | 空振り↑ |
| タイミング | `TimingOffsetMean`（反応球速） | 差し込む → 方向だけ |
| 打球の質 | `PitcherContactQualityBias`（ContactModel.cs:131・反応球速） | 当たれば強い打球（本格派の代償） |
| 変化量の割引 | `BreakDeceptionFactor`（実球速・:68） | 遅い投手ほど変化の欺瞞が割り引かれる。基準以上は1.0で頭打ち |
| 弾道 | 実球速 → 飛翔時間・誘発変化量 | **速いほど変化量が小さい**（逆向き） |
| バント | `BuntResolver.VelocityPenalty` | バントしにくい |

- 主指標（案）: E1 Velocity ↑、PC7 SwStr% ↑、D9 K% ↑、B13 被打球の初速 ↑（代償）
- 今の最速の梯子（6段・単調）を、ほかの能力にも広げるのが段階2。

#### pitcher_control（制球）— 入口: 投球

| 経路 | 読む場所 | 向き |
|---|---|---|
| 狙いの散らし | `PitchSelection.Select`（PitchPlan.cs:86） | 高いほど隅を狙う |
| 投球の散布 | `ControlScatter.Sample` | 散布↓ |
| 打球の質 | `PitcherContactQualityBias`（:134） | 芯を外させる |
| 暴投 | GameEngine.cs:1856 | 暴投↓ |

- 主指標（案）: D15 BB/9 ↓、PC4 被 Contact% は保留、B13 被打球の初速 ↓
- PC9 Zone% は向きを決めない（狙いが隅へ寄るので、上がるとは限らない）。

#### pitcher_stuff（ストレートの球威 = `PitchSlot.Power`）・pitcher_sharpness（変化球のキレ = `PitchSlot.Sharpness`）— 入口: 投球

- 球威: `PitchSpinModel.FastballSpin`（+rpm/pt）→ 誘発変化量（ホップ）。
- キレ: `PitchSpinModel.DeviationScale`（g = max(0, 1+傾き×(S−50))）→ ストレートからの外れ。
- 変化量は `PitchDeception.BreakM` を通って、空振り・追いかけ・打球の質・タイミング・角度に効く。
- 主指標（案）: E9 Pitch Movement ↑、PC7 SwStr% ↑、PC3 被 O-Swing% ↑（キレ）、B6 被 GB% ↑（縦に落ちる球）
- **「球威」という言葉が2つの意味で使われている**。能力の `PitchSlot.Power`（ストレートの回転）と、毎球の中間量 `PitchPlan.Stuff`（反応球速＋リード）。この設計書では前者を「球威」、後者を「球威スコア」と書く。

#### pitcher_stamina（スタミナ）— 入口: 通さない

- `PitchingFatigue.Drops/Effective`（球速の天井と制球を落とす）、`ShouldRelieve`（継投）。
- 主指標（案）: 継投の回数 ↓、相手得点 ↓

### 4.6 精神・性格

| 能力 | 入口 | 効く所 | 主指標（案） |
|---|---|---|---|
| mental（精神力） | `Phys` だけ（縮小なし） | 重圧の倍率。打者はミートだけ、投手は制球だけ。重圧0の場面では効かない | 得点（今の yaml のまま・弱い） |
| condition（調子） | 通さない | 調子・当日の出来（`FormModel.ApplyBatter/ApplyPitcher`）。打者はミート・パワー、投手は球速・制球 | 得点（今の yaml のまま） |
| receptiveness・diligence・selflessness | — | 設計書23 | 得点（今の yaml のまま） |

### 4.7 隠し能力（既にあるもの）

| 能力 | 効く所 | 主指標（案） |
|---|---|---|
| pitcher_sense（投手センス） | 球種の選び方（PitchPlan.cs:111）、盗塁の読み、牽制 | 相手の盗塁成功率 ↓、相手得点 ↓。段階1で台帳に足した（それまで掃引に無かった） |

投手センスの実測（段階1・2026-12-02・1000試合×seed42）: 均一チームでは 20 と 80 が1ビットも同じ（効く状況が無い）。
ストレート70・変化球30の投手の場面（`pitcher_sense_lopsided`）では相手得点 −0.11（1条件の揺れ ±0.10）＝向きは正しいが揺れと同じ大きさ。
盗塁の読み・牽制は均一チームで盗塁が起きないので未測定。見えない能力としての読み取りやすさは段階6で見る。

### 4.8 将来の候補（まだ無い）

| 候補 | 考えられる効き先 | 注意 |
|---|---|---|
| スイングの速さ（オーナー案・2026-12-02） | 打球初速（満初速）、差し込まれにくさ（タイミング） | パワー（満初速）と同じ経路に足すと二重に効く。パワーとの分け方（例: パワー＝満初速の天井、速さ＝タイミングと初速の出しやすさ）を先に決め、§2.6 の手順で足す。主指標の候補は B13 Exit Velocity・B10 Pull%・速球に対する C4 Contact% |

## 5. 指示との対応

オーナーが別に用意した品質保証の指示（17項目）との対応。指示の能力名（Swing Speed・Release Deception・Fatigue など）は例なので、実在の能力に読み替えた。選手の疲労は廃止済み（投手の試合内の消耗だけ残る）。

| 指示 | 既にあるもの | この設計書で足すもの |
|---|---|---|
| 1〜3 因果・中間パラメータ・向き | 二層構造（不変条件1）、効きの入口（設計書21） | 台帳＋§4 |
| 4 デバッグ用の詳細ログ | `PitchTrace`・`trace`・F1 HUD（設計書17） | §2.5 の袋 |
| 5 単項目の感度テスト | `ability-sweep`（20/80） | 指標の列と5段 |
| 6 極端な値 | なし | `extremes:` |
| 7 無効化の検出 | 得点でだけ | §2.4（期待が無くても全指標で） |
| 8 逆方向の検出 | 得点でだけ | 主指標の向き・段階の逆転 |
| 9 二重適用・上書き | なし | §4 に経路を全部書く＋組み合わせ |
| 10 感度分析 | なし | 指標ごとに効いている能力の順 |
| 11 大量シミュレーション | `simulate`／`simulate-games`／Heavy | 足さない |
| 12 異常値の検出 | `balance-targets.yaml` の帯 | 極端な選手での健全範囲 |
| 13 必須手順 | なし | §2.2 の検査＋`.claude/rules/ability-verification.md` |
| 14 プレイヤー向けと開発用の分離 | 設計書24 §13・設計書17 | 台帳の「見える・見えない」 |
| 15・16 効かない能力を作らない／増やすことを目的にしない | なし | 無効化の検出＋決まり |
| 17 設計思想 | 設計書24 §0・§13 | §0 |

## 6. 調べている途中で見つかった疑わしい箇所

コードを読み直して確かめたもの。小さな不具合4つは #1986 で直した（表の各行に記す）。

| 箇所 | 中身 |
|---|---|
| `BaserunningModel.cs:689` | 単打で一塁走者が三塁を狙う判定の、`home == null` の経路（単体テスト・純テーブル経路）だけ `AbilityEffect.Phys()` で、走塁の効きの縮小を通っていない。試合の本流（`home != null`）は通っているかを確かめる。**直した（#1986）**＝`Running` に揃えた |
| `FielderAttributes.Lead` | `ToFielder` が埋めるが、どこからも読まれていない。リードは `Player.Lead` を直接読んでいる。**直した（#1986）**＝フィールドと `ToFielder` の1行を消した |
| `PitchTrace.ActualKmh` | 中身が `PlanVelocityKmh` と同じ値（AtBatSession.cs:729）。**直した（#1986）**＝設計書17・`DebugTrace.cs` に「同じ値」と明記し、`trace-diff` の「実球速」行を消した（JSONL の `act.kmh` は互換のため残す） |
| `PitcherAttributes.cs:129` のコメント | 「ability_effect（cq_per_kmh 等）」とあるが、そのキーは `ability_effect` に無い。実体は `batting.contact_quality_per_kmh`。**直した（#1986）** |
| 生の Lv を読むコードの見張り | 静的な検査が無い。不変条件1は動的な検査（`AbilityScaleLeakTests` 等）でしか守られていない |

## 7. 判断事項（2026-12-02 オーナー決定）

| # | 問い | 決定 |
|---|---|---|
| 1 | §4 の「主指標（案）」と向きでよいか | よい。`min` は段階2の実測を見てから入れる。将来スイングの速さを隠し能力に足すかもしれない（§4.8） |
| 2 | 選球眼がゾーン内のスイングを増やすのは意図どおりか | 意図どおりとして残す。初期実装からの式で、「見極め」＝ボール球を振らずストライクは振る。消すと選球眼の高い打者がただ受け身になり、帯も動く。期待は Z-Swing% ↑ |
| 3 | ミートが角度の散らばりに2経路で効くのは意図どおりか | 締まりの項は分業（ミート＝安打）のために足した意図的な経路なので、二重計上の不具合ではない。段階2の表で、ミートの5段で打球角度の散らばりと本塁打率が頭打ち・逆転していないかだけ確かめる |
| 4 | 守備の指標を `MetricCatalog` に足すか | 今回は足さない。得点・BABIP・失策で見る |

### 7.1 段階2の表で見つかった効き方の未決事項（2026-12-02）

OPEN-QUESTIONS Q72〜Q74 に置いた。

| # | 問い | 状態 |
|---|---|---|
| Q72（#1987） | 球威とキレが空振り率・三振率にほとんど出ない | 段階6（#1984）の表を見てから決める |
| Q73（#1988） | 制球は 50 より上の伸びが小さい | 決着: 50 より上を強める（#1988） |
| Q74（#1989） | 投手センスの試合への効きが揺れと同じくらい | 盗塁の場面で先に測る（#1981）→ それから決める |

判断の要らない不具合（§6 の4つ）は #1986、掃引していない特殊能力は #1990。

