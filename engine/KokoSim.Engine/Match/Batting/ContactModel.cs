using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Batting;

/// <summary>スイング結果。</summary>
public enum ContactOutcome
{
    Whiff,
    Foul,
    InPlay,
}

/// <summary>
/// コンタクト判定と打球生成（設計書01 §2④⑤）。ミート vs 球威で空振り/ファウル/フェアを決め、
/// フェア時は初速・角度・方向を物理層で生成する。
/// </summary>
public static class ContactModel
{
    /// <summary>
    /// 空振り確率（設計書15 Phase E-2）。ミートが下げ、球威（腕の振り＋捕手リード）と
    /// 弾道由来の誘発変化合成量（<see cref="PitchTrajectoryFeatures.BreakMagnitudeM"/>）が上げる。
    /// ゾーン外スイングは当てにくい。テスト（物理妥当性の単調性）から直接呼べるよう Resolve と分離。
    /// </summary>
    public static double WhiffProbability(
        BatterAttributes batter,
        PitchPlan plan,
        PitchTrajectoryFeatures features,
        bool inZone,
        BattingCoefficients coeff,
        int familiarityPa = 0,
        double? pitchFamiliarityLevel = null,
        double leftExperienceDeficit = 0.0,
        double sidearmUnfamiliarity = 0.0,
        double releaseHeightWhiffLogit = 0.0,
        double heightInZone = 0.0,
        double pitcherPlatoonLv = 0.0)
    {
        // 誘発変化量の欺瞞効果は実球速で割り引く（issue #837・設計書21 §3.5）。遅い球ほど見る時間が長く、
        // 大きなホップに欺かれにくい＝球威・タイミング・打球質の球速項（反応球速で寝かせ済み）と対称に扱う。
        var effectiveBreak = PitchDeception.BreakM(features, coeff) * BreakDeceptionFactor(plan.VelocityKmh, coeff);

        // 投打差 d＝球威（腕の振り＋捕手リード）− ミート項。差の効きは soft-cap で飽和させる
        // （issue matchup-gap-saturation-k-rate）: 互角近傍は線形のまま、大差で頭打ち。
        // ミートとパワーの釣り合い（issue #3565）: 平均より上の分だけ、ミートは空振りをさらに減らし、パワーは増やす（大振り）。
        var matchup = plan.Stuff - coeff.WhiffContactSlope * (batter.Contact - 50)
                      - coeff.WhiffContactAboveSlope * AboveAverage(batter.Contact) + coeff.WhiffPowerAboveSlope * AboveAverage(batter.Power);
        // 球威・キレの差を空振りに出す（issue #2029・#1987 Q72）: 平均からのずれだけを投打差に足す＝球種ごとの平均の空振り率は変えず、
        // 能力の差だけを広げる。投打差と一緒に飽和させる＝格上が格下を相手にする裾で青天井にしない（matchup_grid の帯）。
        // 傾きが0なら項は0＝従来と1ビットも変わらない。
        var z = coeff.WhiffIntercept
                + SaturateMatchup(matchup + WhiffSpreadTerm(features, plan.VelocityKmh, coeff), coeff.WhiffMatchupCap)
                + coeff.WhiffBreakSlope * effectiveBreak
                // 慣れ（設計書02 §2.3b）: 同一投手との対戦回数ぶん空振りにくくなる。変化量が大きい球ほど割引。
                // 割引を外す球種（スローカーブ・issue #3256）は変化量0として数える（FamiliarityBreakM）。
                - coeff.FamiliarityWhiffPerPa * FamiliarityEffect(familiarityPa, FamiliarityBreakM(plan.Type, effectiveBreak, coeff), coeff)
                // 球種の慣れ（設計書02 §2.3b 案A・issue #836）: 同じ球種が連投されるほど空振りにくくなる。
                // 持ち球が少ない投手ほど自然に強く効く（追加の特徴量なし・慣れの蓄積だけで表現）。
                // 球種ごとの強さ（issue #3256）: スローカーブだけ倍率を掛ける＝混ぜると強く、続けると弱い。
                - coeff.PitchFamiliarityWhiffPerLevel * coeff.FamiliarityFor(plan.Type).WhiffScale
                    * PitchFamiliarityEffect(pitchFamiliarityLevel, plan.PitchRank, coeff)
                // 対左投手経験（設計書02 §2.3「左のプレミア」・issue #1072）: 左腕を見慣れていないほど空振りが増える。
                // 呼び出し側（右投手・経験十分）は常に0＝恒等。
                + coeff.LeftInexperienceWhiffPerDeficit * leftExperienceDeficit
                // 横手の見慣れなさ（設計書02 §2.2・issue #1974）: 同じ側の打者×横手投手のときだけ常に乗る固定の不利。
                // 呼び出し側（上手投手・反対側の打者）は常に0＝恒等。
                + coeff.SidearmSameSideWhiffBonus * sidearmUnfamiliarity
                // 左右の得意・苦手（投手・隠し能力・issue #2073）: 同じ側の打者だけ、投手の実効Lvのずれぶん空振りが増える
                // （Pitching.PitcherPlatoon.EffectLv）。横手の上の項（投法で決まる平均の上乗せ）と同じ「同じ側」の判定で開く平均0の個人差＝足し算。
                // 反対側の打者・平均の投手は0＝恒等。
                + coeff.PitcherPlatoonWhiffPerLevel * pitcherPlatoonLv
                // 腕の振り（隠し能力・issue #2062）: 変化球に気づくのが遅いほど空振りが増える。ストレート・平均の投手は0＝恒等。
                + coeff.ArmDeceptionWhiffPerLevel * plan.ArmDeceptionLv
                // 変化球対応（隠し能力・issue #2048）: 変化球の変化量に付いていけるほど空振りが減る。ストレート・平均の打者は0＝恒等。
                - coeff.BatterCurveballAdjustmentWhiffPerLevel * BatterCurveballAdjustment.EffectLv(batter, plan.Type, coeff.AbilityEffect)
                // リリースの高さ（投げ方の癖・issue #2078）: 係数×(−Δ入射角)×着弾の高さ（<see cref="ReleaseHeight.WhiffLogit"/>）。
                // 高いリリースは高めの空振り↓・低めの空振り↑。ずれ0の投手・既定引数は0＝恒等。
                + releaseHeightWhiffLogit
                // 緩急（issue #2047）: 前の球との球速差が大きいほど空振りが増える。緩急への強さで縮む。打席の頭の1球は0。
                + SpeedChange.WhiffLogit(batter, plan.SpeedChangeKmh, coeff)
                // 狙い球（issue #3683）: 狙いどおりなら空振りが減り、違う球なら増える。指示なしは0。
                + plan.SitWhiffLogit
                // 高めの直球の伸び（issue #2178）: 伸びる球は高めで空振り↑・低めで↓。変化球・高さ0は0。
                + RideHeightWhiffTerm(features, plan.VelocityKmh, heightInZone, coeff)
                // 手元で落ちる球（issue #3255）: ストレートに近い速さで縦に大きく沈む球ほど空振りが増える。基準を引くので平均は動かない。
                + PitchDeception.LateDropWhiffLogit(features, coeff);
        // 全部の項を足した後の上の頭打ち（issue #2273）: 能力・隠し能力が全部最大に重なった裾だけを潰す。
        z = SoftCapAbove(z, coeff.WhiffLogitCapKnee, coeff.WhiffLogitCapWidth);
        if (!inZone)
        {
            z += coeff.WhiffOutOfZonePenalty;
        }
        return MathUtil.Logistic(z);
    }

