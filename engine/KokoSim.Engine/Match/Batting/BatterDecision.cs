using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Batting;

/// <summary>打者のスイング判断（設計書01 §2③）。コース×選球眼×弾道由来の「見え方と実軌道のズレ」で決める。</summary>
public static class BatterDecision
{
    /// <summary>
    /// スイング確率（設計書15 Phase E-3）。誘発変化合成量（<see cref="PitchTrajectoryFeatures.BreakMagnitudeM"/>）
    /// は単一係数 <see cref="BattingCoefficients.ChaseBreakSlope"/> を符号だけ反転して対称に効かせる:
    /// ゾーン外は+（釣られやすくなる）、ゾーン内は−（見誤って見送りやすくなる）。ゾーン外側は追加で
    /// <see cref="BattingCoefficients.ChaseDistanceSlope"/> によるゾーンからの距離減衰を必ず掛け、
    /// 「大外れの球が変化量だけで釣れる」という不自然を防ぐ（ゾーン内は距離=0で常に無効）。
    /// ゾーン内側は追加で <see cref="BattingCoefficients.ZoneEdgeSwingPenalty"/> による縁への近さの減衰を掛け、
    /// 「隅のいい球は見逃されやすい」を表現する（issue #403。中心=恒等・縁上で係数ぶん見送る）。
    /// テストから直接呼べるよう <see cref="DecideSwing"/> と分離。
    /// </summary>
    /// <param name="swingFactor">
    /// 打撃姿勢（<see cref="Tactics.BattingApproach.WorkCount"/>＝待球策）によるスイング頻度の倍率。
    /// 既定 1.0 は恒等＝従来と1ビットも変わらない。能力ではなく「振りにいく頻度」だけを動かす軸なので、
    /// 打者属性ではなく打席コンテキスト側から渡す。
    /// </param>
    /// <param name="zoneEdgeProximity">
    /// ゾーン内の縁への近さ（<see cref="Field.StrikeZone.EdgeProximity"/>、無次元 [0,1]、issue #403）。
    /// ゾーン内でのみ <see cref="BattingCoefficients.ZoneEdgeSwingPenalty"/> を掛けて「隅は見逃されやすい」を表現。
    /// 既定 0.0（＝中心）は恒等。ゾーン外では未使用（チェイス側は距離減衰が同役を担う）。
    /// </param>
    /// <param name="strikes">
    /// 現在のストライク数（設計書01 §2③「カウントで判定」、見逃し三振率の調査）。2以上（＝追い込まれ）で
    /// <see cref="BattingCoefficients.TwoStrikeSwingBoost"/>（ゾーン内外に同一値を加点、<see cref="ChaseBreakSlope"/>
    /// と同じ1変数原則）が乗る。既定 0 は恒等（strikes未指定の既存呼び出しに影響しない）。
    /// </param>
    /// <param name="balls">
    /// 現在のボール数（設計書01 §2③「カウントで判定」、見逃し三振率の調査）。3ボール0ストライク（strikes=0時のみ
    /// 意味を持つ）で <see cref="BattingCoefficients.ThreeZeroSwingFactor"/> をスイング確率へ掛ける。既定 0 は
    /// 3-0 に該当しないため恒等（balls未指定の既存呼び出しに影響しない）。
    /// </param>
    /// <param name="leftExperienceDeficit">
    /// 対左投手の経験不足（設計書02 §2.3「左のプレミア」・issue #1072、<see cref="ContactModel.LeftExperienceDeficit"/>
    /// が返す [0,1]）。ゾーン外でだけ追いかけ率を上げる（見極めの不利）。呼び出し側（右投手・経験十分な打者）は
    /// 常に0を渡す＝既定0は恒等。
    /// </param>
    /// <param name="relativeBreakMagnitudeM">
    /// 本塁でのストレートからの外れの合成量[m]（<see cref="PitchDeception.RelativeMagnitudeM"/>、ストレート自身は常に0、
    /// issue #1967）。2ストライク・ゾーン内（下記 <see cref="BattingCoefficients.TwoStrikeMiddleBreakSlope"/>）でのみ使う。
    /// 既定0.0は恒等（strikes&lt;2 またはゾーン外では一切効かない）。
    /// </param>
    /// <param name="armDeceptionLv">
    /// 腕の振り（隠し能力・issue #2062）の平均からの実効Lvのずれ（<see cref="PitchPlan.ArmDeceptionLv"/>。変化球だけ0でない）。
    /// ゾーン外でだけ追いかけ率を上げる。既定0.0は恒等。
    /// </param>
    /// <param name="aggressivenessLv">
    /// 積極性（隠し能力・issue #2046）の平均からの実効Lvのずれ（<see cref="Aggressiveness.EffectLv"/>）。ゾーン内・2ストライク前だけ、
    /// スイング確率に足し（A）、初球の様子見を弱める（B）。既定0.0は恒等。
    /// </param>
    /// <param name="curveballAdjustmentLv">
    /// 変化球対応（隠し能力・issue #2048）の平均からの実効Lvのずれ（<see cref="Batting.BatterCurveballAdjustment.EffectLv"/>。
    /// 変化球だけ0でない）。ゾーン外でだけ追いかけ率を下げる（腕の振りと対＝符号だけ逆）。既定0.0は恒等。
    /// </param>
    public static double SwingProbability(
        bool inZone,
        double distanceOutsideM,
        double breakMagnitudeM,
        BatterAttributes batter,
        BattingCoefficients coeff,
        double swingFactor = 1.0,
        double zoneEdgeProximity = 0.0,
        int familiarityPa = 0,
        int strikes = 0,
        int balls = 0,
        double leftExperienceDeficit = 0.0,
        double sidearmUnfamiliarity = 0.0,
        double relativeBreakMagnitudeM = 0.0,
        double armDeceptionLv = 0.0,
        double aggressivenessLv = 0.0,
        double curveballAdjustmentLv = 0.0,
        double? familiarityBreakM = null)
    {
        double p;
        if (inZone)
        {
            if (strikes >= 2)
            {
                // 追い込まれてからは「縁は見送り・真ん中は振る」をはっきり分ける（issue #1967）。
                // 0〜1ストライクの式（ChaseBreakSlope・ZoneEdgeSwingPenalty の線形減衰）はここでは使わず、
                // その値も変えない。縁への近さは基準点（TwoStrikeZoneEdgeRef）からの2乗差で効かせる＝
                // 基準より中心側は加点・外側は減点で、2ストライクの見逃し総量を素のまま（TwoStrikeSwingBoost
                // 一律加点のみ）に近く保ちつつ縁へ寄せる（平均保存。issue本文の実測試算を2乗の形に写した）。
                // 変化球のストレートからの外れ（relativeBreakMagnitudeM、ストレート自身は0）だけを
                // 「真ん中でも変化球なら見送りうる」として残す＝真ん中のストレートはほぼ必ず振る。
                // 変化球の項は (1−縁への近さ)² で重みを付け、真ん中だけに絞って効かせる（issue #1967）。
                // 線形の重みだと中間帯（1/3〜2/3）にも半分近く効いてしまい、中間・縁の見送りまで膨らんだ
                // （実測で確認済み）。2乗にして中心だけへ絞り込む。縁の球は位置だけで十分見送られる
                // （上のTwoStrikeZoneEdgePenaltyが担う）ため、ここへ重ねて縁・中間の見送りを増やさない。
                var edgeRef = coeff.TwoStrikeZoneEdgeRef;
                var centerWeight = (1.0 - zoneEdgeProximity) * (1.0 - zoneEdgeProximity);
                p = coeff.ZoneSwingBase + (batter.Discipline - 50) * coeff.ZoneSwingDisciplineSlope
                    - coeff.TwoStrikeZoneEdgePenalty * (zoneEdgeProximity * zoneEdgeProximity - edgeRef * edgeRef)
                    - coeff.TwoStrikeMiddleBreakSlope * relativeBreakMagnitudeM * centerWeight;
            }
            else
            {
                p = coeff.ZoneSwingBase + (batter.Discipline - 50) * coeff.ZoneSwingDisciplineSlope
                    - coeff.ChaseBreakSlope * breakMagnitudeM
                    - coeff.ZoneEdgeSwingPenalty * zoneEdgeProximity;
                // 積極性（隠し能力・issue #2046）A: ストライクを早く振る。平均の打者は0＝恒等。
                if (aggressivenessLv != 0.0) p += Aggressiveness.ZoneSwingShift(aggressivenessLv, coeff);
            }
        }
        else
        {
            // 選球眼が高いほど釣られにくい。変化量は釣られを増やすが、ゾーンから遠いほど減衰する。
            // 慣れ（設計書02 §2.3b・issue times-through-order-familiarity）: 同一投手との対戦回数ぶん釣られにくくなる。
            p = coeff.ChaseBase - (batter.Discipline - 50) * coeff.ChaseDisciplineSlope
                + coeff.ChaseBreakSlope * breakMagnitudeM
                - coeff.ChaseDistanceSlope * distanceOutsideM
                // 割引に使う変化量は呼び出し側が球種で選べる（スローカーブは0・issue #3256 の ContactModel.FamiliarityBreakM）。null＝breakMagnitudeM。
                - coeff.FamiliarityChasePerPa * ContactModel.FamiliarityEffect(familiarityPa, familiarityBreakM ?? breakMagnitudeM, coeff)
                // 対左投手経験（issue #1072）: 左腕を見慣れていないほど釣られやすい（見極めの不利）。
                + coeff.LeftInexperienceChasePerDeficit * leftExperienceDeficit
                // 横手の見慣れなさ（設計書02 §2.2・issue #1974）: 同じ側の打者×横手投手のときだけ釣られやすい。
                + coeff.SidearmSameSideChaseBonus * sidearmUnfamiliarity
                // 腕の振り（隠し能力・issue #2062）: 変化球に気づくのが遅いほど釣られやすい。ストレート・平均の投手は0＝恒等。
                + coeff.ArmDeceptionChasePerLevel * armDeceptionLv
                // 変化球対応（隠し能力・issue #2048）: 変化球の変化量に付いていけるほど釣られにくい。ストレート・平均の打者は0＝恒等。
                - coeff.BatterCurveballAdjustmentChasePerLevel * curveballAdjustmentLv;
        }

        if (strikes >= 2) p += coeff.TwoStrikeSwingBoost;
        if (balls >= 3 && strikes == 0) p *= coeff.ThreeZeroSwingFactor;
        // 初球・序盤カウントの見送りはゾーン内だけ（issue #683）。ゾーン外の球を見送る率まで下げると四球が増えすぎ、
        // 「甘い球を見逃してストライクを先行される」＝実際の初球見送りの姿から外れる。
        if (inZone)
        {
            // 積極性（issue #2046）B: 初球の様子見を弱める。平均の打者は FirstPitchSwingFactor ちょうど。
            if (balls == 0 && strikes == 0) p *= aggressivenessLv == 0.0 ? coeff.FirstPitchSwingFactor : Aggressiveness.FirstPitchFactor(aggressivenessLv, coeff);
            else if (strikes < 2 && balls < 3) p *= coeff.EarlyCountSwingFactor;
        }

        return MathUtil.Clamp(p * swingFactor, 0.02, 0.98);
    }

