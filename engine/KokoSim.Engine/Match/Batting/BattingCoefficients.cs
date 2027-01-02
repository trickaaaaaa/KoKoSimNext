using System.Collections.Generic;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Batting;

/// <summary>
/// 表示層→物理層の打撃系変換・確率係数（不変条件#1の集約点、YAML駆動）。
/// すべて初期値であり、ヘッドレス1万打席の統計回帰で調整する（不変条件#5）。
/// </summary>
public sealed record BattingCoefficients
{
    // ブラウザ版（IL2CPP→Emscripten）は、record が自動で作る GetHashCode（全プロパティを1つの式でつなぐ）の
    // 括弧の入れ子が256段を超えるとコンパイルできない（プロパティ約85個が上限）。自分で書いて自動生成を止める。
    // 等しい値は同じ型＝同じハッシュになるので Equals との約束は守れる（係数を辞書のキーには使っていない）。
    // LargeRecordHashCodeTests が見張る。
    public override int GetHashCode() => GetType().GetHashCode();

    /// <summary>
    /// 表示能力→物理層の効き（設計書21・<see cref="KokoSim.Engine.Players.AbilityEffectCoefficients"/>）。正典は YAML の <c>ability_effect:</c> 1ブロックで、
    /// ローダが batting/fielding/baserunning の3ブロックへ<b>同じ値</b>を配る（解決式が手元の係数束から引けるようにするため）。
    /// 3つが食い違わないことは <c>AbilityEffectConsistencyTests</c> が固定する。
    /// </summary>
    public KokoSim.Engine.Players.AbilityEffectCoefficients AbilityEffect { get; init; } = new();

    // --- 配球（狙いの散らばり） ---
    /// <summary>投手が狙う位置のゾーン中心からの散布σ（横）[m]。</summary>
    public double AimSigmaXMeters { get; init; } = 0.10;
    /// <summary>投手が狙う位置のゾーン中心からの散布σ（縦）[m]。</summary>
    public double AimSigmaYMeters { get; init; } = 0.155;
    /// <summary>
    /// 制球の高い投手ほど狙いをゾーンの隅へ散らす（issue walk-rate-floor-vs-elite-pitcher）: 狙い散布σの倍率
    /// ＝ max(0.5, 1 + この値 × (Control−50))。従来は全員がゾーン中心を狙い、そこへ制球σだけが乗っていたので、
    /// 制球が上がるほどゾーン率が一方的に上がり（C80 で 68%・実物の好投手は 50% 前後）、A投手 vs F打者の四球率が
    /// 1% まで消えていた。好投手ほどコーナーを突く＝ゾーン際に散り、見逃しボールが増える。制球の低い投手は逆に
    /// 真ん中を狙う（隅を狙う余裕が無い）＝母集団の四球率（atbat_10k 帯 ≤10%）を動かさない対称形。C50 で恒等。
    /// </summary>
    ///
    /// <para>0.008＝実測（matchup grid・6,000打席×seed42/2024）: P80 vs B30 の BB% 1→3%・P90 vs B75 1→7%・P50 vs B45 は 8% のまま。
    /// K% は P80/B30 44→43%・P90/B30 46→45%（帯内）。母集団（atbat_10k）の BB% は 9.7/9.1→9.8/9.2 で帯（≤10%）内。
    /// 0.010 だと seed42 が 10.1% で天井を超え、0.017 だと P90 vs B75 が 17% まで膨らむ。</para>
    ///
    /// <para>0.017（issue #1988・2026-12-02 オーナー決定）: 制球50超の伸びを強めるため
    /// <see cref="KokoSim.Engine.Match.Pitching.PitchingCoefficients.ControlSigmaExtraAboveCmPerPoint"/> を新設して
    /// 実行散布（狙った点からのブレ）を50超だけ追加で縮めた。その副作用で A/S投手 vs 格下打者の四球が
    /// ほぼ0へ消える（P80vsB30 3%→1%・P90vsB75 5%→1%、walk-rate-floor-vs-elite-pitcher の再発）ため、
    /// この値も 0.008→0.017 へ同時に上げて狙いの隅散らしを強め、床を取り戻す（0.008 のままだと床の帯 walk_rate_p80_b30
    /// min 0.02/walk_rate_p90_b75 min 0.03 を割る）。0.018 以上で <c>AbilityScaleLeakTests</c>（ai-smallball seed 12）が
    /// 赤くなっていたのは、采配AIの守備交換（<c>DefensePlacement</c>）が定数 Δ で能力を読む漏れだった（issue #2026・修正済み）。
    /// 実測（6,000打席×seed42/2024）: P80vsB30 BB% 2.08-2.27%（帯 0.02-0.08 内・床すれすれ）・
    /// P90vsB75 BB% 8.5-9.5%（帯 0.03-0.13 内）・P50vsB45 は 6.6% で不変（50以下は無改変）。</para>
    public double AimSpreadControlSlopePerPoint { get; init; } = 0.017;

    /// <summary>
    /// 狙い散布σの倍率の傾きのうち、制球50未満の側（issue #1589）。倍率 ＝ max(0.5, 1 + この値 × (Control−50))。
    /// 上の <see cref="AimSpreadControlSlopePerPoint"/> は制球50以上（隅を狙う側）だけに使う。
    /// 従来は同じ傾きで「制球の低い投手は真ん中を狙う」としていたが、それが実行散布の差を打ち消し、制球Gでも
    /// ゾーンに集まって四球が出なかった。
    /// </summary>
    public double AimSpreadControlSlopeBelowPerPoint { get; init; } = 0.0;

    /// <summary>
    /// 攻め・かわし（隠し能力・issue #2061・設計書25 §4.7）: 狙いの中心をゾーンの真ん中寄り（攻め）／四隅寄り（かわし）へ
    /// 動かす量[狙い散布σ（<see cref="AimSigmaXMeters"/>・<see cref="AimSigmaYMeters"/>）の何倍か／効きを通した Lv 1]。
    /// 狙いのガウスの各軸を、そのガウスの符号の向き（その球の象限の隅の向き）へ −この値×(効き(Lv)−効き(平均)) σ だけずらす
    /// （攻めは真ん中を越えない）。散らばりの広さ（制球の倍率）は掛けない＝制球とは別の軸。平均の Lv で0＝今と1ビットも同じ。
    /// </summary>
    public double AimAttackShiftSigmaPerPoint { get; init; } = 0.015;
    /// <summary>
    /// 伸びで狙いの高さを変える（配球・issue #2179・2026-12-08 オーナー決定 案A）: ストレートに決まった球の狙いを、
    /// これ × 球威の実効値（試合に入る値）の 50 からのずれ × バッテリーの配球力（(リード＋投手センスの寄与 − 50)/50）× ゾーンの半分の高さ[m] だけ上へずらす。
    /// 伸びる投手×良い捕手は高めへ・伸びない投手は低めへ（配球力が50未満なら逆）。0＝無効。
    /// </summary>
    public double AimRideHeightShiftPerEffect { get; init; } = 0.04;