    /// <summary>平均（実効50）を超えた分。平均以下の打者は 0＝ミートとパワーの釣り合い（issue #3565）の項が何も効かない。</summary>
    private static double AboveAverage(double ability) => Math.Max(0.0, ability - 50.0);

    /// <summary>
    /// 高めの直球の伸び（issue #2178）: ストレートだけ、<see cref="BattingCoefficients.WhiffRideHeightSlope"/> × 伸びのずれ × 着弾の高さ。
    /// 伸びのずれは <see cref="WhiffSpreadTerm"/> と同じ（能力50の球からの変化量のずれ・実球速の割引つき）。変化球・基準が無い・高さ0・傾き0は0。
    /// 乱数は使わない。
    /// </summary>
    public static double RideHeightWhiffTerm(PitchTrajectoryFeatures features, double velocityKmh, double heightInZone, BattingCoefficients coeff)
    {
        if (coeff.WhiffRideHeightSlope == 0.0 || heightInZone == 0.0 || features.Fastball is not null) return 0.0;
        if (features.SpreadReference is not { } r) return 0.0;
        return coeff.WhiffRideHeightSlope * BreakDeceptionFactor(velocityKmh, coeff) * (features.BreakMagnitudeM - r.FastballBreakM) * heightInZone;
    }

    /// <summary>
    /// 球威・キレの差による空振りの上乗せ（issue #2029・#1987 Q72）。球威＝そのストレートの誘発変化の合成量（ホップ）、
    /// キレ＝変化球のストレートからの外れ。どちらも、同じ投手が同じ球速で能力50の球を投げたときの値
    /// （<see cref="WhiffSpreadReference"/>）からのずれに、実球速の割引（<see cref="BreakDeceptionFactor"/>）と傾きを掛ける。
    /// 基準が球種・球速ごとに中心に合うので、球種ごとの平均の空振り率はほとんど動かない。基準が無ければ0（従来どおり）。
    /// </summary>
    public static double WhiffSpreadTerm(PitchTrajectoryFeatures features, double velocityKmh, BattingCoefficients coeff)
    {
        if (features.SpreadReference is not { } r) return 0.0;
        var dec = BreakDeceptionFactor(velocityKmh, coeff);
        var fastballBreak = features.Fastball is { } fb ? fb.BreakMagnitudeM : features.BreakMagnitudeM;
        var term = coeff.WhiffStuffSpreadSlope * dec * (fastballBreak - r.FastballBreakM);
        if (features.Fastball is not null)
            term += coeff.WhiffSharpnessSpreadSlope * dec * (PitchDeception.RelativeMagnitudeM(features) - r.RelativeM);
        return term;
    }

