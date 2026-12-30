# 設計書15 — 1球単位の試合進行と打席内采配

> 現状の試合進行は **打席単位**（`GameStep.PlateAppearance` の粒度）で、UIが出している「1球ごとのB/S」は
> 打席結果確定後に辻褄合わせで生成した**架空の合成列**（`PitchSequenceSynthesizer`）である。
> 本書は、これを **エンジンが実際に解いている1球ごとの結果** に置き換え、さらに **打席の途中（球と球の間）で采配**（サイン・伝令・牽制・盗塁・敬遠）を挟めるようにする「1球単位化（重）」の設計と段階移行を定義する。
>
> 設計思想の背骨は一言で: **「AtBatを再開可能な投球ステッパに作り替え、`GameStep` に `Pitch` 境界を足す。無指示なら結果は今日と1ビットも変わらない」**。
> 采配（指示）だけが結果を動かし、観測（1球データの露出）は結果を変えない。これは設計書12「観測は試合結果を1ビットも変えない」の采配版である。

関連: design-01（打席解決6段階）, design-09（試合采配・サインは1球ごと無制限）, design-11（敵AI三層）, design-12（詳細プレー表現・観測seam）, design-14（投球ループ内イベント＝暴投/パスボール, 乱数順の既定オフ）。

---

## 0. 決定事項（2026-07-19・本書起票時に確定）

| 論点 | 決定 | 含意 |
|---|---|---|
| **1球データ(PitchRecord)をdigestに含めるか** | **含める** | digest正規化文字列に1球フィールドを追加＝**ハッシュを一度だけ再ベースライン**。決定論ゲート（同シード→同ハッシュ）は維持。得点分布＝統計帯は不変（1球データはRNGから決定論的に導出されるだけ） |
| **敵AI・委任采配を1球粒度に上げるか** | **上げる** | AI/委任 brain が1球ごとに読み合う。**結果が実際に変わる＝統計帯が動く**。帯再校正＋digestカード再ベースラインを伴う（Phase C） |
| **詳細モードの停止粒度** | ~~打席頭のみ＋手動一時停止~~ → **連続自動進行＋クリック中断**（issue #173 → #289 で改定） | ~~進行の自動停止は打席頭~~。**改定（issue #173・2026-07-24）**: 打席頭でも自動停止しない。試合は終局まで**連続自動進行**する。**再改定（issue #289・2026-07-28）**: 中断の入口は「タイム」ボタンではなく**試合画面の任意クリック**で、クリック中断は**伝令を消費しない**（演出停止のみ・エンジン不変）。伝令・選手交代・スキップ・再開は中断ポップアップに集約し、伝令消費はその中の「伝令を送る」だけ（design-09 §4 の注記参照）。UI原則⑦「操作は少なく深く」 |

### 0.1 Q12 残未決の解決（2026-07-19・追決定）

| 論点 | 決定 | 反映 |
|---|---|---|
| **Q12-1 弾道を判定に噛ませるか** | **将来 Phase E で噛ませる**（今は観測専用） | §6 に Phase E を追加。B〜D は弾道=観測専用で帯不変、E で弾道→swing/contact判定に接続＝**全帯再校正**。不変条件#1（二層構造）への最終的な忠実化 |
| **Q12-2 手動停止の割り込み口** | **全球で采配ショートカット常駐**（→ issue #173 で「タイム中断中に設定」へ整理 → **issue #289 で SignPad 化**） | 進行は自動停止しない（issue #173 で打席頭停止も廃止＝連続自動進行）。1球采配の UI は**盤面下の常駐1行帯を廃止**し、盤面内・投手HUD直下の**指示パネル（SignPad 部品・定義配列駆動）**へ移設（issue #289）。**攻撃中は打撃指示だけ・守備中は配球指示だけ**を出し分ける。常時表示＝いつでも押せる点と「消費後は方針へ復帰＝1球限り。§2.3」は不変。将来のアイコン化・指示種類の追加は SignDef 定義を足すだけでレイアウトが吸収する |
| **Q12-3 方針×1球指示の優先** | **1球指示が方針を単純上書き**（§2.3 の通り） | 方針は状態を持たず「指示が無い球のデフォルト」。競合は1球指示が勝ち、次球は方針に戻る |
| **Q12-4 バント/スクイズ統一** | **Phase D で統一** | 独立ミニループを統一ステッパへ載せ替え（暴投/パスボールも同境界）。帯再校正1回込み |
| **Q12-5 Trajectory のスコープ** | **Phase B から載せる** | PitchRecord に `Trajectory` を Phase B で含める（観測専用）。`PitchSimulator` 毎球呼び出しのコスト検証を Phase B の作業に含める |

未決の残件は OPEN-QUESTIONS.md **Q12** を参照（本追決定で主要論点はクローズ）。

---

## 1. 現状の要点（設計の前提）

- 打席解決 `AtBatResolver.ResolveDetailed`（`Match/AtBat/AtBatResolver.cs:47`）は**既に1球ずつ回る密ループ**。配球→散布→打者判断→コンタクト→守備の順にRNGを消費する。だが**返り値は打席結果（enum）＋総球数に潰れ、1球ごとの中間結果は捨てられる**。
- 采配の入口 `ITacticsBrain`（`Match/Tactics/ITacticsBrain.cs:11`）は全メソッドが「**打席頭で1回**」呼ばれる。1球ごとの呼び出しは存在しない。入力型 `TacticsSituation` に**カウント（B/S）・球数・直前の球の結果が無い**。
- 盗塁・バント・スクイズ・敬遠・牽制は `GameEngine.PlayHalfSteps`（`Match/Game/GameEngine.cs:206`）内、**AtBatResolverの外**で打席前後に処理される。バント/スクイズは各々独立に球を回すミニループを持つ（`ResolveBuntSign` L749 等）。
- 進行イテレータ `GameEngine.Steps`（L111）は**打席境界でのみ yield**。`GameStepKind` は `PlateAppearance` 1種のみで、`Pitch`/`Timeout` は**コメントで予約済み**（L890-903, L106-110, L216）。※着手時点の記述。現在は `Pitch` を追加済みで、`Timeout` は未追加のまま（§2.2）。**yield は乱数を消費しない**＝batch `Play` と対話進行が同一結果。
- 決定論ゲート: `GameResultDigest`（Tests側）が `GameResult` 全体（スコア/全ログ/全統計/全カウンタ）をSHA256で正規化。カード `avg/tactics/modern × seed 1..50`。RNGは `IRandomSource` 注入・`Fork` で並列部分和（Balance側）。