    // --- 打者判断（スイング/見逃し） ---
    /// <summary>ゾーン内球へのスイング率の基準。</summary>
    public double ZoneSwingBase { get; init; } = 0.68;
    /// <summary>ゾーン外球への釣られ率（追いかけ）の基準。issue #3434 で 0.28→0.225（四死球率を実際の夏の地方大会へ近づける。8.3→11.1%）。</summary>
    public double ChaseBase { get; init; } = 0.225;
    /// <summary>選球眼が追いかけ率を下げる強さ（Discipline−50 あたり）。</summary>
    public double ChaseDisciplineSlope { get; init; } = 0.0045;
    /// <summary>選球眼がゾーン内スイング率を上げる強さ。</summary>
    public double ZoneSwingDisciplineSlope { get; init; } = 0.0015;
    /// <summary>
    /// 誘発変化合成量[m]（設計書15 Phase E-3）あたりのスイング確率補正。単一係数を符号だけ反転して対称に効く
    /// （ゾーン外+＝釣られる、ゾーン内−＝見誤って見送る）。「見え方と実軌道のズレ」の代理指標。
    /// </summary>
    public double ChaseBreakSlope { get; init; } = 0.02;
    /// <summary>
    /// ゾーン外距離[m]（設計書15 Phase E-3, <see cref="KokoSim.Engine.Match.Field.StrikeZone.DistanceOutsideM"/>）
    /// あたりのスイング確率減衰。ChaseBreakSlope の一定加算が「大外れでも変化量だけで釣れる」不自然を作らないための
    /// ガード（ゾーン内は距離=0で常に無効）。
    /// </summary>
    public double ChaseDistanceSlope { get; init; } = 0.15;
    /// <summary>
    /// ゾーン内の縁への近さ（<see cref="KokoSim.Engine.Match.Field.StrikeZone.EdgeProximity"/>、無次元 [0,1]）
    /// あたりのスイング確率減衰（issue #403 案B）。中心=恒等・縁上でこの値ぶん見送る＝「隅のいい球は見逃されやすい」。
    /// 投手は隅を狙うため小さな値でも見逃しKが強く増える（0.02 で atbat_10k の K% 帯上限を 0.230 へ再校正済み）。
    /// </summary>
    public double ZoneEdgeSwingPenalty { get; init; } = 0.02;
    /// <summary>
    /// 2ストライク時（追い込まれ）の「プレートを守る」加点（設計書01 §2③「カウントで判定」・
    /// 見逃し三振率の調査）。<see cref="BatterDecision.SwingProbability"/> はカウントを一切見ない構造だったため、
    /// 見逃し三振が三振の6割超を占めていた（実測 issue looking-strikeout-rate）。ゾーン内外どちらにも
    /// 同一値を加点する対称係数（<see cref="ChaseBreakSlope"/> と同じ1変数原則）。Brain依存の外付けパッチ
    /// （<c>PitchTacticsTwoStrikeForceSwingProb</c>）ではなく判断そのものに組み込む。0.0なら効かない
    /// （strikes未指定の呼び出しはこの係数に関わらず影響を受けない）。
    /// </summary>
    public double TwoStrikeSwingBoost { get; init; } = 0.28;
    /// <summary>
    /// 2ストライク・ゾーン内専用の縁への近さ（<see cref="KokoSim.Engine.Match.Field.StrikeZone.EdgeProximity"/>、
    /// 無次元 [0,1]）<b>2乗</b>（<see cref="TwoStrikeZoneEdgeRef"/>からの差）あたりのスイング確率減衰（issue #1967）。
    /// <see cref="ZoneEdgeSwingPenalty"/>（0〜1ストライク用・線形）とは別枠＝0〜1ストライクの見送り方は変えない。
    /// 基準点より中心側は加点・外側は減点＝2ストライクの見逃し総量を <see cref="TwoStrikeSwingBoost"/> 一律加点のみの
    /// 水準に近く保ちつつ、中心と縁の差をはっきり付ける（平均保存。投手は隅を狙うため小さな値でも強く効く）。
    /// 「見逃し三振は基本いいところに投げられた球」（オーナー方針2026-12-02）を表現。
    /// </summary>
    public double TwoStrikeZoneEdgePenalty { get; init; } = 0.3;
    /// <summary>
    /// <see cref="TwoStrikeZoneEdgePenalty"/> の基準点（縁への近さ、無次元 [0,1]）。この近さでは2ストライクの
    /// 位置依存の加減点が恒等（0）になる。<see cref="ContactModel"/>の<c>ContactQualityEdgeRef</c>と同じ
    /// 「この近さで寄与0」パターン（issue #1967）。
    /// </summary>
    public double TwoStrikeZoneEdgeRef { get; init; } = 0.76;
    /// <summary>
    /// 2ストライク・ゾーン内専用の「ストレートからの外れ」（<see cref="PitchDeception.RelativeMagnitudeM"/>[m]、
    /// ストレート自身は常に0）あたりのスイング確率減衰（issue #1967）。真ん中（縁への近さが低い）の球でも、
    /// 変化球が大きく外れていれば見送りが残る＝「狙いが外れたときだけ真ん中でも見逃し三振がありうる」
    /// （オーナー方針2026-12-02の例外）。真ん中のストレートはこの項が常に0のため <see cref="TwoStrikeZoneEdgePenalty"/>
    /// だけが効き、上限（0.98）付近まで振る。(1−縁への近さ)²を掛けて真ん中だけに絞って効かせる＝
    /// 縁は位置だけで十分見送られるため、ここへ重ねて縁・中間の見送りを過大に増やさない。
    /// </summary>
    public double TwoStrikeMiddleBreakSlope { get; init; } = 0.4;
    /// <summary>
    /// 3ボール0ストライク時のスイング確率への倍率 [0,1]（設計書01 §2③「カウントで判定」・見逃し三振率の調査）。
    /// カウント非依存の <see cref="ZoneSwingBase"/>/<see cref="ChaseBase"/> がそのまま3-0にも適用され、
    /// 実質的な「待て」がゼロだった（3-0でのスイング率が実測45%＝実野球のおよそ5〜7%を大きく上回る）。
    /// Brain依存の外付けパッチ（<c>PitchTacticsThreeZeroTakeProb</c>）ではなく判断そのものに組み込む。
    /// 1.0なら効かない（strikes/balls未指定の呼び出しはこの係数に関わらず影響を受けない）。
    /// </summary>
    public double ThreeZeroSwingFactor { get; init; } = 0.15;
    /// <summary>
    /// 初球（0-0）のスイング確率への倍率 [0,1]（issue #683）。カウント非依存の <see cref="ZoneSwingBase"/>/<see cref="ChaseBase"/>
    /// が初球にもそのまま効き、初球にスイングする割合が約46%（実野球の目安は約3割）、初球で終わる打席が22%
    /// （同1〜2割強）と「早打ち」になっていた。初球は様子を見る打者像を判断そのものに組み込む。
    /// 効くのは**ゾーン内のスイングだけ**（ゾーン外の見送り率まで下げると四球が増えすぎる）。実測（600試合）: 1.0→0.65 で初球スイング率 46%→約34%、初球で終わる打席 22%→約16%。
    /// </summary>
    public double FirstPitchSwingFactor { get; init; } = 0.65;
    /// <summary>
    /// 初球以外の「まだ追い込まれていないカウント」（0-1, 1-0, 1-1, 2-0, 2-1 など。3ボールは除く）のスイング確率への倍率
    /// （issue #683）。初球だけ見送っても打席の球数は目標まで伸びないため、序盤のカウント全体で少しだけ見ていく。
    /// 1.0なら効かない。
    /// </summary>
    public double EarlyCountSwingFactor { get; init; } = 0.82;
    /// <summary>
    /// 2ストライク後のファール割合への加算（issue #683）。追い込まれたら当てにいってファールで粘る。
    /// 全体のファール率（全投球の約18.7%＝実野球並み）は動かさず、粘りだけを足して球数を伸ばす。0は恒等。
    /// </summary>
    public double TwoStrikeFoulBonus { get; init; } = 0.10;
    /// <summary>追い込まれてのファール率（基礎＋ボーナス）の上限。</summary>
    public double TwoStrikeFoulShareMax { get; init; } = 0.90;

    // --- コンタクト（空振り/ファウル/フェア） ---
    /// <summary>空振り率のロジスティック基準（球威=打者互角時の空振り対数オッズ）。issue #2250: 回転数を球速に比例させて
    /// 判定量が平均 −6.1cm 減った分（<see cref="WhiffBreakSlope"/>×0.061）を戻した −2.52→−2.45。</summary>
    public double WhiffIntercept { get; init; } = -2.45;
    /// <summary>ミートが空振りを下げる強さ。</summary>
    public double WhiffContactSlope { get; init; } = 0.030;
    /// <summary>
    /// 平均（実効50）より上のミートが、空振りをさらに下げる強さ。ミートとパワーの釣り合い（issue #3565・2026-12-31 オーナー決定）:
    /// 合計が同じなら、ミート型は打率と三振の少なさ・パワー型は長打で勝ち、得点は近くする。以前はパワーに代償が無く、ゴロ・ライナー・フライの
    /// 全部で安打率が上がるので、打率でもパワー型が上だった。この項と <see cref="WhiffPowerAboveSlope"/>・<see cref="QualityContactAboveSlope"/>・
    /// <see cref="QualityPowerAboveSlope"/> の4つで1組。どれも平均より上の分だけ＝平均以下の打者は変わらない（平均より下にも効かせると、
    /// パワーの低い打者が得をして、開始直後の自校が相手校に大負けしやすくなった）。
    /// </summary>
    public double WhiffContactAboveSlope { get; init; } = 0.020;
    /// <summary>平均より上のパワーが空振りを上げる強さ（大振り・issue #3565）。</summary>
    public double WhiffPowerAboveSlope { get; init; } = 0.025;
    /// <summary>ゾーン外スイング時の空振り加算（対数オッズ）。</summary>
    public double WhiffOutOfZonePenalty { get; init; } = 0.85;
    /// <summary>
    /// 誘発変化量の合成量[m]（設計書15 Phase E-2, <see cref="Pitching.PitchTrajectoryFeatures.BreakMagnitudeM"/>）
    /// あたりの空振り加算（対数オッズ）。球種ランク(PitchRank)は Sharpness→rpm→変化量の経路で既に弾道へ
    /// 織り込み済みのため、旧 StuffPerPitchRank（球種ランク直参照）を本項へ完全置換した（二重計上を避ける）。
    /// </summary>
    public double WhiffBreakSlope { get; init; } = 1.2;
    /// <summary>
    /// 球威（ストレートのホップ）の差を空振りに出す傾き（issue #2029・#1987 Q72・<see cref="ContactModel.WhiffSpreadTerm"/>）。
    /// 対数オッズ/m。同じ球速の球威50のストレートからのずれに掛けるので、平均の空振り率はほとんど動かない。
    /// 目安：球威の ±10 を PC7 SwStr% で10年以内に見分けられる強さ（オーナー決定 2026-12-04）。
    /// </summary>
    public double WhiffStuffSpreadSlope { get; init; } = 7.2;
    /// <summary>
    /// キレ（変化球のストレートからの外れ）の差を空振りに出す傾き（issue #2029・<see cref="ContactModel.WhiffSpreadTerm"/>）。
    /// 対数オッズ/m。同じ球速・同じ球種のキレ50の球からのずれに掛ける。目安はキレの ±10 を10年以内。
    /// </summary>
    public double WhiffSharpnessSpreadSlope { get; init; } = 2.5;