    /// <summary>
    /// 誘発変化合成量[m]の欺瞞効果への実球速割引（issue #837・設計書21 §3.5）。基準球速
    /// <see cref="BattingCoefficients.BreakDeceptionRefKmh"/> 以上は満額（1.0）、それ未満は
    /// (実球速/基準球速)^<see cref="BattingCoefficients.BreakDeceptionExponent"/> まで減衰する。
    /// 指数0以下＝無効（従来どおり割引なし）。球速は<b>実球速</b>（<see cref="PitchPlan.VelocityKmh"/>）を読む＝
    /// 反応球速で寝かせた球威・タイミング・打球質の球速項とは別入口（物理の変化量自体は変えない）。
    /// </summary>
    public static double BreakDeceptionFactor(double velocityKmh, BattingCoefficients coeff)
    {
        if (coeff.BreakDeceptionExponent <= 0.0 || coeff.BreakDeceptionRefKmh <= 0.0) return 1.0;
        if (velocityKmh <= 0.0) return 0.0;
        var ratio = velocityKmh / coeff.BreakDeceptionRefKmh;
        var factor = System.Math.Pow(ratio, coeff.BreakDeceptionExponent);
        return factor < 1.0 ? factor : 1.0;
    }

    /// <summary>
    /// 慣れの実効蓄積（issue times-through-order-familiarity）: min(対戦回数, 上限) × (1 − 割引/m × 変化量)、下限0。
    /// 対戦回数0なら常に0＝慣れ無し（従来と1ビットも変わらない）。
    /// </summary>
    public static double FamiliarityEffect(int familiarityPa, double breakMagnitudeM, BattingCoefficients coeff)
    {
        if (familiarityPa <= 0) return 0.0;
        var n = System.Math.Min(familiarityPa, coeff.FamiliarityMaxPa);
        var discount = System.Math.Max(0.0, 1.0 - coeff.FamiliarityBreakDiscountPerM * breakMagnitudeM);
        return n * discount;
    }

    /// <summary>
    /// 対戦回数の慣れ（<see cref="FamiliarityEffect"/>）の割引に使う変化量[m]。割引を外す球種
    /// （<see cref="PitchFamiliarityTypeCoefficients.IgnoreBreakDiscount"/>＝スローカーブ・issue #3256）は0＝大きく曲がっても慣れられる。ほかはそのまま。
    /// </summary>
    public static double FamiliarityBreakM(PitchType type, double breakMagnitudeM, BattingCoefficients coeff)
        => coeff.FamiliarityFor(type).IgnoreBreakDiscount ? 0.0 : breakMagnitudeM;

    /// <summary>
    /// 球種の慣れ（設計書02 §2.3b 案A・issue #836）の効き。見慣れ度（<see cref="PitchFamiliarityTracker.Level"/>）が
    /// 基準（持ち球が平均的なときの定常値）からどれだけ離れているかに、球種ランクによる割引（キレ・球威が高い球は
    /// 慣れられても効きにくい＝§2.3b「慣れを万能にしない」）を掛ける。<paramref name="level"/> が null（トラッカー
    /// 未配線）なら常に0＝恒等。正＝持ち球が偏っていて見慣れられている（打者有利）、負＝持ち球が豊富で
    /// その球は相対的に見慣れていない（投手有利）。
    /// </summary>
    public static double PitchFamiliarityEffect(double? level, int pitchRank, BattingCoefficients coeff)
    {
        if (level is null) return 0.0;
        var discount = MathUtil.Clamp(coeff.PitchFamiliarityRankDiscountPerPoint * (pitchRank - 50), 0.0, 1.0);
        return (level.Value - coeff.PitchFamiliarityBaselineLevel) * (1.0 - discount);
    }