**設計的含意**: 境界拡張点は1箇所（`GameStepKind`）に集約済み。中核作業は「密ループを状態外出しした再開可能ステッパへ変換」する1点に絞れる。RNG消費順を触らなければ帯は不変。

---

## 2. 中核アーキテクチャ

### 2.1 AtBatを「再開可能な投球ステッパ」に

`AtBatResolver.ResolveDetailed` の密ループを、状態を外に持つ **`AtBatSession`**（ステートマシン）へ作り替える。ループ制御を呼び出し側（GameEngine）に外出しするが、**1球内のRNG消費順は現行と完全一致**。

```
session = AtBatSession.Begin(context)          // count=0-0, 球数0, 走者/rattled を保持
loop:
    directive = <その1球への采配 or null>       // swing/take/bunt/steal/pitchout/pickoff/IBB/配球方針
    resolution = session.ThrowNextPitch(directive, rng)   // 1球だけ解く
    if resolution.EndsPlateAppearance: break
return session.Result                          // 従来と同じ PlateAppearanceResult＋PitchLog
```

- `directive == null`（無指示）なら、`ThrowNextPitch` は**現行ループの1イテレーションと同じ分岐・同じRNG順**を辿る。
- session が保持: `balls/strikes/pitchCount/走者/PitcherRattled/rattled窓/伝令窓`。従来 `AtBatResolver` のローカル変数を state に昇格させるだけ。
- `ThrowNextPitch` は**1球分の実結果** `PitchResolution`（球種・狙い/着弾コース・球速・スイング可否・PitchKind・カウント後・インプレー時の打球）を返す。従来は捨てていた値をそのまま返すだけ。

> **不変条件**: `directive` を常に null で回した `AtBatSession` の帰結は、`AtBatResolver.ResolveDetailed` と**打席結果・RNG消費・球数まで完全一致**。これを単体テストで固定（Phase A のDoD）。

### 2.2 `GameStep` に `Pitch` 境界を追加

`GameStepKind` に `Pitch`（1球ごとの采配窓）を足す（実装済み）。**`Timeout`（伝令窓）は足していない**: 伝令はライブ観戦のクリック中断（#173・#289）へ統合され、`GameStepKind` は `PlateAppearance`／`Pitch` の2種のまま（`GameEngine.cs` の enum 末尾に「将来拡張: Timeout（伝令）」のコメントが残るだけ）。`PlayHalfSteps` の打席内で、各投球の**前**に `yield return Pitch(...)` を挟む。

```
while (outs < 3):
    ...（打席頭の従来サイン処理は温存: CallOffense/CallDefense/伝令）
    session = AtBatSession.Begin(...)
    loop:
        yield return Pitch(...)                 // ← 采配窓（乱数を消費しない）
        directive = collectDirective(...)       // batch=null / AI=CallPitchAction / 手動=一時停止入力
        res = session.ThrowNextPitch(directive, rng)
        if res.EndsPlateAppearance: break
    yield return Pa()                            // ← 従来の打席境界（据え置き）
```

- **batchモード**（`Play` が drain）: 窓で何も返さない → directive=null → **今日と一致**。
- **yield は乱数を消費しない**という現行の性質を1球境界へ拡張。これが決定論の要。
- `Pa()` 境界（打席末）は**そのまま残す**。replay/保存/委任再現（`GameReplay` / `MatchProgression`）の既存の打席単位境界を壊さない。

### 2.3 `ITacticsBrain` に1球メソッド（optional interface）

打席頭メソッド群はそのまま。**別インターフェース** `IPitchTacticsBrain`（実装は任意）を足す。

```csharp
public interface IPitchTacticsBrain {
    // その1球への上書き指示。null=方針まかせ（RNGを1発も引かない）
    PitchDirective? CallPitchAction(in PitchTacticsSituation s, IRandomSource rng);
}
```

- `PitchTacticsSituation` = 既存 `TacticsSituation` ＋ `Balls/Strikes/PitchNumber/LastPitchOutcome/走者スタート状況`。
- default interface method ではなく**別I/Fにする理由**: 「実装していない brain は窓を開かず**RNGを1発も引かない**」を型で明快に保証するため（`brain is IPitchTacticsBrain pb` の分岐で、非実装なら Fork も生成しない）。
- **方針×1球指示の優先**（design-09 §1）: 打席頭 `CallOffense` が方針、`CallPitchAction` が1球上書き。「1球指示は方針より常に優先／方針は指示しない球に効く」。

---

## 3. 決定論・統計帯の担保

### 3.1 三本柱

| 柱 | 内容 | 効果 |
|---|---|---|
| **no-opゲート** | `IPitchTacticsBrain` 非実装 or directive=null なら投球窓でRNG不消費 | 無指示経路が今日とバイト一致。Phase A/B の帯・分布が不変 |
| **Fork隔離** | 1球判断のRNGは `rng.Fork(pitchStreamId)` で分離し主RNGを進めない | AI/手動の判断が本流の投球解決順を乱さない（design-14パターン） |
| **既定オフ係数** | pitchout/牽制/暴投など新プレーは係数0でRNG非消費 | `GameEngine.cs:333/363/666` の踏襲。段階導入で従来一致 |