    /// <summary>
    /// 高めの直球の伸び（issue #2178・2026-12-08 オーナー決定 案A）: ストレートの伸びのずれ（<see cref="WhiffStuffSpreadSlope"/> と同じ
    /// 「能力50の球からの変化量のずれ」[m]・実球速の割引つき）× 着弾の高さ（ゾーン中心0・上端+1・下端−1）に掛ける傾き。
    /// 伸びる球は高めで空振り↑・低めで↓、伸びない球は逆。ずれも高さも平均0なのでリーグ全体の空振り率は動かない。0＝無効。
    /// </summary>
    public double WhiffRideHeightSlope { get; init; } = 14.4;
    /// <summary>
    /// 投打差（球威 − ミート項）の対数オッズ寄与を頭打ちにする soft-cap（issue matchup-gap-saturation-k-rate）。
    /// z 寄与 = cap × tanh(d / cap)。互角近傍（|d| ≪ cap）は従来の線形と一致し、大差では ±cap で飽和する
    /// ＝A投手が格下打線から平均24三振・四球ゼロを取る「線形で飽和しない効き」を止める。0 以下＝無効（従来の線形）。
    /// 既定 1.3（導入時は 1.2）: P80(146km/h) vs B30 の d≈2.4 → 1.24（1.2 のときは 1.16）、P50 vs B45（d≈0.15）は不変。平均同士（atbat_10k）は帯内のまま。
    /// </summary>
    public double WhiffMatchupCap { get; init; } = 1.3;

    /// <summary>
    /// 空振りの対数オッズ（ゾーン外の加算の前）の上の頭打ちの膝（issue #2273・案B2）。z ≤ 膝は恒等、超えた分は
    /// 膝 + 幅×(1−exp(−(z−膝)/幅))＝上限 膝+幅。能力や隠し能力が全部最大に重なった裾だけを潰す。
    /// </summary>
    public double WhiffLogitCapKnee { get; init; } = -0.75;
    /// <summary>上の頭打ちの幅（上限＝膝＋幅）。0 以下＝無効（従来どおり）。</summary>
    public double WhiffLogitCapWidth { get; init; } = 0.5;

    /// <summary>
    /// 誘発変化合成量[m]の欺瞞効果を実球速で割り引く基準球速[km/h]（issue #837・設計書21 §3.5。
    /// 「効きの入口」の5つ目）。この球速以上は満額（割引なし）、それ未満は実球速との比を
    /// <see cref="BreakDeceptionExponent"/> 乗して割引く（<see cref="ContactModel.BreakDeceptionFactor"/>）。
    /// 遅い球ほど打者が軌道を見る時間が長く、誘発変化（ホップ）に欺かれにくい＝「変化量は実球速のまま
    /// 寝かせていない」非対称（球速の有利は反応球速で寝るのに変化量の有利は寝ない）を正す。
    /// Lv35格子投手（125km/h・<c>MatchupGridRegressionTests</c>）の変化球（スライダー比0.90＝約112.5km/h）が
    /// 割引を受けない水準に置く＝格下格子（<c>average_p35_b75</c>）の裾を動かさない。既定はストレート単体の
    /// 平均実球速（<see cref="StuffBaseVelocityKmh"/>）より更に低い108（実測で校正。issue #837）。
    /// </summary>
    public double BreakDeceptionRefKmh { get; init; } = 108.0;
    /// <summary>
    /// <see cref="BreakDeceptionRefKmh"/> 未満の球速に対する割引の強さ（指数）。0以下＝無効（割引なし・従来どおり）。
    /// 実測（<c>AbilitySweep.VelocityLadderKmh</c> 100〜150km/h の梯子・<c>LowTierRegressionTests</c> 完封され率）
    /// で校正: 最速100km/hの投手が150km/hと同じだけ抑える逆転を解消し、速いほど単調に失点が減る形にする。
    /// <para>issue #2250（2026-12-10）: 1.5→0（無効）。逆転の元だった「遅い球ほどホップが大きい」は回転数を代表の球速に比例させて
    /// 回転の側で消えた。残すと遅い投手だけ二重に割り引かれる（最速 110→150 の相手得点の差 −5.78／外すと −4.17・main −1.81）。
    /// 式（<see cref="ContactModel.BreakDeceptionFactor"/>）は残す＝指数を戻せば元の割引。</para>
    /// </summary>
    public double BreakDeceptionExponent { get; init; } = 0.0;

    // --- 打者の「慣れ」（設計書02 §2.3b・issue times-through-order-familiarity） ---
    // 同一投手との試合内の対戦回数（打席の頭で数える・継投でその投手に対して0から）が増えるほど
    // コンタクト（空振り対数オッズ）と選球（追いかけ率）が控えめに良くなる。個人スキル SecondTimeThrough
    // （打者一巡で投手側が落ちる）は一般則の上の個人差として残す。
    /// <summary>1打席あたりの空振り対数オッズ低下。既定 0.08 ＝ 3打席目（蓄積2）で −0.16 ≒ ミート+5相当。</summary>
    public double FamiliarityWhiffPerPa { get; init; } = 0.08;
    /// <summary>1打席あたりの追いかけ率（ゾーン外スイング確率）低下。</summary>
    public double FamiliarityChasePerPa { get; init; } = 0.008;
    /// <summary>蓄積の上限打席数（これ以上は慣れが進まない）。</summary>
    public int FamiliarityMaxPa { get; init; } = 3;
    /// <summary>
    /// 慣れを万能にしない（§2.3b）: 誘発変化合成量[m]が大きい球ほど慣れの効きを割り引く（1 − これ×変化量、下限0）。
    /// 既定 1.2 ＝ 変化量 0.4m の球で効きが 52%、0.8m 超では 0。制球で散らす投手ほど進みにくい表現は係数の器のみ（未接続）。
    /// </summary>
    public double FamiliarityBreakDiscountPerM { get; init; } = 1.2;

    // --- 球種の慣れ（設計書02 §2.3b 案A・issue #836） ---
    // 対戦回数の慣れ（上）とは別軸。配球で同じ球種が連投されると、その球種だけ「見慣れ度」が指数移動平均
    // （<see cref="PitchFamiliarityTracker.Advance"/>）で溜まり、空振りにくく・打球の質も上がる。持ち球が
    // 少ない／偏った投手ほど同じ球種が連投されやすく、自然に見慣れ度が溜まりやすい（新しい特徴量は持たない）。
    /// <summary>見慣れ度の毎球の減衰率λ。1に近いほど記憶が長く残る（0.85＝半減期約4.3球）。</summary>
    public double PitchFamiliarityDecay { get; init; } = 0.85;
    /// <summary>
    /// 見慣れ度の基準値。平均的な持ち球構成（ストレート＋変化球2つ・均等配球）の定常値ではなく、実際の生成ロスターで中立になるよう測った値（PR #888）に置くことで、
    /// 平均的な投手では効き（<see cref="ContactModel.PitchFamiliarityEffect"/>）が0＝得点環境の平均を動かさない。
    /// </summary>
    public double PitchFamiliarityBaselineLevel { get; init; } = 0.7;
    /// <summary>
    /// 球種ランク（50からの差）1点あたりの割引[0,1]にクランプ。高ランク（キレ・球威）の球ほど
    /// 慣れられても効きを打ち消す（§2.3b「慣れを万能にしない」）。
    /// </summary>
    public double PitchFamiliarityRankDiscountPerPoint { get; init; } = 0.01;
    /// <summary>見慣れ度の効き1単位あたりの空振り対数オッズ低下。</summary>
    public double PitchFamiliarityWhiffPerLevel { get; init; } = 0.05;
    /// <summary>見慣れ度の効き1単位あたりの打球品質の加点。</summary>
    public double PitchFamiliarityQualityPerLevel { get; init; } = 0.01;
    /// <summary>
    /// 球種ごとの慣れの強さ（issue #3256）。載っている球種だけ、球種の慣れ（見慣れ度）の効きに倍率を掛け、対戦回数の慣れの
    /// 「変化量が大きいほど慣れられにくい割引」（<see cref="FamiliarityBreakDiscountPerM"/>）を外せる。載っていない球種は今のまま。
    /// スローカーブだけ載せる＝「混ぜると強く、続けると弱い」（たまに混ぜれば見慣れ度が基準より低く効きが投手有利に、続ければ打者有利に大きく振れる）。
    /// </summary>
    public IReadOnlyList<PitchFamiliarityTypeCoefficients> PitchFamiliarityByType { get; init; } = DefaultPitchFamiliarityByType;

    private static readonly PitchFamiliarityTypeCoefficients[] DefaultPitchFamiliarityByType =
    {
        new() { Type = PitchType.SlowCurve, WhiffScale = 12.0, QualityScale = 12.0, IgnoreBreakDiscount = true },
    };

    private static readonly PitchFamiliarityTypeCoefficients NeutralFamiliarity = new() { Type = PitchType.Fastball };

    /// <summary>球種→慣れの強さ。載っていなければ倍率1・割引あり（今のまま）。</summary>
    public PitchFamiliarityTypeCoefficients FamiliarityFor(PitchType type)
    {
        foreach (var f in PitchFamiliarityByType)
        {
            if (f.Type == type) return f;
        }
        return NeutralFamiliarity;
    }