    /// <summary>スイングするか。<paramref name="swingFactor"/>・<paramref name="zoneEdgeProximity"/>・<paramref name="strikes"/>・<paramref name="balls"/>・<paramref name="leftExperienceDeficit"/>・<paramref name="relativeBreakMagnitudeM"/>・<paramref name="armDeceptionLv"/>・<paramref name="aggressivenessLv"/>・<paramref name="curveballAdjustmentLv"/> の意味は <see cref="SwingProbability"/> を参照。</summary>
    public static bool DecideSwing(
        bool inZone,
        double distanceOutsideM,
        double breakMagnitudeM,
        BatterAttributes batter,
        BattingCoefficients coeff,
        IRandomSource rng,
        double swingFactor = 1.0,
        double zoneEdgeProximity = 0.0,
        int familiarityPa = 0,
        int strikes = 0,
        int balls = 0,
        double leftExperienceDeficit = 0.0,
        double sidearmUnfamiliarity = 0.0,
        double relativeBreakMagnitudeM = 0.0,
        double armDeceptionLv = 0.0,
        double aggressivenessLv = 0.0,
        double curveballAdjustmentLv = 0.0,
        double? familiarityBreakM = null)
        => MathUtil.Chance(
            SwingProbability(inZone, distanceOutsideM, breakMagnitudeM, batter, coeff, swingFactor, zoneEdgeProximity,
                familiarityPa, strikes, balls, leftExperienceDeficit, sidearmUnfamiliarity, relativeBreakMagnitudeM, armDeceptionLv,
                aggressivenessLv, curveballAdjustmentLv, familiarityBreakM), rng);
}