### 3.2 digest（決定PitchRecordを含める）の扱い

- `GameResultDigest.Canonical` に **1球フィールド（PitchLog）を追加**する。
- 影響: **ハッシュ値が一度だけ変わる**（＝再ベースライン）。決定論ゲート「同シード→同ハッシュ／batch==manual／中断再開==全消化」は**そのまま成立**（1球データは同じRNGから決定論的に導出）。
- **統計帯（`balance-targets.yaml` の得点/HR%等の分布）は不変**。digestはハッシュ（再現性）、帯は分布（バランス）で別物。1球データ追加は分布を動かさない。
- 実務: PitchRecord を Canonical に載せた時点（Phase B）で、pinされたハッシュを**一度スナップショット再取得**。以降は固定。

### 3.3 AI 1球化で帯が動く点（Phase C）

- 敵AI・委任を1球粒度に上げると、AIが実際に読み合って**結果が変わる＝統計帯が動く**。これは設計意図（1球采配は結果を動かす）。
- 従って **Phase C は帯再校正イベント**: `balance-targets.yaml` の再校正＋digestカード（特に `tactics`）の再ベースライン＋新カード（`pitch-tactics`）追加。
- Fork隔離により**本流の投球解決順は保たれる**が、AIが選んだ directive 自体が分岐を変えるため分布は動く。「無指示（旧brain）は不変／1球brainは新ベースライン」を明示的に分けてテストする。

---

## 4. 観測seam：架空合成 → 実データ

- `PitchSequenceSynthesizer`（`Match/Timeline/Playback/PitchSequence.cs` の**架空合成**）を、`AtBatSession` が吐く**実 `PitchRecord` 列**に置換。
- `PlayLogEntry` に `PitchLog: IReadOnlyList<PitchRecord>?` を追加。**digest対象**（§3.2の決定）。
- `PitchRecord` フィールド（案）: `Kind(PitchKind) / BallsAfter / StrikesAfter / PitchType / LocationX / LocationY / VelocityKmh / Trajectory?(観測専用)`。
- `MatchProgression.LivePlateAppearance.PitchSeq` を実データ供給に。UI（`MatchLiveController` は既に1球点灯を実装済み）は**接続最小**。
- 弾道: 完成済みだがデッドの `PitchSimulator`/`PitchTrajectory`/`PitchSpec`（`Match/Pitching/`、現状テストからのみ参照）を `AtBatSession` が毎球呼び `Trajectory` に載せる（**Phase B から**）。B〜D は**判定に噛ませず観測専用**（帯不変）。判定に噛ませるリアル化は **Phase E**（§6・§0.1 Q12-1）で全面再校正とセットに行う。

---

## 5. 打席内の既存プレーの扱い（段階移行）

バント/スクイズ/盗塁/牽制/敬遠は現状 GameEngine 内で独立に処理され、バント/スクイズは既に独自の球ループを持つ。これらを一気に統一ステッパへ載せ替えるとRNG順が変わり**帯が動く**ため、**Phase A〜C では温存**（新ステッパの外・従来経路のまま）。統一は Phase D で帯再校正とセットにする。

---

## 6. フェーズ計画（DoD）

| Phase | 内容 | 帯/digest | DoD |
|---|---|---|---|
| **A 土台** | `AtBatSession` ステッパ化＋`GameStep.Pitch` 追加＋no-op窓。brain はまだ打席頭のみ | **どちらも不変** | 既存 digest カード（avg/tactics/modern×50）**全一致**。`Session(null)==ResolveDetailed` 単体テスト緑。UI無変化 |
| **B 実データ露出** | PitchRecord 露出（`Trajectory` 含む・観測専用）、`PitchSequenceSynthesizer` 置換、UI接続。digest に PitchLog 追加。`PitchSimulator` 毎球呼び出しのコスト検証 | 帯不変／**digestは一度再ベースライン** | 1球ごとに実B/S・球種・コース・球速・弾道が出る。得点分布・全統計は Phase A と一致。ハッシュのみ更新スナップショット |
| **C 1球采配** | `IPitchTacticsBrain` を Standard/Ai に実装（AI 1球化）＋プレイヤー手動采配（**全球で采配ショートカット常駐**）。Fork隔離 | **帯が動く**＝再校正 | 無指示経路は不変を維持。`tactics` 再ベースライン＋新カード `pitch-tactics`。`balance-targets.yaml` 再校正。UI采配ショートカットは3案提示→選択後に実装（密度は UI原則⑦ で調整） |
| **D 統一・拡張** | バント/スクイズ/盗塁/牽制/暴投を統一ステッパへ載せ替え。design-14 の投球ループ内イベント（暴投/パスボール）接続。**真の1球進行**（Q12-7決定）: `MatchProgression`/`GameReplay` に「次の1球まで進める」モードを追加し、手動1球指示がどの球にも届くようにする（C-3の「次打席初球予約」を置換） | **帯が動く**＝再校正 | Heavy 実測→帯着地→固定値再スナップショット。design-14 の該当プレーを1球境界で発火。手動指示が打席内の任意の球に効くことを保存/再現込みでテスト |
| **E 弾道判定（完了 2026-07-20）** | Phase B で観測用に載せた `Trajectory`（マグヌス変化量・到達時間）を **swing/contact 判定に接続**。ランク直参照ベースの現判定を弾道ベースへ置換 | **全帯が動く**＝全面再校正 | 不変条件#1（二層構造）への最終忠実化。`ContactModel`/`BatterDecision` を弾道入力へ改修。E-1（特徴量基盤・テーブル補間）/E-2（空振り置換）/E-3（打者判断接続）/E-4（締め）まで全スライス完了。詳細は下記 Phase E 完了注記 |