    // --- 対左投手経験（設計書02 §2.3「左のプレミア」・issue #1072） ---
    // §2.3b の試合内の慣れ（同一投手との対戦回数）とは別レイヤーの恒久寄りの個人差。
    // 加重打席数（公式戦1.0／練習試合0.5・Q38と同じ重み分け）で蓄積し、§2.3bと同じ「ロジットへの加減算」の
    // 形で空振り・追いかけ率へ乗せる。右投手には一切効かない（呼び出し側が deficit=0 を渡す・不変条件#1）。
    /// <summary>対左投手の経験不足1点（deficit∈[0,1]、1＝未経験）あたりの空振り対数オッズ上昇。</summary>
    public double LeftInexperienceWhiffPerDeficit { get; init; } = 0.19;
    /// <summary>対左投手の経験不足1点あたりの追いかけ率（ゾーン外スイング確率）上昇。</summary>
    public double LeftInexperienceChasePerDeficit { get; init; } = 0.045;
    /// <summary>
    /// 経験不足が0になる加重打席数（<see cref="Batting.ContactModel.LeftExperienceDeficit"/> は線形）。
    /// 既定100＝50打席で半分・100打席でほぼ克服（オーナー決定2026-11-17）。
    /// </summary>
    public double LeftExperienceFullPa { get; init; } = 100.0;
    /// <summary>対左投手経験の蓄積: 公式戦の1打席の重み（Q38と同じ重み分けの流儀）。</summary>
    public double LeftExperienceOfficialPaWeight { get; init; } = 1.0;
    /// <summary>対左投手経験の蓄積: 練習試合・紅白戦の1打席の重み（Q38と同じ流儀）。</summary>
    public double LeftExperiencePracticePaWeight { get; init; } = 0.5;

    // --- 投法（サイドスロー）の見慣れなさ（設計書02 §2.2・§2.3b・issue #1974） ---
    // 対左投手経験（上）と違い蓄積値を持たない恒久の構造差: 「同じ側の打者×横手投手」のときだけ常に乗る
    // 固定の不利（対左経験の deficit=1.0 相当）。打者側の対応力を下げるだけ＝投手の能力は水増ししない
    // （不変条件#1）。呼び出し側（上手投手・反対側の打者）は常に0＝1ビットも変わらない。係数は控えめ
    // （対左経験の係数より小さく始める。ability-sweep で見て要れば調整）。
    /// <summary>同じ側の打者×横手投手のときの空振り対数オッズ上昇。</summary>
    public double SidearmSameSideWhiffBonus { get; init; } = 0.10;
    /// <summary>同じ側の打者×横手投手のときの追いかけ率（ゾーン外スイング確率）上昇。</summary>
    public double SidearmSameSideChaseBonus { get; init; } = 0.025;

    // --- 腕の振り（隠し能力・issue #2062・設計書25 §4.7） ---
    // 変化球のときだけ、打者が変化球に気づくのが遅れる＝ボール球を振る・空振りが増える。変化量（弾道）は変えない。
    // 入力は効きの入口（AbilityEffect.Pitching）を通した実効Lvの平均からのずれ（PitchPlan.ArmDeceptionLv）＝平均の投手・ストレートは0。
    /// <summary>腕の振りの実効Lv 1あたりの、変化球の追いかけ率（ゾーン外スイング確率）の上昇。</summary>
    public double ArmDeceptionChasePerLevel { get; init; } = 0.0045;
    /// <summary>腕の振りの実効Lv 1あたりの、変化球の空振り対数オッズの上昇。</summary>
    public double ArmDeceptionWhiffPerLevel { get; init; } = 0.030;

    // --- 変化球対応（隠し能力・issue #2048・設計書25 §4.7・2026-12-09 オーナー決定「案A」） ---
    // 投手の「腕の振り」（#2062）と対＝同じ2経路（追いかけ率・空振り）に符号だけ逆で効く。変化球のときだけ、
    // 打者が変化量に付いていける＝ボール球を振る・空振りが減る。変化量（弾道）は変えない。入力は効きの入口
    // （AbilityEffect.Batting）を通した実効Lvの平均からのずれ（BatterCurveballAdjustment.EffectLv）＝平均の打者・ストレートは0。
    // 係数は腕の振りと同じ大きさ（2026-12-08 の試作測定・ability-readability で ±10 が4.0年）。
    /// <summary>変化球対応の実効Lv 1あたりの、変化球の追いかけ率（ゾーン外スイング確率）の低下。</summary>
    public double BatterCurveballAdjustmentChasePerLevel { get; init; } = 0.0045;
    /// <summary>変化球対応の実効Lv 1あたりの、変化球の空振り対数オッズの低下。</summary>
    public double BatterCurveballAdjustmentWhiffPerLevel { get; init; } = 0.030;

    // --- 左右の得意・苦手（投手・隠し能力・issue #2073・2026-12-09 オーナー決定・設計書25 §4.7） ---
    // 打者の打席側（スイッチは解決済みの側）が投手の投げ手と同じ球だけ、空振りの対数オッズに足す（Pitching.PitcherPlatoon）。
    // 入力は効きの入口（AbilityEffect.Pitching）を通した実効Lvの平均からのずれ＝反対側の打者・平均の投手は0。
    // 横手の見慣れなさ（SidearmSameSideWhiffBonus）とは足し算で別物: あちらは投法で決まる「同じ側」の平均の上乗せ（全員に同じ量・
    // 追いかけ率にも効く）、こちらは平均0の個人差（空振りだけ）。平均の横手投手はこれまでどおり横手の分だけ＝平均を二重に数えない。
    // 「同じ側か」の判定は両方とも Batting.SameSidePitcher.IsSameSide の1か所。係数は腕の振り（ArmDeceptionWhiffPerLevel）と同じ桁。
    /// <summary>左右の得意・苦手（投手）の実効Lv 1あたりの、同じ側の打者の空振り対数オッズの上昇。</summary>
    public double PitcherPlatoonWhiffPerLevel { get; init; } = 0.030;

    // --- 際どい球の判定（フレーミング・捕手の隠し能力・issue #2072・2026-12-10 オーナー決定・設計書25 §4.4） ---
    // 見送った球のうち、縁への符号付き距離（StrikeZone.SignedEdgeDistanceM・内側が負）が帯の内側の球だけ、ストライクと判定される確率を
    //   p = σ(−距離/スケール + 補正(カウント) + 捕手のフレーミング[logit])
    // で決め、専用の Fork で1回引く（Match.AtBat.UmpireCall）。帯の外は今までどおりゾーンの内外で機械的に決まる。審判の個性は入れない（全員同じ）。
    // 補正はカウントで2本（2ストライク／それ以外）: 帯に残る見送りはボール側に偏る（2ストライクでは際どい球を打者が振って片付けるぶん強く偏る）
    // ＝補正0の対称なロジスティックだと平均の捕手で見逃しのストライクが増える。2本の補正で、平均の捕手（フレーミング0）のときの帯内の
    // ストライク率をカウントごとに旧コード（機械判定）とそろえた（2026-12-11 実測・本実装の測り直し）。
    /// <summary>確率で判定する帯の幅[m]（縁から内外それぞれ）。0 にすると帯が無くなり、旧コード（機械判定）と1ビットも同じ。</summary>
    public double UmpireEdgeBandM { get; init; } = 0.05;
    /// <summary>ロジスティックのスケール[m]（縁から1スケール離れるごとに対数オッズが1動く）。</summary>
    public double UmpireEdgeScaleM { get; init; } = 0.025;
    /// <summary>2ストライクのときの補正[logit]。平均の捕手で帯内のストライク率を旧コードにそろえる。</summary>
    public double UmpireEdgeBiasTwoStrikes { get; init; } = -0.933;
    /// <summary>0〜1ストライクのときの補正[logit]。同上。</summary>
    public double UmpireEdgeBiasOther { get; init; } = -0.215;

    // --- リリースの高さ（投げ方の癖・issue #2078・2026-12-05 オーナー承認） ---
    /// <summary>
    /// リリースの高さのずれによる入射角の変化（<see cref="Pitching.ReleaseHeight.ApproachAngleShiftDeg"/>・＋＝急に入る）1°あたりの、
    /// 空振り対数オッズの変化。項＝これ×(−Δ入射角)×着弾の高さ（ゾーン中心0・縁±1）＝高いリリースは高めの空振り↓・低めの空振り↑。
    /// 大きさ「中」＝1σ（0.12m）で縁の球に ±0.10 logit。値の根拠は data/coefficients.yaml のコメント。0＝無効。
    /// </summary>
    public double ReleaseHeightWhiffPerApproachDeg { get; init; } = 0.2435;

    /// <summary>
    /// コンタクトのうちファウルになる割合。方位角が±45°を越えて幾何的にファウルになる分は別枠で、
    /// issue #262 で打球方向が広がった結果その別枠が増えたため、ここを 0.40→0.35 に下げて総ファウル率を保つ。
    /// </summary>
    public double FoulShare { get; init; } = 0.35;

    // --- 球威（stuff）の算出 ---
    /// <summary>
    /// 基準球速[km/h]（この球速で stuff=0 寄与）。リーグ平均投手の平均リリース球速
    /// （最速 <see cref="Players.PitcherAttributes.LeagueAverage"/> 132km/h − 平均ドロップ4km/h）に置く。
    /// ここを母平均に合わせておくことで <see cref="StuffPerKmh"/> を振っても平均球威が動かない＝帯中立。
    /// </summary>
    public double StuffBaseVelocityKmh { get; init; } = 128.0;
    /// <summary>
    /// 球速1km/hあたりの stuff 寄与（対数オッズ）。球速Level→km/h の傾き 0.47 と掛けて
    /// <b>球速1レベル ≈ ミート2レベル</b>（<see cref="WhiffContactSlope"/> の約2倍・issue #578 で球速の価値を倍に引き上げた）
    /// になるよう定める。数字の経緯は data/coefficients.yaml のコメントに残す。
    /// ⚠ 0.47 は Lv≦50 の傾き。Lv&gt;50 は <see cref="Players.PitcherAttributes.VelocitySlopeAboveKneeKmhPerLevel"/>=0.36
    /// （issue velocity-kmh-mapping-flatten-top）＝上位では球速Lv1 の空振り価値が 0.36/0.47 に下がる（物理は km/h のまま）。
    /// </summary>
    public double StuffPerKmh { get; init; } = 0.128;