    /// <summary>
    /// 対左投手の経験不足（設計書02 §2.3「左のプレミア」・issue #1072）。加重打席数（<see cref="Players.Player.LeftExperiencePa"/>、
    /// 公式戦/練習試合の対左打席を重み付き加算）が増えるほど0へ近づく線形カーブ（§2.3bの慣れと同じ「上限で飽和」の流儀）。
    /// <see cref="BattingCoefficients.LeftExperienceFullPa"/> の半分で0.5（50打席で半分）、同値以上で0（≈100打席でほぼ克服）。
    /// 呼び出し側（<see cref="Match.Game.GameEngine"/>）は対戦投手が右投げなら常に0を渡す＝右投手は1ビットも変わらない。
    /// </summary>
    public static double LeftExperienceDeficit(double weightedPa, BattingCoefficients coeff)
    {
        if (coeff.LeftExperienceFullPa <= 0.0) return 0.0;
        if (double.IsPositiveInfinity(weightedPa)) return 0.0;
        return MathUtil.Clamp(1.0 - weightedPa / coeff.LeftExperienceFullPa, 0.0, 1.0);
    }

    /// <summary>
    /// 投打差の対数オッズ寄与の soft-cap: cap×tanh(d/cap)。cap≤0 なら恒等（従来の線形）。
    /// 奇関数なので平均同士（d≈0）の環境は動かさず、裾だけを潰す。
    /// </summary>
    public static double SaturateMatchup(double d, double cap)
        => cap > 0.0 ? cap * System.Math.Tanh(d / cap) : d;

    /// <summary>
    /// 上側だけのなめらかな頭打ち（issue #2273）: x ≤ knee は恒等、超えた分は knee + width×(1−exp(−(x−knee)/width))。
    /// 膝で傾き1のまま接続し、上限 knee+width へ漸近する。width ≤ 0 なら恒等。
    /// </summary>
    public static double SoftCapAbove(double x, double knee, double width)
        => width > 0.0 && x > knee ? knee + width * (1.0 - System.Math.Exp(-(x - knee) / width)) : x;

    /// <summary>
    /// コンタクト品質への投手側の寄与（「打たせて取る」の土台）。打球初速・打球角のばらつきの双方を通じて
    /// 打球質を動かす。速い球は当たれば強い打球になり（本格派の代償）、制球とキレは芯を外させる（技巧派の武器）。
    /// 3項とも基準値で0＝リーグ平均投手では恒等なので、係数を入れても得点環境の平均は動かない。
    /// 球速は反応球速（<see cref="PitchPlan.ReactionKmh"/>＝効きを通した値）を読む（設計書21）。
    /// 変化量だけは欺瞞効果の実球速割引（<see cref="BreakDeceptionFactor"/>）を通した値を使う（issue #837）。
    /// 4項目: 実着弾の縁への近さ（<see cref="PitchPlan.EdgeProximity"/>）＝際の球は芯を外しやすい（issue #872）。
    /// </summary>
    public static double PitcherContactQualityBias(
        PitchPlan plan, PitchTrajectoryFeatures features, BattingCoefficients coeff)
        => coeff.ContactQualityPerKmh * (plan.ReactionKmh - coeff.ContactQualityVelocityRefKmh)
           + coeff.ContactQualityPerControl * (plan.ControlLevel - 50.0)
           + coeff.ContactQualityPerBreakM
               * (PitchDeception.BreakM(features, coeff) * BreakDeceptionFactor(plan.VelocityKmh, coeff) - coeff.ContactQualityBreakRefM)
           + coeff.ContactQualityPerEdge * ((plan.EdgeProximity ?? coeff.ContactQualityEdgeRef) - coeff.ContactQualityEdgeRef)
           // 手元で落ちる球（issue #3255）: 当たっても球の上を叩く＝打球が弱い。基準は引かない（落ちない球の打球は1ビットも変わらない）。
           + PitchDeception.LateDropQualityShift(features, coeff);

    /// <summary>
    /// タイミングのズレの平均（設計書01 §2④, issue #262）。正＝差し込まれ（遅れ）／負＝早い。
    /// 速い球・変化の大きい球ほど遅れ、ミートが良いほどズレない。実測から直接引けるよう Resolve と分離。
    /// 変化量だけは欺瞞効果の実球速割引（<see cref="BreakDeceptionFactor"/>）を通した値を使う（issue #837）。
    /// </summary>
    public static double TimingOffsetMean(
        BatterAttributes batter, PitchPlan plan, PitchTrajectoryFeatures features, BattingCoefficients coeff)
        => coeff.TimingPerKmh * (plan.ReactionKmh - coeff.TimingRefKmh)
           + coeff.TimingPerBreakM
               * (PitchDeception.BreakM(features, coeff) * BreakDeceptionFactor(plan.VelocityKmh, coeff) - coeff.TimingBreakRefM)
           - coeff.TimingPerContact * (batter.Contact - 50)
           // 緩急（issue #2047）: 前より速い球は振り遅れ・遅い球は泳ぐ（符号付き）。緩急への強さで縮む。打席の頭の1球は0。
           + SpeedChange.TimingShift(batter, plan.SpeedChangeKmh, coeff);