**着手順の原則（CLAUDE.md）**: 各Phaseはテストから書く。Phase A は「stepper==従来」の固定テストが最初の1本。UI（Phase C の采配窓）は ASCII ワイヤーフレーム3案提示→選択待ち（UI-BUILD-METHOD.md）。

**Phase D 完了（2026-07-20）**: D-1（真の1球進行）〜D-4（帯再校正の締め）まで全スライス完了。バント/スクイズ/盗塁/牽制/暴投/パスボールを統一ステッパへ載せ替え済み、打順消費タイミングの是正（旧Q13）も同期間に解決。Heavy 20/20・非Heavy 633（Skip 1含む）で全緑、digestは各スライスごとに理由を特定した上で再ベースライン（`avg`/`modern` カードは全スライスを通じて無指示経路の不変を維持）。詳細な実測ビフォーアフターは `HANDOFF-2026-07-19-pitch-level-phaseD.md` §8 を参照。

**Phase E 着手決定（2026-07-20・ユーザー判断）**: Q12-1 の予約どおり弾道→swing/contact 判定接続に着手する。引き継ぎ・段階計画は `HANDOFF-2026-07-20-pitch-level-phaseE.md`。最重要制約は**統計シムの性能**（毎球RK4積分は Phase B 実測で不可＝特徴量の事前計算/近似が必須）と**モデル設計の事前合意**（ContactModel/BatterDecision をどう弾道入力化するかは案を提示して合意後に実装）。

**Phase E-1 完了（2026-07-20）**: 性能方式は**事前計算テーブル＋バイリニア補間**（ユーザー承認）。誘発縦変化・到達時間は (球速, rpm) の2変数だけの純関数（リリース角/方位角に非依存）という性質を利用し、`TrajectoryFeatureTable`（`Match/Pitching/`）が起動時に一度だけ格子（70–176km/h×2刻み／1800–2700rpm×50刻み）をRK4で埋め、毎球はO(1)バイリニア補間で参照する。積分器 (`PitchSimulator`/`BallisticIntegrator`) はゴールデン照合の参照実装として温存（`TrajectoryFeatureTableTests`）。`AtBatSession.LastPitchFeatures` として毎球参照可能にしたが、**まだどの判定にも接続していない**（無使用の参照のみ）。実測: Balance CLI `simulate-games --games 10000 --tactics` のレポートが特徴量参照の有無で完全一致（バイト単位）、CPU時間は146.6s→147.5s（+0.6%、目標「2倍以内」に対し実質無視できる差）。`!Heavy 644`（新規12件追加）・`Heavy 20/20` 全緑、digestベースライン再取得不要（1ビットも変化せず）。
モデル接続の合意事項（ユーザー承認・2026-07-20）: **loc（ボール/ストライク判定位置）の生成方法は変えず**、弾道由来の変化量・到達時間を独立した「欺瞞度」スカラー特徴量として既存のゾーン判定へ上乗せする方式（ControlScatterの散布モデルと弾道積分の着弾点を完全統合する案は、影響範囲が大きいため今回は見送り、将来課題として残す）。次は E-2（空振りモデル置換・全帯再校正）。

**Phase E-2 完了（2026-07-20）**: `ContactModel.Resolve`/新設 `ContactModel.WhiffProbability` の空振り対数オッズを、旧 `(PitchRank−50)×StuffPerPitchRank`（球種ランク直参照）から**弾道由来の誘発変化合成量**（`PitchTrajectoryFeatures.BreakMagnitudeM = sqrt(縦²+横²)`、係数 `WhiffBreakSlope`。※判定量は #911 で `PitchDeception.BreakM`＝ストレートからの外れへ改訂済み。下の注記）へ**完全置換**（ユーザー承認: 混ぜない・完全置換。Sharpness→rpm→変化量の経路で既にPitchRankが弾道へ織り込み済みのため二重計上を避ける）。到達時間項は見送り（球速項と共線になるため、1スライス1変更の原則でE-2の変更を「rank項→合成変化量項」の1変数に絞った。ユーザー承認）。物理妥当性テスト（`ContactModelTests`）: 合成変化量↑→whiff確率の単調増加、無回転相当（変化量≈0）が帯の最低水準になること、縦のみ/横のみで合成量が同じなら同確率になること、ゾーン外がゾーン内より空振りしやすいこと、を固定。
係数校正（Balance CLI `simulate-games --games 10000 --tactics`, seed42/2024・no-tactics seed42）: `WhiffIntercept` を `-1.68→-2.40` に再校正（`WhiffBreakSlope=1.5` は初期見積りのまま）。※その後の改訂で現行値は `WhiffIntercept=-2.52`（#578・`stuff_per_kmh` 倍化の平均中立化）／`WhiffBreakSlope=1.2`（#835・球種ごとの回転軸で変化量が増えた分。P80 vs B30 の被打率が帯下限を割ったため）。正典は `data/coefficients.yaml` の `whiff_intercept`／`whiff_break_slope`。実測: 三振19.5%/19.5%・四球8.21%/8.24%・本塁打2.81%/2.85%・得点4.05/4.11（tactics）、三振20.2%・四球8.8%・本塁打2.8%・得点4.17（no-tactics）で全て `balance-targets.yaml` 帯内。`!Heavy 648`（新規4件 `ContactModelTests`）・`Heavy 20/20` 全緑。digestは想定通り**全4カード×50シード（avg/tactics/pitch-tactics/modern）が再ベースライン**（空振り判定は無指示経路も含め全打席が通るため、Phase C以来はじめて `avg`/`modern` カードが動いた。想定通りと確認済み）。E-4の締め報告には球種別空振り率のビフォーアフターを含める（ユーザー指定）。