    /// <summary>反応に使う球速[km/h]からの腕の振り成分の球威（<see cref="StuffBaseVelocityKmh"/>・<see cref="StuffPerKmh"/>）。</summary>
    public double ArmStuff(double reactionVelocityKmh) => (reactionVelocityKmh - StuffBaseVelocityKmh) * StuffPerKmh;

    // --- 打球生成 ---
    /// <summary>
    /// 打球初速上限[km/h] の切片（パワー0相当）。設計書02は 100 + P×0.6 だが伸び不足のため係数化。
    /// issue homerun-rate-explodes-at-high-power（2026-08-18）: 旧 125+0.82P は P90 で 199 km/h（MLB全史最速級）・
    /// P70 で 182 と上位が急峻で、B/A校同士の試合が 5〜10 本塁打/試合になっていた。P50 の 166 を固定したまま
    /// 傾きを 0.50 へ寝かせる（141+0.50P: P30 156／P70 176／P90 186／P99 190.5）。P&lt;50 は +6 km/h 以内の差
    /// （P30 150→156）で弱小校の本塁打はほぼ動かない。傾き 0.40 以下は強豪同士の打率が .20 に落ちる（安打も
    /// 初速に依る）ので採らない。帯は本塁打率 1.4%／二塁打÷本塁打 3.5 へ再校正。
    /// </summary>
    /// <remarks>issue #2131（2026-12-06・オーナー承認）: 141＋0.50 → 121.5＋1.0（表示パワー20＝物理39 を軸に強打者ほど上げる）、帯テストの経路で本塁打が出過ぎたため切片を 118.5 へ。経緯は coefficients.yaml。
    /// issue #2142（2026-12-07・オーナー承認）: 118.5＋1.0 → 143.5＋0.5＋強打者の上乗せ（物理パワー60 超に 0.75）。非力なチームが格上に完封されすぎたため。経緯は coefficients.yaml。</remarks>
    public double ExitVeloInterceptKmh { get; init; } = 143.5;
    /// <summary>打球初速上限[km/h] のパワー1あたり係数。</summary>
    public double ExitVeloPerPower { get; init; } = 0.5;
    /// <summary>
    /// 強打者の上乗せの境目（物理パワー）。これを超えた分にだけ <see cref="ExitVeloPowerBonusPerPower"/> を足す（折れ線）。
    /// issue #2142（2026-12-07・オーナー承認）: 非力な打者の満初速は上げずに、強打者だけ飛ばす。60＝表示 約62。
    /// </summary>
    public double ExitVeloPowerBonusThreshold { get; init; } = 60.0;
    /// <summary>境目を超えたパワー1あたりの満初速の上乗せ[km/h]。0＝直線のまま（恒等）。</summary>
    /// <remarks>issue #2142（2026-12-07・オーナー判断）: 1.0→0.75。1.0 だと全員パワー99 のチームが極端な値の健全範囲を超えた。</remarks>
    public double ExitVeloPowerBonusPerPower { get; init; } = 0.75;
    /// <summary>
    /// コンタクト品質(0〜1)の平均（互角時）。issue #262 で打球が野手の間を抜けやすくなった分を 0.62→0.60 で吸収していたが、
    /// issue homerun-rate-explodes-at-high-power（2026-08-18）で本塁打判定の正し＋初速上限の上位圧縮により本塁打が
    /// 安打から抜けた分（AVG .253→.235〜.243＝帯の床）を 0.62 へ戻して補う（AVG .242〜.253＝改定前と同水準）。
    /// 同日、投手の打球品質寄与 ×3（issue pitcher-barely-affects-contact-quality）で母集団の打率が −.009 動く分を
    /// 0.63 で戻す（AVG .240〜.250。0.64 だと夏場帯 4.90–5.80 を 5.90 で越える）。
    /// issue #1904（2026-12-04）: 内野手が頭上を越える低い飛球を降下区間で捕るようにした（角度8〜12°・初速125〜140km/h の
    /// 安打率 .99→.81）分、母集団の打率が −.019・長打率 −.019 動いた（AVG .236〜.245・SLG .330〜.348＝帯の床割れ）。
    /// 打球全体の質を 0.635→0.660 で少し上げて戻す（10000打席×seed 42/7/2024: AVG .253〜.262・SLG .365〜.383。main は
    /// AVG .255〜.265・SLG .349〜.367）。抜けたのは単打なので、打率を戻すと長打率は少し上へ出る。0.650 では打率が main より
    /// −.009 低いままで、強豪ティアの敵AIの継投が目安の下限 0.8 を割った（AiSubstitutionFrequencyTests の B=0.76）。
    /// issue #3434（2026-12-28・オーナー承認）: 0.660→0.650。四死球を増やした分の得点を戻す（10県の夏の打率 .296→.280・実際 .275）。
    /// </summary>
    public double QualityMean { get; init; } = 0.650;
    /// <summary>コンタクト品質へのミート寄与((Contact−50)あたり)。</summary>
    public double QualityContactSlope { get; init; } = 0.0020;
    /// <summary>平均より上のミートが、芯で捉える強さをさらに上げる分（issue #3565）。</summary>
    public double QualityContactAboveSlope { get; init; } = 0.0008;
    /// <summary>平均より上のパワーがコンタクト品質を下げる強さ（強く振るほど芯を外しやすい・issue #3565）。
    /// 満初速（<see cref="ExitVeloPerPower"/>）は変えない＝当たれば飛ぶ。</summary>
    public double QualityPowerAboveSlope { get; init; } = 0.0012;
    /// <summary>コンタクト品質の標準偏差。</summary>
    public double QualitySigma { get; init; } = 0.17;
    /// <summary>コンタクト品質の上限（クランプ値。バレル＝1超で満初速を少し越える）。下限は <c>ContactModel.QualityMin</c>（品質の定義域の端で固定）。</summary>
    /// <remarks>issue #2131（2026-12-06・オーナー承認）: 1.05→1.3（芯の当たりの裾から本塁打を出す）。</remarks>
    public double QualityMax { get; init; } = 1.3;
    /// <summary>打球角度: 弾道1のときの平均角[deg]。</summary>
    public double LaunchAngleAtLt1 { get; init; } = -5.0;
    /// <summary>打球角度: 弾道100のときの平均角[deg]。</summary>
    public double LaunchAngleAtLt100 { get; init; } = 26.0;
    /// <summary>打球角度の標準偏差[deg]。12.0→11.7（issue #2091・2026-12-06 オーナー承認）: 投球の高さの項
    /// （<see cref="LaunchAnglePerPitchHeightEdgeDeg"/>）で広がった角度の散らばりを今と同じ（SD 17.0）に戻す。</summary>
    public double LaunchAngleSigma { get; init; } = 11.7;
    /// <summary>
    /// 芯を食った当たりの角度の上側の締まり（issue #976・2026-11-15 監督決定 案c）: 初速係数（満初速に対する比・
    /// <see cref="MinQualityVeloFactor"/> 〜 1.05 弱）がこの膝を超えた分だけ、角度のばらつきの<b>上側</b>（平均角より上へ
    /// 振れた分）を (1 − <see cref="LaunchAngleUpperHardSlope"/>×超過) 倍に締める（下限 <see cref="LaunchAngleUpperHardFloor"/>）。
    /// 下側（ゴロ側）と、膝より弱い当たりの角度は変えない。乱数の引き方も変えない（同じ1本を引いて符号で倍率を選ぶ）。
    /// <para>狙い: 強い当たりは打ち上げ過ぎず低く鋭い打球になる＝柵を越える高さには上がらず、<b>同じ強さのまま</b>
    /// フェンス際・外野の間へ届く長打になる。弱い外野フライ（アウト）はライナーの単打に変わらない＝打率を上げない。
    /// 初速そのものを削る案（初速の膝）は外野の間を抜く二塁打まで単打・凡打に落とし（二塁打率 4.5→3.3%）、
    /// 全打球一律に上側を締める案はフライのアウトがライナーの単打になって打率が上がった（.253→.282）ので採らない。</para>
    /// <para>いまの傾き <see cref="LaunchAngleUpperHardSlope"/> は 0＝この締めは無効（issue #2131）。経緯・校正の数字は
    /// data/coefficients.yaml のコメントと issue #976 の PR に残す。0以下＝無効（対称）。</para>
    /// </summary>
    public double LaunchAngleUpperHardKnee { get; init; } = 0.83;
    /// <summary>膝を超えた初速係数1あたりの上側の締まり。<see cref="LaunchAngleUpperHardKnee"/> 参照。</summary>
    /// <remarks>issue #2131（2026-12-06・オーナー承認）: 6.0→0（無効）。打球の抗力 1.2 倍で飛距離が現実並みになり不要。</remarks>
    public double LaunchAngleUpperHardSlope { get; init; } = 0.0;
    /// <summary>芯を食った当たりの上側の倍率の下限。<see cref="LaunchAngleUpperHardKnee"/> 参照。</summary>
    public double LaunchAngleUpperHardFloor { get; init; } = 0.2;

    /// <summary>角度の上側（平均より上へ振れた分）に掛ける倍率（1＝対称）。<paramref name="veloFactor"/> は初速係数。</summary>
    public double UpperAngleFactor(double veloFactor)
        => LaunchAngleUpperHardKnee > 0.0 && LaunchAngleUpperHardSlope > 0.0 && veloFactor > LaunchAngleUpperHardKnee
            ? Math.Max(LaunchAngleUpperHardFloor, 1.0 - LaunchAngleUpperHardSlope * (veloFactor - LaunchAngleUpperHardKnee))
            : 1.0;