    /// <summary>
    /// 打球方向[deg]（設計書01 §2⑤, issue #262）。−＝左翼（三塁側）／＋＝右翼（一塁側）。
    /// 引っ張り/流しの量は「タイミングのズレ」と「打球種別（打球角）」で決まり、打者の左右が符号を与える
    /// （右打者の引っ張り＝負／左打者の引っ張り＝正）。残差 <see cref="BattingCoefficients.BearingSigma"/> が
    /// それ以外のばらつき（打点の上下・スイング軌道）をまとめて受ける。
    /// </summary>
    public static double BearingDeg(
        BatterAttributes batter, double timingOffset, double launchAngleDeg,
        BattingCoefficients coeff, IRandomSource rng)
    {
        var pull = coeff.BearingPullPerTiming * -timingOffset + coeff.LaunchAnglePullDeg(launchAngleDeg)
                   // 打球方向のくせ（隠し能力・issue #2045）: 引っ張りの中心をずらす。平均の打者（持っていない＝0）は恒等。
                   + PullTendencyDeg(batter);
        // batter.Bats は打席側（スイッチは AtBatSession が投手の逆へ解決済み。issue #1019）。
        var pullSign = batter.Bats.IsLeftSide() ? 1.0 : -1.0;
        return pullSign * pull + rng.NextGaussian(0, coeff.BearingSigma);
    }

    /// <summary>
    /// 投球の高さによる打球角度のずれ[deg]（issue #2091）。ゾーン中心からの高さのずれ÷ゾーンの半高を ±1 で打ち切り、
    /// <see cref="BattingCoefficients.LaunchAnglePerPitchHeightEdgeDeg"/> を掛ける（高め＝＋・低め＝−）。乱数を使わない純関数。
    /// </summary>
    public static double PitchHeightLaunchShiftDeg(double locationY, StrikeZone zone, BattingCoefficients coeff)
    {
        if (coeff.LaunchAnglePerPitchHeightEdgeDeg == 0.0) return 0.0;
        var r = MathUtil.Clamp((locationY - zone.CenterY) / zone.HalfHeightM, -1.0, 1.0);
        return coeff.LaunchAnglePerPitchHeightEdgeDeg * r;
    }

    /// <summary>
    /// 打球方向のくせ（隠し能力・issue #2045・設計書25 §4.7）による引っ張りの中心のずれ[deg]。＋＝その打者の引っ張り方向。
    /// 物理量（°）なので効きの入口は通さない。値そのもの＝平均の打者で0。流し打ち（スキル）の縮小倍率は掛けない
    /// （倍率はタイミング・打球角の引っ張りの項だけを縮める）。
    /// </summary>
    public static double PullTendencyDeg(BatterAttributes batter) => batter.Hidden.Get(HiddenTraitCatalog.PullTendency);