> **判定量の定義の改訂（issue #911, 2026-11-14）**: 変化球の判定量は `BreakMagnitudeM`（無回転からの合成量）ではなく、
> **同じ投手のストレートからの外れ**で測る（`Batting.PitchDeception.BreakM`。`AtBatSession.ComputeFeatures` が変化球の
> 特徴量へストレートの参照 `FastballReference` を添える）。ストレート自身は従来どおり。定義と係数は設計書02 §2.1 の注記。
> あわせてキレの効き方を「キレ＝ストレートからの回転の外れの大きさ」に改訂し（`PitchSpinModel`）、回転軸がキレで連続に
> 動くため `TrajectoryFeatureTable` は回転軸の節点（0〜180°・30°刻み）の表を回転の座標系で補間する形に作り直した
> （Phase E-1 の「球種ごとに1枚」は廃止。入口は `LookupFeatures(aero, mound, 回転ベクトル, 球速)`）。
>
> **空振りとスイング判断の非対称（現状・意図かどうかは未確認）**: 空振り（`ContactModel.WhiffProbability`）は
> `PitchDeception.BreakM` に**実球速の割引 `BreakDeceptionFactor`**（#837・設計書21 §3.5）を掛けた値を使う。一方、
> スイング判断（`AtBatSession` が `BatterDecision.DecideSwing`／`SwingProbability` へ渡す値）は割引を掛けない
> **生の `PitchDeception.BreakM`** のまま。つまり遅い球の変化量は、空振りでは割り引かれるがチェイスの釣られやすさでは
> 割り引かれない。これが意図した設計かは確認できていない（事実の記録のみ）。

**Phase E-3 完了（2026-07-20）**: `BatterDecision.DecideSwing` を `SwingProbability`（テスト用に分離）へ拡張し、`BreakMagnitudeM`（現行は #911 以降 `PitchDeception.BreakM`）を**単一係数 `ChaseBreakSlope` の符号反転**で対称に効かせた（ゾーン外+＝釣られる／ゾーン内−＝見誤って見送る、ユーザー承認の1変数原則）。追加で `StrikeZone.DistanceOutsideM`（ゾーン外への距離）と係数 `ChaseDistanceSlope` を新設し、ゾーン外側にのみ距離減衰を掛けた（ゾーン内は距離=0で常に無効なので対称性は崩れない）。**設計時の発見**: 着手前は「既存の距離減衰構造を保存する」という前提だったが、実際の `DecideSwing` は inZone 二値のみで距離減衰自体が存在しなかった。ユーザーに確認の上、本スライスで `StrikeZone.DistanceOutsideM` を新設して初めて距離減衰を導入した（「保存」ではなく「新設」）。物理妥当性テスト（`BatterDecisionTests`）: 対称性（ゾーン内外の変化量デルタが符号反転のみで一致）、ゾーン外距離に対する非増加（クランプ域では等号、非クランプ域では厳密減少）、固定距離での変化量↑→チェイス確率↑、ゾーン内は距離が無関係、を固定。
係数校正: `ChaseBreakSlope`（新設・初期見積り0.15）と `ChaseDistanceSlope`（新設・初期見積り0.6）の2ノブが強く絡み合う（distanceガードが弱いとBB↓＋K↑寄り、strongいとBB↑寄り）ため、両方を実測しながら追い込んだ。最終値: `ChaseBreakSlope=0.02` / `ChaseDistanceSlope=0.15`（`WhiffIntercept`等E-2の値は再校正不要でそのまま）。実測（Balance CLI, 10000試合）: 三振19.83%/19.88%・四球8.59%/8.59%・本塁打2.79%/2.79%・得点4.09/4.06（tactics, seed42/2024）、三振20.57%・四球9.31%・本塁打2.75%・得点4.19（no-tactics, seed42）。全て帯内。既存切片（ChaseBase/ZoneSwingBase）は変更不要だった。`!Heavy 652`（新規5件 `BatterDecisionTests`）・`Heavy 20/20` 全緑。digestは想定通り全4カード再ベースライン。
**副産物の発見（Phase Eと無関係の既存挙動）**: `TimelineTests.Timeline_FormationAssignsRoles_IncludingFieldBall`（seed固定13）が、E-3のRNG分岐シフトで偶然「実捕球者の移動距離<0.5mだとFieldBallムーブ自体を出さない」という`TimelineBuilder.BuildBattedBall`の既存仕様（コンバッカー等、バグではない）を初めて踏み、テストの「全打球にFieldBallを要求」という過剰に厳しいアサーションが破綻した。テストを「1試合中に最低1回FieldBallがあれば陣形機構は機能している」という本来の意図に合わせて緩和して解決（本番コードは無変更）。