    /// <summary>
    /// ミートによる打球角度σの締まり（issue ai-roster-power-top-tier-all-sluggers, 2026-08-18）。
    /// σ × (1 − これ×(Contact−50))（下限 <see cref="LaunchAngleSigmaContactFloor"/>）。ミートが良いほど角度のばらつきが小さく
    /// ＝ゴロ・ポップが減ってライナー帯（安打）に集まる。本塁打帯（25〜35°）は平均角（弾道）から遠いので増えない
    /// ＝ミートは「安打を生む」「パワーは本塁打を生む」の分業。0 で無効。
    /// </summary>
    /// 0.010: C90 で σ×0.6（下限）＝AVG .353→.380／HR 4.2→1.9%（P60・D投手）、C30 で σ×1.2。母集団は AVG .249→.252・HR 1.67→1.60%。
    public double LaunchAngleSigmaPerContact { get; init; } = 0.010;
    /// <summary>ミートによる角度σ倍率の下限。</summary>
    public double LaunchAngleSigmaContactFloor { get; init; } = 0.6;
    /// <summary>
    /// 球種の誘発縦変化による打球角度シフト（issue #835）: + <see cref="LaunchAnglePerVerticalBreakM"/> ×
    /// (<see cref="Pitching.PitchTrajectoryFeatures.InducedVerticalBreakM"/> − <see cref="LaunchAngleBreakRefM"/>)。
    /// 縦に落ちる球（フォーク・チェンジアップ等、誘発縦変化が負または小さい）ほど打球角度が下がりゴロが増える。
    /// 基準 <see cref="LaunchAngleBreakRefM"/> はストレート相当の誘発縦変化（他のbreak系refと同じ0.47）に
    /// 揃えてあるため、球種ごとの回転軸を初導入した今回もストレート中心の既存バランスはほぼ恒等。
    /// </summary>
    public double LaunchAnglePerVerticalBreakM { get; init; } = 15.0;
    /// <summary>
    /// 打球角度シフトの基準となる誘発縦変化[m]。ストレート単体の誘発縦変化（他のbreak系refと同じ0.47）ではなく、
    /// 既定配球（ストレート比0.55・残りを変化球で等分、design02 §2.1既定のrpm_scale/tilt）での
    /// 「誘発縦変化の打席加重平均」に合わせてある。ここをストレート単体値(0.47)にすると、変化球を持つ投手が
    /// 多い母集団全体の平均打球角度が恒常的に下がり、本塁打率が校正前の帯から大きく外れる（issue #835 実測）。
    /// issue #2250: 回転数を球速に比例させてストレートの誘発縦変化が平均 −5.7cm 減った分を戻した 0.20→0.143。
    /// </summary>
    public double LaunchAngleBreakRefM { get; init; } = 0.143;
    /// <summary>
    /// 変化球の打球角度シフト[deg/m]（issue #911・<see cref="PitchDeception.LaunchAngleShiftDeg"/>）: 同じ投手のストレートからの
    /// 本塁での縦の外れ（誘発縦変化の差＋球速差による重力落下の差）1mあたり。ストレートより沈む球はボールの上を叩いて
    /// ゴロになる。ストレート自身には効かない。
    /// </summary>
    public double LaunchAnglePerRelativeDropM { get; init; } = 10.0;
    /// <summary>
    /// 投球の高さによる打球角度のずれ（issue #2091・2026-12-05 オーナー決定「中」）: ゾーンの縁（上端・下端）で角度の中心を
    /// これだけ上下にずらす[deg]（高め＝打ち上がる・低め＝ゴロ）。ゾーン中心（<see cref="Field.StrikeZone.CenterY"/>）からの
    /// 高さのずれに比例し、ゾーンの外は縁の値で打ち切る（<see cref="ContactModel.PitchHeightLaunchShiftDeg"/>）。
    /// 上下対称・角度だけ（初速は縁への近さの項が既に効いている）。0＝無効。
    /// </summary>
    public double LaunchAnglePerPitchHeightEdgeDeg { get; init; } = 5.0;
    /// <summary>
    /// ゴロを打たせる投手（隠し能力 <see cref="Players.HiddenTraitCatalog.PitcherGroundball"/>・issue #2151・2026-12-08 オーナー決定の案1）:
    /// ゴロになった打球（角度が <see cref="PitcherGroundballExitMaxLaunchDeg"/> 未満）に限り、初速を (1 − これ×max(0, 値[deg])) 倍する
    /// （<see cref="ContactModel.PitcherGroundballExitFactor"/>）。球の重さ（#2055）と同型。ゴロを打たせる側（＋）だけ＝フライを打たせる投手の
    /// ゴロは強くしない（±対称だと相手打者の弾道との組で向きが逆になった）。
    /// 平均の投手（0°）・0 で無効＝今と1ビットも同じ。
    /// </summary>
    public double PitcherGroundballExitPerDeg { get; init; } = 0.02;
    /// <summary>上の初速の割引をかける打球角度の上限[deg]（これ未満＝ゴロ。Statcast の GB の定義と同じ 10°）。</summary>
    public double PitcherGroundballExitMaxLaunchDeg { get; init; } = 10.0;
    /// <summary>
    /// 変化球の判定量の重み（issue #911・<see cref="PitchDeception.BreakM"/>）: 判定量＝そのストレートの誘発変化の合成量＋
    /// これ×ストレートからの外れ[m]。空振り・チェイス・打球質・タイミング・慣れの割引がすべてこの判定量を読む。
    /// </summary>
    public double RelativeBreakWeight { get; init; } = 0.16;
    /// <summary>
    /// 手元で落ちる球の空振り（issue #3255・<see cref="PitchDeception.LateDropM"/>）: 空振りの対数オッズに
    /// これ×(手元の落ち[m] − <see cref="LateDropRefM"/>) を足す。手元の落ち＝ストレートに近い速さで、横に逃げずに縦に大きく沈む量
    /// （球種の名前は読まない・不変条件#1）。0＝無効＝今と1ビットも同じ。
    /// </summary>
    public double LateDropWhiffPerM { get; init; } = 9.0;
    /// <summary>
    /// 手元で落ちる球の打球の質（issue #3255・<see cref="PitchDeception.LateDropQualityShift"/>）: コンタクトの質に
    /// これ×手元の落ち[m] を足す（負＝当たっても球の上を叩いて弱い）。基準は引かない＝落ちない球の打球は変わらない。0＝無効。
    /// </summary>
    public double LateDropQualityPerM { get; init; } = -1.3;
    /// <summary>
    /// 手元の落ちの基準[m]（issue #3255）: 空振りで全投球から引く＝リーグ全体の空振り率を今と揃え、手元で落ちる球の差だけを残す
    /// （#2047 の緩急と同じ作法）。値はスイングあたりの平均の実測
    /// （相手校どうし6,000試合で 0.0032m・#3382 で相手校の持ち球が全員フォークでなくなった後の値）。
    /// </summary>
    public double LateDropRefM { get; init; } = 0.003;
    /// <summary>手元の落ちの閾[m]（issue #3255）: 本塁での縦の外れ（下向き）から横の外れ（重み付き）を引いた値のうち、これを超えた分だけを数える。</summary>
    public double LateDropThresholdM { get; init; } = 0.30;
    /// <summary>
    /// 手元の落ちの横の重み（issue #3255）: 縦の外れから引く横の外れの倍率。1より大きい＝横に曲がる球（スライダーなど）は縦にも沈んでいても
    /// 軌道の早い段階で見分けられる、として手元の落ちに数えない。
    /// </summary>
    public double LateDropHorizontalWeight { get; init; } = 1.5;
    /// <summary>
    /// 手元の落ちの速さの窓[s]（issue #3255）: ストレートとの飛翔時間の差がこれに達すると0（見分けがつく）。差0以下で満額、その間は直線で減る。
    /// </summary>
    public double LateDropFlightTimeWindowS { get; init; } = 0.08;
    /// <summary>方位角の残差（引っ張り/流しを引いた後のばらつき）の標準偏差[deg]。</summary>
    public double BearingSigma { get; init; } = 19.0;
    /// <summary>芯を外すと初速が落ちる度合い（品質1で満初速, 0で係数分だけ残る）。</summary>
    public double MinQualityVeloFactor { get; init; } = 0.55;
    /// <summary>
    /// 芯を外した当たり（issue #759）: 品質がこれ未満の裾だけ初速カーブを下へ曲げる。0以下＝無効（従来の直線）。
    /// 直線のままだと最悪の当たりでも満初速の約57%（≈89km/h）残り、ボテボテのゴロが1球も生まれなかった。
    /// 引く乱数は増やさない（品質の値から決まる）＝乱数の消費順は不変。
    /// </summary>
    public double MishitQualityThreshold { get; init; } = 0.40;
    /// <summary>芯を外した当たり（issue #759）: 品質の下限（0.05）での初速係数。閾値の点で従来の直線へつながる。</summary>
    public double MishitVeloFactorFloor { get; init; } = 0.20;