    public static (ContactOutcome Outcome, BattedBall? Ball) Resolve(
        BatterAttributes batter,
        PitchPlan plan,
        PitchTrajectoryFeatures features,
        bool inZone,
        BattingCoefficients coeff,
        IRandomSource rng,
        int familiarityPa = 0,
        int strikes = 0,
        double? pitchFamiliarityLevel = null,
        BattedBallSkillMods skillMods = default,
        double leftExperienceDeficit = 0.0,
        double sidearmUnfamiliarity = 0.0,
        double heavyBallPct = 0.0,
        double pitcherGroundballDeg = 0.0,
        double pitchHeightShiftDeg = 0.0,
        double releaseHeightWhiffLogit = 0.0,
        double heightInZone = 0.0,
        double zoneQualityShift = 0.0,
        double sameSideQualityShift = 0.0,
        double pitcherPlatoonLv = 0.0)
    {
        var whiffProb = WhiffProbability(
            batter, plan, features, inZone, coeff, familiarityPa, pitchFamiliarityLevel, leftExperienceDeficit, sidearmUnfamiliarity,
            releaseHeightWhiffLogit, heightInZone, pitcherPlatoonLv);
        if (MathUtil.Chance(whiffProb, rng))
        {
            return (ContactOutcome.Whiff, null);
        }

        // 当てたうち一定割合はファウル。
        // 追い込まれたらファールで粘る（issue #683）。
        var foulShare = strikes >= 2 ? Math.Min(coeff.TwoStrikeFoulShareMax, coeff.FoulShare + coeff.TwoStrikeFoulBonus) : coeff.FoulShare;
        if (MathUtil.Chance(foulShare, rng))
        {
            return (ContactOutcome.Foul, null);
        }

        // フェア: コンタクト品質 → 初速・角度・方向。バレル(品質>1)で満初速を少し越える。
        // 投手側の寄与（球速/制球/キレ）が入るため、同じ打者でも「打たせて取る」投手には弱い打球になる。
        // 球種の慣れ（設計書02 §2.3b 案A・issue #836）: 同じ球種を連投されるほど打球の質も上がる。
        // スイングスピード（issue #2044）: 効きの入口（打撃）を通した平均からの実効Lvの差。効き先A（満初速）と B（速い球の質）で使う。
        var swingLv = SwingSpeed.EffectLv(batter, coeff.AbilityEffect);
        var quality = MathUtil.Clamp(
            coeff.QualityMean + coeff.QualityContactSlope * (batter.Contact - 50)
                // ミートとパワーの釣り合い（issue #3565）: 平均より上の分だけ、ミートは芯で捉え、パワーは芯を外しやすい。
                + coeff.QualityContactAboveSlope * AboveAverage(batter.Contact) - coeff.QualityPowerAboveSlope * AboveAverage(batter.Power)
                + PitcherContactQualityBias(plan, features, coeff)
                + coeff.PitchFamiliarityQualityPerLevel * coeff.FamiliarityFor(plan.Type).QualityScale
                    * PitchFamiliarityEffect(pitchFamiliarityLevel, plan.PitchRank, coeff)
                // つなぎの打撃（設計書10 §2.1・issue #907）: 走者ありで打球が少し弱くなる。スキルなしは0＝恒等。
                + skillMods.QualityShift
                // スイングスピード（issue #2044・効き先B・2026-12-07 オーナー決定）: 速い球だけ、差し込まれずに芯で捉える。
                // 平均の打者・遅い球は0＝恒等。乱数は引かない。
                + SwingSpeed.FastBallQualityShift(swingLv, plan.ReactionKmh, coeff)
                // 緩急（issue #2047）: 前の球との球速差が大きいほど当たっても弱い。緩急への強さで縮む。打席の頭の1球は0。
                + SpeedChange.QualityShift(batter, plan.SpeedChangeKmh, coeff)
                // 狙い球（issue #3683）: 狙いどおりなら強く、違う球なら弱い。指示なしは0。
                + plan.SitQualityShift
                // コースの得意（issue #2049）: 得意なコースの球ほど強く打ち返す（ZonePreference.QualityShift）。
                // 空振りには効かせない。平均の打者・真ん中の球は0＝恒等。乱数は引かない。
                + zoneQualityShift
                // 左右対応（issue #2050）: 同じ側の投手の球だけ値を足す（SameSidePitcher.QualityShift）。空振りには効かせない。
                // 反対側の投手・平均の打者は0＝恒等。乱数は引かない。
                + sameSideQualityShift
                + rng.NextGaussian(0, coeff.QualitySigma),
            QualityMin, coeff.QualityMax);

        // スイングスピード（issue #2044・効き先A）: パワーの項に倍率。平均の打者は 1.0＝今と1ビットも同じ。
        var maxExitKmh = MaxExitVelocityKmh(batter.Power, coeff, SwingSpeed.ExitMultiplier(swingLv, coeff));
        var veloFactor = VeloFactor(quality, coeff);
        var exitMps = maxExitKmh * veloFactor / 3.6;
        // 球の重さ（issue #2055・投手の隠し能力）: 当てられた打球の初速だけを落とす（＋＝重い）。満初速（Hard／Med／Soft の物差し）は
        // そのまま＝重い球は Hard% も下がる。角度・方向は変えない。平均（0%）では掛けない＝今と1ビットも同じ。乱数は引かない。
        if (heavyBallPct != 0.0) exitMps *= HeavyBallExitFactor(heavyBallPct);

        // 品質が低いほど角度が乱れる（ミスショットのゴロ・ポップ）。ミートが良いほど締まる（安打の分業。issue ai-roster-power-top-tier-all-sluggers）。
        var contactTighten = LaunchAngleContactTighten(batter.Contact, coeff);
        var angleSigma = coeff.LaunchAngleSigma * (1.0 + (1.0 - quality)) * contactTighten;
        // 球種の縦変化で角度が動く（issue #835）: 縦に落ちる球（フォーク等）ほど角度が下がりゴロが増える。
        var breakAngleShift = PitchDeception.LaunchAngleShiftDeg(features, coeff);
        // つなぎの打撃（issue #907）: 走者ありで打球角を低く（ゴロ寄り）。スキルなしは0＝恒等。
        // 芯を食った当たりは角度の上側だけ締める（issue #976）: 打ち上げ過ぎず、柵越えでなくフェンス際の長打へ。乱数は同じ1本。
        var angleNoise = rng.NextGaussian(0, angleSigma);
        if (angleNoise > 0.0) angleNoise *= coeff.UpperAngleFactor(veloFactor);
        // ゴロ・フライを打たせる（投手の隠し能力・issue #2056）: 打者の弾道の項の隣で角度の中心から引く（＋＝ゴロ）。
        // 打者の弾道と和になる形。平均の投手（0°）・呼び出し側の既定は0＝恒等。乱数は引かない。
        // 投球の高さ（issue #2091）: 高めは打ち上がり・低めはゴロ（<see cref="PitchHeightLaunchShiftDeg"/>）。ゾーン中心の高さ・
        // 呼び出し側の既定は0＝恒等。乱数は引かない。
        var launchAngle = coeff.MeanLaunchAngle(batter.LaunchTendency) - pitcherGroundballDeg + breakAngleShift + skillMods.LaunchShiftDeg
                          + pitchHeightShiftDeg + angleNoise;

        // ゴロを打たせる投手（issue #2151・案1）: ゴロになった打球に限り初速も落とす（角度の項に加えて）。平均の投手（0°）・
        // 係数0は掛けない＝今と1ビットも同じ。乱数は引かない。ポップフライは下で初速を引き直す（角度の下限が上なので掛からない）。
        if (pitcherGroundballDeg != 0.0 && launchAngle < coeff.PitcherGroundballExitMaxLaunchDeg)
            exitMps *= PitcherGroundballExitFactor(pitcherGroundballDeg, coeff);

        // ④ タイミングのズレ（設計書01 §2④）→ ⑤ 打球方向（§2⑤）。issue #262 で案C＝ズレ変数を正式導入。
        var timing = TimingOffsetMean(batter, plan, features, coeff) + rng.NextGaussian(0, coeff.TimingSigma);
        var bearing = BearingDeg(batter, timing, launchAngle, coeff, rng)
                      // つなぎの打撃（issue #907）: 走者ありで右方向（一塁側）へ寄せる＝進塁打。スキルなしは0＝恒等。
                      + skillMods.BearingShiftDeg;
        // 流し打ち（issue #907）: 逆方向へ飛んだ打球は初速が落ちない＝強い打球になる。乱数は引かない。
        if (skillMods.OppositeFieldExitBonus != 0.0 && skillMods.IsOppositeField(bearing, batter.Bats))
            exitMps *= 1.0 + skillMods.OppositeFieldExitBonus;

        // ポップフライ（issue #830 ②）: 芯の下を叩いた当たりは真上に近く上がる遅い打球になる。品質が低いほど
        // なりやすい。方向は上で決めたまま。本流から Fork した専用ストリームで引く（Fork は親を進めない＝
        // ポップフライにならない打席の乱数・結果は1ビットも変わらない）。
        if (coeff.PopupShare > 0.0 && quality < coeff.PopupQualityMax && launchAngle >= coeff.PopupMinLaunchDeg)
        {
            var pop = rng.Fork(PopupStreamId);
            var weakness = (coeff.PopupQualityMax - quality) / (coeff.PopupQualityMax - QualityMin);
            var w = coeff.PopupWeaknessWeight;
            if (MathUtil.Chance(coeff.PopupShare * ((1.0 - w) + w * weakness), pop))
            {
                launchAngle = MathUtil.Clamp(pop.NextGaussian(coeff.PopupLaunchMeanDeg, coeff.PopupLaunchSigmaDeg), coeff.PopupLaunchMinDeg, coeff.PopupLaunchMaxDeg);
                exitMps = Math.Max(coeff.PopupExitMinKmh, pop.NextGaussian(coeff.PopupExitMeanKmh, coeff.PopupExitSigmaKmh)) / 3.6;
            }
        }

        var ball = new BattedBall
        {
            ExitVelocityMps = exitMps,
            LaunchAngleDeg = launchAngle,
            BearingDeg = bearing,
            MaxExitVelocityKmh = maxExitKmh,
            ContactQuality = quality,
            // 角度依存のバックスピン（issue #2074）: 低角度ライナーほど回転を減らし飛びすぎを抑える。
            BackspinRpm = coeff.BackspinRpmForAngle(launchAngle),
        };
        return (ContactOutcome.InPlay, ball);
    }