**Phase E-4 完了・Phase E クローズ（2026-07-20）**: 締めの実測確認・ビフォーアフター報告。詳細レポートは `out/phaseE4-report.md`。
- **球種別集計の新設**: `GameSimulation.Stats` に球種別の空振り率・チェイス率を追加（`SwingsByPitchType`/`WhiffsByPitchType`/`OutOfZoneByPitchType`/`ChasesByPitchType`、enum添字の整数集計＝並列マージ順に依らず決定論）。**D-4の教訓を踏襲し集計は Balance 側に完全に閉じた**（`PitchLog` は `PlayLogEntry` から読むだけ）ため、engine側 record の `ToString()` 経由の digest 一律シフトは発生せず、digest 完全不変（再ベースライン不要）を実測確認。
- **ビフォーアフター（Phase D の旧モデルを一時再現して同一集計器で採取）**: 旧モデルは Phase D の K/BB/HR（19.12%/8.21%/2.84%）を1桁まで完全再現し、退避の忠実性を確認。**空振り率プロファイル**が本フェーズの核心: Before は3球種とも平坦（21.3–21.5%、ランク直参照＋rawVelo が球種非依存のため差が出ない）→ After は**変化球（スライダー/フォーク）がストレートを +1.0〜1.3pt 上回る**（球速比の低い変化球ほど滞空時間が伸び誘発変化量が増える二層構造が判定に反映）。チェイス率は Before から既に変化球が約1pt高く、これは E-3 でなく Phase C の1球采配（決め球の変化球多投）由来の既存効果（no-tactics ではほぼ消える）で、E-3 の `ChaseBreakSlope=0.02` の寄与は穏やか。
- **最終確認**: 10000試合×seed42/2024（`--tactics` あり/なし）で K/BB/HR/得点すべて `balance-targets.yaml` 帯内。`!Heavy 652`・`Heavy 20/20` 全緑。
- **置換式の最終係数**: `whiff_intercept=-2.40` / `whiff_break_slope=1.5`（旧 `stuff_per_pitch_rank=0.012` を置換。※現行値は -2.52／1.2、上記）/ `chase_break_slope=0.02` / `chase_distance_slope=0.15`。旧 rank 直参照は完全廃止し、球種の効きを Sharpness→rpm→弾道積分→誘発変化量 の物理経路に一本化（不変条件#1への最終忠実化）。

**これで設計書15の全フェーズ（A/B/C/D/E）が完結した。** 1球単位の試合進行・打席内采配・弾道由来の swing/contact 判定まで、当初計画（§6）の全 DoD を満たして着地。

**Phase E-3 追補（2026-08-04, issue #403 案B）**: ゾーン内スイング率に**縁への近さの減衰**を追加。`StrikeZone.EdgeProximity(x,y)`（無次元 [0,1]、中心=0・縁上=1、横 `|x|/HalfWidth` と縦 `|y−CenterY|/HalfHeight` の大きい方）を新設し、ゾーン内のみ `p_swing −= zone_edge_swing_penalty × edgeProximity` を掛ける（係数1本・新規RNGなし・決定論構造は不変）。「隅のいい球は見逃されやすい」の表現で、球種の読み機構（案C）は不採用。**投手は隅を狙うためゾーン内の球はもともと縁に寄っており**、penalty 0.02 でも見逃しKが約 +0.6〜0.8pt 増える＝`atbat_10k` 帯を再校正（`strikeout_rate` 天井 0.220→0.230／`batting_average` 床 0.240→0.235。実測は issue #403）。games 帯は Brain の追い込まれ矯正で三振率が低く天井に余裕があり現状のまま緑。ゾーン外は不変（チェイス側は `ChaseDistanceSlope` の距離減衰が同役）。 **2ストライクは別の式に置き換え（2026-12-04, issue #1967）**: 追い込まれてからは縁への近さの2乗差（`two_strike_zone_edge_penalty`・`two_strike_zone_edge_ref`）と真ん中の変化球だけの見送り（`two_strike_middle_break_slope`）で決める。線形の `zone_edge_swing_penalty` は0〜1ストライクだけに効く（設計書01 §2③）。

---

## 7. リスクと対策（要約）

- **密ループのstate外出しでRNG順が微妙にズレる** → Phase A の `Session(null)==ResolveDetailed` 差分テスト（打席結果＋消費RNG数＋球数）で機械的に検出。ズレたら即赤。
- **digest再ベースラインの取りこぼし** → PitchLog を Canonical に載せる commit と、ハッシュ再スナップショットを同一commitに束ねる。
- **AI 1球化の帯暴れ** → Phase C を独立フェーズに切り、無指示経路の不変（回帰）と1球経路の新ベースライン（再校正）を別テスト群に分離。
- **手動一時停止のUX過負荷** → 全球停止はしない（決定事項）。停止条件・导線は Phase C の UI 3案で詰める（OPEN Q12）。

---

## 8. 試合画面の1球進行（2026-07-31 決定・UI採用）

Phase D-1 でエンジン側の1球進行（`AdvancePitch`）は完成していたが、**試合画面は打席単位
（`Advance`）のままだった**。そのため采配カードの指示は「いま見ている打席」ではなく次の打席にしか
効かず、さらにバント等が選べるかどうかを打席の結果（＝これから再生する内容）から引くため、
**カードの点灯が結果を先に漏らしていた**（走者が出る前にバントが点く）。ここを1球進行へ移す。

### 8.1 供給口（engine・実装済み）

| 何 | いつ書かれるか | 何を運ぶか |
|---|---|---|
| `LiveAtBat` | **各投球の手前**（采配窓ごと・打席の頭も含む） | 回/表裏/得点/アウト/塁/カウント/打者/投手 |
| `LivePitch` | 投球の直後 | 投げた球（判定・球種・コース・弾道）＋その直後のアウト・塁 |

- どちらも `GameContext.CapturePitches` が真のときだけ。観測専用＝乱数非消費・digest不変・帯不変
- `LiveAtBat` が**打席の頭でも埋まる**ことが要（無いとUIは1球目まで打者を知れず、
  バント・盗塁・エンドランを出す一番大事な瞬間が消える）