    // ポップフライ（issue #830 ②）。芯の下を叩いた打球は真上に近く上がって内野で捕られる。品質の低い当たりの一部を
    // ポップフライの角度・初速へ差し替える。判定は打席の本流から Fork した専用ストリームで引く＝本流の乱数順は不変。
    /// <summary>ポップフライ（issue #830 ②）: 芯を外した当たりがポップフライ（真上に近く上がる遅い打球）になる割合の上限。品質が下限のとき満額、popup_quality_max で0。
    /// issue #1065（2026-11-17）で 0.45→0.10＝内野フライのアウト過多（打球の12%超）を目標帯（4〜6%）へ校正（0.07 は夏場の得点帯を超える）。</summary>
    /// <remarks>issue #2131（2026-12-06・オーナー承認）: 0.10→0.05。打球の抗力でフライが短くなり内野フライのアウトが 4.1本/試合へ増えたのを 3.6本へ戻す。</remarks>
    public double PopupShare { get; init; } = 0.05;
    /// <summary>ポップフライ（issue #830 ②）: この品質未満の当たりだけポップフライになりうる。</summary>
    public double PopupQualityMax { get; init; } = 0.65;
    /// <summary>ポップフライ（issue #830 ②）: 元の打球角度がこれ以上の当たりだけポップフライになりうる[度]（球の下を叩いた当たり。
    /// ゴロ（ボテボテの内野安打の源）は差し替えない）。</summary>
    public double PopupMinLaunchDeg { get; init; } = 20.0;
    /// <summary>ポップフライ（issue #830 ②）: 確率のうち品質の低さに比例させる割合（0＝品質上限未満なら一律、1＝品質の低さに比例）。
    /// 1 だと弱い打者に集中し、格上との差（投打の格子・低ティアの帯）を広げすぎる。</summary>
    public double PopupWeaknessWeight { get; init; } = 0.0;
    /// <summary>ポップフライ（issue #830 ②）: 打球角度の平均[度]。</summary>
    public double PopupLaunchMeanDeg { get; init; } = 64.0;
    /// <summary>ポップフライ（issue #830 ②）: 打球角度の標準偏差[度]。</summary>
    public double PopupLaunchSigmaDeg { get; init; } = 7.0;
    /// <summary>ポップフライの打球角度の下限[度]（クランプ）。</summary>
    public double PopupLaunchMinDeg { get; init; } = 50.0;
    /// <summary>ポップフライの打球角度の上限[度]（クランプ）。</summary>
    public double PopupLaunchMaxDeg { get; init; } = 85.0;
    /// <summary>ポップフライ（issue #830 ②）: 初速の平均[km/h]。</summary>
    public double PopupExitMeanKmh { get; init; } = 95.0;
    /// <summary>ポップフライ（issue #830 ②）: 初速の標準偏差[km/h]。</summary>
    public double PopupExitSigmaKmh { get; init; } = 15.0;
    /// <summary>ポップフライの初速の下限[km/h]（クランプ）。</summary>
    public double PopupExitMinKmh { get; init; } = 45.0;

    // --- コンタクト品質への投手側寄与（「打たせて取る」の土台） ---
    // 打球質が打者能力だけで決まると、技巧派の優位は与四球の少なさからしか生まれず
    // 「弱い打球を打たせる＝結果が守備力に左右される」という型の個性が成立しない。
    // 3項とも基準値で寄与0＝リーグ平均投手では恒等（帯中立）に組む。
    // 2026-08-18（issue pitcher-barely-affects-contact-quality・監督承認）: 3項を ×3 へ。旧値は初速換算で ±2km/h しか動かず
    // 「エースが本塁打を減らせるのは三振の分だけ＝当てられればF投手と同じ本塁打率」（インプレー打球あたり P90 打者で
    // A投手 12.7% vs F投手 16.1%）だった。×3 で 9.6% vs 17.4%（2〜4倍差）。母集団の打率 −.009 は quality_mean で戻す。
    /// <summary>コンタクト品質への球速寄与の基準[km/h]（平均的な配球の実投球速度＝この球速で寄与0）。</summary>
    public double ContactQualityVelocityRefKmh { get; init; } = 121.5;
    /// <summary>実投球速度1km/hあたりのコンタクト品質寄与。正＝速い球は当たれば強い打球になる（本格派の代償）。</summary>
    /// <para>2026-08-19（設計書21・球速の価値）: +0.0030（×3）では球速Lv 50→90 で打球あたりの安打率 .323→.376・本塁打率 1.8→3.45% と
    /// 「速い投手ほど打たれる」になり、三振増と相殺して球速の価値がゼロだった（球速+10＝得点差 ±0）。速い球は差し込まれる
    /// （打球の質が落ちる）側へ −0.0050 に置き、打球あたりの質を球速に対して平坦〜微減にする＝球速+10 ≈ 制球+10（AVG −.017）。</para>
    public double ContactQualityPerKmh { get; init; } = -0.0050;
    /// <summary>投手コントロール(−50)あたりのコンタクト品質寄与。負＝制球が良いほど芯を外させる。</summary>
    public double ContactQualityPerControl { get; init; } = -0.0020;
    /// <summary>コンタクト品質への誘発変化合成量の基準[m]（リーグ平均球速×平均キレ＝この変化量で寄与0）。
    /// issue #2250: 回転数を球速に比例させて判定量の平均が −6.1cm 減った分を戻した 0.47→0.409。</summary>
    public double ContactQualityBreakRefM { get; init; } = 0.409;
    /// <summary>誘発変化合成量[m]あたりのコンタクト品質寄与。負＝変化が大きいほど詰まる。</summary>
    public double ContactQualityPerBreakM { get; init; } = -0.90;
    /// <summary>コンタクト品質への「縁への近さ」の基準（<see cref="Field.StrikeZone.EdgeProximity"/>。この近さで寄与0）。</summary>
    public double ContactQualityEdgeRef { get; init; } = 0.73;
    /// <summary>縁への近さ1あたりのコンタクト品質寄与（issue #872）。負＝際の球ほど芯を外させる（真ん中は強く打たれる）。</summary>
    public double ContactQualityPerEdge { get; init; } = -0.15;

    // --- ④ タイミングのズレ → ⑤ 打球方向（設計書01 §2④⑤, issue #262） ---
    // 打者はスイング開始を投球に合わせる。速い球・変化の大きい球ほど遅れ（差し込まれ）、ミートが良いほどズレない。
    // ズレは無次元（正＝差し込まれ／負＝早い）。⑤でこれが引っ張り/流しへ変換され、打者の左右が符号を与える。
    // 座標規約: −＝左翼（三塁側）／＋＝右翼（一塁側）。右打者の引っ張り＝負、左打者の引っ張り＝正。

    /// <summary>タイミングのズレの標準偏差（無次元）。1.0＝ここを単位に <see cref="BearingPullPerTiming"/> を測る。</summary>
    public double TimingSigma { get; init; } = 1.0;
    /// <summary>ズレ寄与0となる実投球速度[km/h]（平均的な配球の実投球速度）。</summary>
    public double TimingRefKmh { get; init; } = 121.5;
    /// <summary>実投球速度1km/hあたりの平均ズレ。正＝速い球ほど差し込まれる。</summary>
    public double TimingPerKmh { get; init; } = 0.010;

    /// <summary>
    /// スイングスピード（打者の隠し能力・issue #2044・2026-12-07 オーナー決定）の効き先A: 満初速のパワーの項に掛ける倍率
    /// m＝1＋この値×d（d＝効き(S)−効き(50)・<see cref="SwingSpeed.EffectLv"/>）。折れ線の境目は動かさない。
    /// </summary>
    public double SwingSpeedExitPerLv { get; init; } = 0.008;

    /// <summary>
    /// スイングスピード（issue #2044）の効き先B: 反応球速が <see cref="SwingSpeedFastRefKmh"/> を超える球だけ、コンタクトの質に
    /// この値×d×(反応球速−基準) を足す（速い球に差し込まれない・<see cref="SwingSpeed.FastBallQualityShift"/>）。
    /// </summary>
    public double SwingSpeedFastQualityPerLvKmh { get; init; } = 0.00015;

    /// <summary>スイングスピード（issue #2044）の効き先B の基準の反応球速[km/h]（これ以下の球には効かない＝遅い球は #2047 と分ける）。</summary>
    public double SwingSpeedFastRefKmh { get; init; } = 121.5;
    /// <summary>
    /// 積極性（隠し能力・issue #2046・2026-12-07 オーナー決定）の効き先A: 0〜1ストライクのゾーン内のスイング確率に
    /// この値×d を足す（d＝効き(A)−効き(50)・<see cref="Aggressiveness.EffectLv"/>）。ボール球・2ストライク後には効かせない。
    /// </summary>
    public double AggressivenessZoneSwingPerLv { get; init; } = 0.006;
    /// <summary>
    /// 積極性（issue #2046）の効き先B: 初球（0-0）のゾーン内の様子見の倍率 <see cref="FirstPitchSwingFactor"/> に
    /// この値×d を足す（0〜1で止める・<see cref="Aggressiveness.FirstPitchFactor"/>）。
    /// </summary>
    public double AggressivenessFirstPitchFactorPerLv { get; init; } = 0.010;