    /// <summary>
    /// 球の重さ（issue #2055）による打球初速の倍率＝1 − 値/100。<paramref name="heavyBallPct"/> は投手の隠し能力
    /// （<see cref="Players.HiddenTraitCatalog.HeavyBall"/>・%・＋＝重い）。平均の投手（0%）で 1。
    /// ポップフライ（芯の下を叩いた当たり）の初速は専用の分布で引き直すので掛からない。
    /// </summary>
    public static double HeavyBallExitFactor(double heavyBallPct) => 1.0 - heavyBallPct / 100.0;

    /// <summary>
    /// ゴロを打たせる投手（issue #2151）による、ゴロになった打球の初速の倍率＝1 − <see cref="BattingCoefficients.PitcherGroundballExitPerDeg"/>×max(0, 値[deg])。
    /// ＋＝ゴロを打たせる（弱いゴロ）。平均の投手（0°）とフライを打たせる投手（−）は 1＝ゴロを強くしない。
    /// </summary>
    public static double PitcherGroundballExitFactor(double pitcherGroundballDeg, BattingCoefficients coeff)
        => 1.0 - coeff.PitcherGroundballExitPerDeg * System.Math.Max(0.0, pitcherGroundballDeg);

    /// <summary>ポップフライ（issue #830 ②）の Fork 用ストリーム番号。</summary>
    private const ulong PopupStreamId = 0x830B0B1UL;