- **采配窓での選手交代の効き方（2026-08-15 改定）**: 打席の頭の窓は**投手・打者を束縛する前**に開く
  （`GameEngine.PlayHalfSteps`＝`PeekBatter`/`CurrentPitcher`・実効能力・`AtBatSession.Begin` は窓の後）。
  打席途中の窓では、窓を抜けた直後に打者・投手の実体が変わっていれば束縛し直す（`RebindMatchup`＝
  実効能力・打席文脈を同じ式で組み直し `AtBatSession.RebindMatchup` でカウント・球数を引き継ぐ）。
  つまり継投・代打は**押した次の球から効く**。旧実装は頭の窓が束縛の後にあり、窓で行った交代が
  次の打席から効いていた（「投手交代したのに一人目の打者の間、前の投手が投げている」）。
  決定列（`GameDecision.PitchIndex`）は交代でも窓の球数を記録し、`GameReplay` が同じ球の手前で適用する
  ＝ライブと Save/Load 往復で「どの球から効くか」が一致する。打席の境界で積んだ決定と打席の頭の窓で積んだ決定は
  どちらも `PitchIndex`=0 になるが、間に半回の頭の処理（1球指示の予約の破棄・守備固め等）が挟まるので、
  決定には窓で積んだかの印（`GameDecision.AtPitchWindow`）も残し、`GameReplay` は印の付いた決定を境界でなく
  窓で当てる（issue #2275。印が無い古い決定列は従来どおり境界で当てる）。交代の直後に `LiveAtBat` の打者・投手も
  差し替える（`MatchProgression.RecordSubstitution`）ので、UI は窓の対戦を引き直すだけでよい。
  いずれも乱数非消費＝AI・一括シムは打席中に交代しないので帯・digest 不変
- `PitchRecord`→`PitchToken` の変換は `PitchTokenFactory` の1本。打席確定時の一括変換と
  1球ごとの変換が同じ経路を通る＝同じ球を2通りに描かない

### 8.2 進行の形（UI）

```
窓（打席の頭）→ LiveAtBat で打者を出す →〈短い間〉サインを受け付ける
  → AdvancePitch で1球目 → LivePitch を描く
窓（2球目の前）→ カウント更新 → 球間の間隔がそのままサインの窓
  → AdvancePitch で2球目 → …
```

### 8.3 決定事項

1. **打席の頭に短い間を置く**（既定~~0.6秒~~ → **1.8秒**。2026-08-01 に 1.0、2026-08-06 の issue #493（PR #504）で 1.8 へ延長＝`MatchLiveController.paHeadDwellSeconds`・シーン値も 1.8）。自動で明ける／~~クリックで飛ばす~~（クリックは中断＝タイム・#289。間は時間でだけ明ける。クリックで飛ばせるのはイニング間画面だけ）／
   倍速で縮む。監督が打者を見てサインを出す間合いにあたる。
   **動揺した投手が汗をぬぐう打席だけは、ぬぐってセットで止まるまで（約4.65秒）待つ**（issue #3312・設計書18 §7-2d）。
   場内放送の待ちと同じく並行して待ち、間には足さない＝いちばん長いものに揃う（`MatchLiveController.WindowElapsed`）
   **投手交代と代打は、交代テロップと一緒に放送する**（issue #3513・2026-12-30 オーナー決定。言葉は設計書06 §場内放送）。テロップは
   放送が終わるまで残り、クリックで飛ばすと放送も止まる。紹介した代打には、打席の頭の「バッター、〇〇くん。」を重ねない
2. **倍速中も指示はそのまま**。間も一緒に縮む＝倍速は「采配をやめて流す」意思表示として扱う。
   **ファウルのあとも、見逃しのあとと同じだけ指示できる**（issue #3525・2026-12-30）。以前は返球（#3296）で延びた間がファウルには無く、
   実況の字幕の時刻へ時計が飛ぶぶん次の球も約0.3秒早まっていて、等速で押せる時間が 1.5秒しか無かった（見逃しは3.3秒）。
   時計を打球へ合わせ直しても、次の球は離した時に予約した時刻のまま投げる（`_foulClockShift`）。直したあとは等速 3.9秒・2倍速 1.3秒
   **ただし2倍速だけ例外**（issue #2120・2026-12-06 オーナー回答）: 対決ビューで判定から次球の投手モーション開始（＝受付締切）までの
   区間だけ時計を落とし、押せる実時間を1倍速の3/4（約1.3秒→約0.98秒）残す＝2倍速は「流し見しながら要所で采配する」速さ。
   投球・打球・振りかぶり〜リリースの再生は2倍のまま。**4倍速・1倍速・0.5倍速は従来どおり**（4倍速は采配をやめて流す速さ）。
   実装は `MatchLiveController.PitchClockScale`（倍率は定数 `TacticsAcceptKeepAt2x`＝0.75 の1か所）。リグ（`DuelStageRig.Tick`）と
   `_pitchClock` は同じ倍率で進める＝振りかぶりの予約とリリースがずれない（#770）。固定は `PitchClockScaleTests`。
   打席の頭の間（`paHeadDwellSeconds`）は今回の対象外（従来どおり倍速で縮む）
   **自分で出したバントが決まらなかった球のあとは、考える間を空ける**（issue #3547・2026-12-31 オーナー要望）。指示は1球ごとに解けるので、
   続けるか打たせるかをここで決める。対象は送りバント・セーフティ・スクイズで、打席が続いた球（空振り・見逃し・ボール・ファウル）。
   判定から受付締切までを、どの結果でも**5秒**にそろえる（`BuntThinkSeconds`。以前は空振り約2.9秒・ファウル約4.0秒）。2倍速は上と同じ割合で3.75秒残す。
   守備ビュー（スクイズの挟殺・暴投など）から戻ったあとの待ちも、1.8秒でなく同じ長さにする。相手校のバント、指示を出していない球、4倍速は変えない。
   札を選んでも次の球は早めない（選び直せるように）。延びた間は、打者の構え直し（設計書18 §4.5-㊿）と捕手の返球で埋める＝この球だけ2倍速でも返球を見せる
3. **インプレーの球は、描く前に打席を確定させる**。`BattedOf` が `_current.Play` を読むため
   （対決ビューと俯瞰へ同じ打球セグメントを渡す作りを保つ）＝順序に選択の余地は無い