    // === 緩急（前の球との球速差・issue #2047・2026-12-07 オーナー決定）。Δ＝反応球速の前の球との差。<see cref="SpeedChange"/> ===
    /// <summary>空振りの logit に |Δ|[km/h]1あたり足す量（平均の打者にも効く）。0＝効かない。</summary>
    public double SpeedChangeWhiffPerKmh { get; init; } = 0.015;
    /// <summary>コンタクトの質から |Δ|[km/h]1あたり引く量。0＝効かない。</summary>
    public double SpeedChangeQualityPerKmh { get; init; } = 0.005;
    /// <summary>タイミングのずれに Δ[km/h]1あたり足す量（符号付き・正＝振り遅れ）。0＝効かない。</summary>
    public double SpeedChangeTimingPerKmh { get; init; } = 0.010;
    /// <summary>緩急への強さ（打者の隠し能力）: 崩れやすさ r＝max(0, 1 − この値×d)（d＝効きの入口（打撃）を通した平均からのずれ）。</summary>
    public double SpeedChangeResiliencePerLv { get; init; } = 0.033;
    /// <summary>
    /// 空振りの基準の |Δ|[km/h]。これを引くのでリーグ全体の三振率は今と揃う。振った球の |Δ| の平均は 5.3 だが、ロジスティックで直線でないので
    /// 三振率が揃う値を simulate-games（4000試合・seed42／7）で合わせた。
    /// </summary>
    public double SpeedChangeWhiffRefKmh { get; init; } = 6.0;
    /// <summary>
    /// 打球の強さの基準の |Δ|[km/h]。前に飛んだ球の |Δ| の平均は 5.1 だが、打球の強さは質に対して直線でない（打ち切り・初速の折れ線）ので、
    /// リーグの得点が今と揃う値を simulate-games（4000試合・seed42／7）で合わせた。
    /// </summary>
    public double SpeedChangeQualityRefKmh { get; init; } = 4.3;

    // === 狙い球（監督の「直球狙え」「変化球狙え」・issue #3683・2027-01-02 オーナー決定「中」）。SitOnPitch ===
    // 読まずに出しっぱなしだと損得なし（直球）か損（変化球）、打者有利のカウントだけ直球を狙うと長打率 約+.04 になる大きさ。
    /// <summary>直球狙いで直球が来た: 空振りの logit を下げる量。</summary>
    public double SitFastballHitWhiff { get; init; } = 0.10;
    /// <summary>直球狙いで直球が来た: コンタクトの質を上げる量。</summary>
    public double SitFastballHitQuality { get; init; } = 0.02;
    /// <summary>直球狙いで直球が来た: 見極めの良さ（<see cref="SitOnPitch.SwingFactor"/>）。</summary>
    public double SitFastballHitEye { get; init; } = 0.20;
    /// <summary>直球狙いで変化球が来た: 空振りの logit を上げる量。</summary>
    public double SitFastballMissWhiff { get; init; } = 1.60;
    /// <summary>直球狙いで変化球が来た: コンタクトの質を下げる量。</summary>
    public double SitFastballMissQuality { get; init; } = 0.18;
    /// <summary>直球狙いで変化球が来た: 見極めの悪さ。</summary>
    public double SitFastballMissEye { get; init; } = 1.10;
    /// <summary>変化球狙いで変化球が来た: 空振りの logit を下げる量。</summary>
    public double SitBreakingHitWhiff { get; init; } = 0.72;
    /// <summary>変化球狙いで変化球が来た: コンタクトの質を上げる量。</summary>
    public double SitBreakingHitQuality { get; init; } = 0.145;
    /// <summary>変化球狙いで変化球が来た: 見極めの良さ。</summary>
    public double SitBreakingHitEye { get; init; } = 0.36;
    /// <summary>変化球狙いで直球が来た: 空振りの logit を上げる量。</summary>
    public double SitBreakingMissWhiff { get; init; } = 0.90;
    /// <summary>変化球狙いで直球が来た: コンタクトの質を下げる量。</summary>
    public double SitBreakingMissQuality { get; init; } = 0.08;
    /// <summary>変化球狙いで直球が来た: 見極めの悪さ。</summary>
    public double SitBreakingMissEye { get; init; } = 0.60;
    /// <summary>ズレ寄与0となる誘発変化合成量[m]（リーグ平均球速×平均キレ）。issue #2250: 0.47→0.409（<see cref="ContactQualityBreakRefM"/> と同じ）。</summary>
    public double TimingBreakRefM { get; init; } = 0.409;
    /// <summary>誘発変化合成量[m]あたりの平均ズレ。正＝変化が大きいほど差し込まれる。</summary>
    public double TimingPerBreakM { get; init; } = 0.60;
    /// <summary>ミート(−50)あたりのズレ縮小。正＝ミートが良いほど差し込まれない。</summary>
    public double TimingPerContact { get; init; } = 0.004;

    /// <summary>ズレ1あたりの引っ張り角[deg]。早い（ズレが負）ほど引っ張る。</summary>
    public double BearingPullPerTiming { get; init; } = 14.0;
    /// <summary>純ゴロ（打球角 <see cref="BearingGroundAngleDeg"/> 以下）での引っ張り角[deg]。</summary>
    public double BearingPullGroundDeg { get; init; } = 28.0;
    /// <summary>純フライ（打球角 <see cref="BearingFlyAngleDeg"/> 以上）での引っ張り角[deg]。負＝流し。</summary>
    public double BearingPullFlyDeg { get; init; } = -6.0;
    /// <summary>「純ゴロ」とみなす打球角[deg]。これ以下は <see cref="BearingPullGroundDeg"/> で頭打ち。</summary>
    public double BearingGroundAngleDeg { get; init; } = 0.0;
    /// <summary>「純フライ」とみなす打球角[deg]。これ以上は <see cref="BearingPullFlyDeg"/> で頭打ち。</summary>
    public double BearingFlyAngleDeg { get; init; } = 25.0;

    /// <summary>打球の平均角[deg]を弾道値から線形補間。</summary>
    public double MeanLaunchAngle(double launchTendency)
        => LaunchAngleAtLt1 + (LaunchAngleAtLt100 - LaunchAngleAtLt1) * (launchTendency - 1) / 99.0;

    /// <summary>
    /// 本塁打域（<see cref="BackspinFullAngleDeg"/>以上）のバックスピン[rpm]（<see cref="Batting.BattedBall.BackspinRpm"/> の従来既定値）。
    /// </summary>
    public double BackspinFullRpm { get; init; } = 1800.0;

    /// <summary>低角度ライナー（<see cref="BackspinLowAngleDeg"/>以下）のバックスピン[rpm]。</summary>
    public double BackspinLowRpm { get; init; } = 900.0;

    /// <summary>これ以下の角度は <see cref="BackspinLowRpm"/> で頭打ち。</summary>
    public double BackspinLowAngleDeg { get; init; } = 12.0;

    /// <summary>これ以上の角度は <see cref="BackspinFullRpm"/>（本塁打の角度28°前後は従来どおり）。</summary>
    public double BackspinFullAngleDeg { get; init; } = 18.0;

    /// <summary>
    /// 打球角度[deg]→バックスピン[rpm]（issue #2074・設計書02）。固定1800rpmだと角度・初速に関係なく
    /// 揚力が同じに乗り、低角度ライナー（8〜12°×125〜140km/h）が着地58m前後まで伸びて内野の頭を越え、
    /// 帯の安打率が .805 だった。ライナーは飛球より回転が少ない傾向を反映し、<see cref="BackspinLowAngleDeg"/>以下は
    /// <see cref="BackspinLowRpm"/>（900rpm＝帯の安打率 .565）、<see cref="BackspinFullAngleDeg"/>以上は従来の
    /// <see cref="BackspinFullRpm"/>（本塁打の角度・頂点・滞空は1ビットも変わらない）、間は線形補間。
    /// </summary>
    public double BackspinRpmForAngle(double launchAngleDeg)
    {
        if (launchAngleDeg <= BackspinLowAngleDeg) return BackspinLowRpm;
        if (launchAngleDeg >= BackspinFullAngleDeg) return BackspinFullRpm;
        var t = (launchAngleDeg - BackspinLowAngleDeg) / (BackspinFullAngleDeg - BackspinLowAngleDeg);
        return BackspinLowRpm + (BackspinFullRpm - BackspinLowRpm) * t;
    }

    /// <summary>
    /// 打球種別（打球角）に応じた引っ張り角[deg]。ゴロは引っ張り寄り・フライは流し寄りという実野球の傾向。
    /// 両端で頭打ちの線形補間。
    /// </summary>
    public double LaunchAnglePullDeg(double launchAngleDeg)
    {
        var span = BearingFlyAngleDeg - BearingGroundAngleDeg;
        if (span <= 0.0) return BearingPullGroundDeg;
        var t = (launchAngleDeg - BearingGroundAngleDeg) / span;
        t = t < 0.0 ? 0.0 : t > 1.0 ? 1.0 : t;
        return BearingPullGroundDeg + (BearingPullFlyDeg - BearingPullGroundDeg) * t;
    }
}

/// <summary>球種ごとの慣れの強さ（<see cref="BattingCoefficients.PitchFamiliarityByType"/>・issue #3256）。</summary>
public sealed record PitchFamiliarityTypeCoefficients
{
    public required PitchType Type { get; init; }

    /// <summary>球種の慣れの空振りの効き（<see cref="BattingCoefficients.PitchFamiliarityWhiffPerLevel"/>×効き）に掛ける倍率。1＝今のまま。</summary>
    public double WhiffScale { get; init; } = 1.0;

    /// <summary>球種の慣れの打球の質の効き（<see cref="BattingCoefficients.PitchFamiliarityQualityPerLevel"/>×効き）に掛ける倍率。1＝今のまま。</summary>
    public double QualityScale { get; init; } = 1.0;

    /// <summary>真なら、対戦回数の慣れの割引（変化量が大きいほど慣れられにくい）を掛けない。</summary>
    public bool IgnoreBreakDiscount { get; init; }
}