    /// <summary>コンタクト品質の下限（クランプ値）。</summary>
    internal const double QualityMin = 0.05;

    /// <summary>ミートによる打球角度σの倍率（締まり）。ミート50で1.0・上がるほど小さく、下限 LaunchAngleSigmaContactFloor で止まる。乱数は引かない。</summary>
    internal static double LaunchAngleContactTighten(double contact, BattingCoefficients coeff) =>
        coeff.LaunchAngleSigmaPerContact > 0.0
            ? Math.Max(coeff.LaunchAngleSigmaContactFloor, 1.0 - coeff.LaunchAngleSigmaPerContact * (contact - 50))
            : 1.0;

    /// <summary>
    /// 満初速[km/h]＝切片＋パワー×傾き＋上乗せ×max(0, パワー−境目)（折れ線）。パワーは効きを通した物理パワー。
    /// issue #2142: 境目より下は傾きだけ・上は傾き＋上乗せ＝非力な打者は上げずに強打者だけ飛ばす。上乗せ0なら直線。
    /// </summary>
    public static double MaxExitVelocityKmh(double power, BattingCoefficients coeff)
        => coeff.ExitVeloInterceptKmh + power * coeff.ExitVeloPerPower
            + coeff.ExitVeloPowerBonusPerPower * System.Math.Max(0.0, power - coeff.ExitVeloPowerBonusThreshold);

    /// <summary>
    /// スイングスピードの倍率 <paramref name="swingMultiplier"/>（issue #2044・効き先A・2026-12-07 オーナー決定）を、パワーの項
    /// （傾き×パワー＋上乗せ×max(0, パワー−境目)）全体に掛けた満初速。境目は動かさない。倍率 1.0 は上の式そのもの（1ビット一致）。
    /// </summary>
    public static double MaxExitVelocityKmh(double power, BattingCoefficients coeff, double swingMultiplier)
        => swingMultiplier == 1.0
            ? MaxExitVelocityKmh(power, coeff)
            : coeff.ExitVeloInterceptKmh + swingMultiplier * (power * coeff.ExitVeloPerPower
                + coeff.ExitVeloPowerBonusPerPower * System.Math.Max(0.0, power - coeff.ExitVeloPowerBonusThreshold));

    /// <summary>
    /// コンタクト品質→初速係数（満初速に対する比）。基本は直線 min + (1−min)·品質。
    /// 品質が <see cref="BattingCoefficients.MishitQualityThreshold"/> 未満の裾（芯を外した当たり）だけ、
    /// 品質の下限で <see cref="BattingCoefficients.MishitVeloFactorFloor"/> になる直線へ折る（issue #759）。
    /// 閾値の点で値は連続。閾値0以下なら従来の直線と恒等。
    /// </summary>
    internal static double VeloFactor(double quality, BattingCoefficients coeff)
    {
        var line = coeff.MinQualityVeloFactor + (1.0 - coeff.MinQualityVeloFactor) * quality;
        var q0 = coeff.MishitQualityThreshold;
        if (q0 <= QualityMin || quality >= q0) return line;
        var atThreshold = coeff.MinQualityVeloFactor + (1.0 - coeff.MinQualityVeloFactor) * q0;
        var v = (quality - QualityMin) / (q0 - QualityMin);
        return coeff.MishitVeloFactorFloor + (atThreshold - coeff.MishitVeloFactorFloor) * v;
    }
}