4. **イニング間画面は打球の再生が終わってから**挟む。半回の変化は `IsTeamOnOffense` と表裏の比較で取る
5. **背景スレッド（`BackgroundGameOp`）は原則不要**。1球あたり約0.8ms・1打席あたり約3msの実測
   （`match-start-load-profile`）でフレーム内に収まる。打席を確定する回だけ打球解決を含むので、
   移行時に実測して確かめる
6. **撮影ハーネスは打席粒度のまま**（`AdvanceForCapture` は打席が確定するまで送る）

### 8.4 実装（2026-08-01・`MatchLiveController`）

進行は5段の状態機械（`LiveStage`）。**窓はエンジンが実際に止まる場所そのもの**で、UI 側が作る間合いではない。

| 段 | 何をしている | 次へ渡す条件 |
|---|---|---|
| `Window` | 采配窓。打者を映して指示を受け付ける | 打席の頭は `paHeadDwellSeconds`（~~1.0秒~~ **1.8秒**＝#493 で延長。場内放送と、動揺した投手の汗ぬぐいが終わるまで待つ）、途中は即時。ただし守備ビュー（大きなファウル・盗塁・暴投など）から戻ったときは、球間が残っていないので打席の頭と同じ1.8秒を待つ（4倍速は待たない・issue #3525。自分で出したバントが決まらなかった球のあとは5秒・issue #3547） |
| `Pitch` | 1球を描く（判定・カウント・アウト・塁の更新まで） | `pitchIntervalSeconds`／対決ビュー中は `duelPitchIntervalSeconds`（~~3.2秒~~ **3.6秒**＝#493 で延長。`DuelStageRig.DefaultPitchInterval`）。捕手が投げ返す球だけ **5.1秒**（issue #3296・design-18 §7-2g） |
| `Play` | 打球再生／結果の据え置き | 再生尺＋余韻 |
| `Idle` | 打席の切れ目・イニング間の保留 | — |
| `Over` | 終局 | — |

- 窓を1つ抜ける操作は2種類あり、**指示を消費するのは片方だけ**:
  `ThrowFromWindow`（＝1球投げる。指示を押し込んで消灯）と `AdvanceToNextWindow`（＝打席の切れ目を
  またぐだけ。1球も投げないので消費しない）。ここを一本化すると、打席の間に選んだ指示が
  投げられないまま消える
- **エンジンは「投げた球」と「次の窓」を同時に返す**。窓を先に画面へ出すとカウントが判定より先に
  動くので、次の窓は `_atBatNext` で預かり、その球を描き終えてから開く
- 打席を終わらせた球だけは**打席の確定を待ってから描く**（§8.3-③）。それ以外の球は確定を待たない
- カードの可否（バント・盗塁・エンドラン・スクイズ）は `_atBat` の塁で引く。旧実装は
  「次の打席の塁」＝`BaseFirstAfter` を先読みしていたため、**走者が出る前にバントが点いて結果を漏らして**いた
- 本日成績の略記列は `_displayedLogCount`（＝絵にし終えた打席数）までしか見ない。
  ログ末尾を落とすだけの旧ルールは、1球進行では「進行中の打席がまだログに無い」ため1件足りなくなる
- 1球供給が無い打席（敬遠＝1球も投げずに確定する）と撮影ハーネスは、従来どおり合成/実記録の
  投球列を一括で流す経路（`BeginPaFromSequence`）へ落ちる。両経路とも同じ `_paQueue` を描く

**実測（`MatchLivePitchPumpProbe`）**

| 何 | 値 |
|---|---|
| エンジン1歩（温まった後） | 平均 1.23ms／最大 11.7ms（1フレーム=16.7ms） |
| うち打席を確定する歩 | 平均 2.24ms（74歩） |
| 最初の20歩（JIT＋係数の遅延ロード） | 合計 1.4秒。実ゲームでは MatchLive を開く前に裏試合が払い終えている |
| 1試合の通し | 采配窓 333（うち打席の頭 93）／イニング間 17／カードの攻守食い違い 0／打席の頭の窓の破損 0／停止なし |

§8.3-⑤ の「要実測」はこれで解決＝**背景スレッドは使わない**。あわせて「背景スレッドが進行体を握った
ままメインが触る」競合（issue #278）が構造的に消えるので、ポンプ側で `BackgroundGameOp.Running` を
見張らない（見張ると、他画面の背景処理中に打席の切れ目で止まったまま誰も起こさない詰まりを作る）。

**間合いの追い込み（2026-08-01 監督指摘の2件）**

- 球間 `duelPitchIntervalSeconds` 2.8 → **3.2 秒**、打席の頭 `paHeadDwellSeconds` 0.6 → **1.0 秒**
  （「むしろもう少し間を開けていいかも」）。球間が「見るだけの間」から「決める間」に変わったため
  （2026-08-01 時点。**現行は 3.6 秒／1.8 秒**＝2026-08-06 の issue #493 で、采配カードの受付締切を「次球の投手モーション開始」へ前倒しした際に延ばした。design-18 §4.5-⑮）
- 判定テロップが**捕球より前に出ていた**（実測 平均 0.113 秒早い・17球すべて）。UI だけが盤面の
  投球尺 0.45 秒固定のままだったのが原因で、対決ビューでは球審のコール（`DuelStageRig.CallMomentSeconds`）
  に合わせる。詳細と教訓は design-18 §4.5-⑮
- 打席の頭で**前の打者の振りが再生される**（「幽霊空振り」・31打席中19回）。対決ビューを畳んでいる間は
  一発物クリップの時間も止まるので、開け直す側が仕切り直す必要がある。**窓の間を挟むようになって
  初めて絵に出た潜在バグ**＝1球進行への移行で顕在化した類。詳細は design-18 §4.5-⑯
