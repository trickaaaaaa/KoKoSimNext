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
        double sidearmUnfamiliarity = 0.0)
    {
        double p;
        if (inZone)
        {
            p = coeff.ZoneSwingBase + (batter.Discipline - 50) * coeff.ZoneSwingDisciplineSlope
                - coeff.ChaseBreakSlope * breakMagnitudeM
                - coeff.ZoneEdgeSwingPenalty * zoneEdgeProximity;
        }
        else
        {
            // 選球眼が高いほど釣られにくい。変化量は釣られを増やすが、ゾーンから遠いほど減衰する。
            // 慣れ（設計書02 §2.3b・issue times-through-order-familiarity）: 同一投手との対戦回数ぶん釣られにくくなる。
            p = coeff.ChaseBase - (batter.Discipline - 50) * coeff.ChaseDisciplineSlope
                + coeff.ChaseBreakSlope * breakMagnitudeM
                - coeff.ChaseDistanceSlope * distanceOutsideM
                - coeff.FamiliarityChasePerPa * ContactModel.FamiliarityEffect(familiarityPa, breakMagnitudeM, coeff)
                // 対左投手経験（issue #1072）: 左腕を見慣れていないほど釣られやすい（見極めの不利）。
                + coeff.LeftInexperienceChasePerDeficit * leftExperienceDeficit
                // 横手の見慣れなさ（設計書02 §2.2・issue #1974）: 同じ側の打者×横手投手のときだけ釣られやすい。
                + coeff.SidearmSameSideChaseBonus * sidearmUnfamiliarity;
        }

        if (strikes >= 2) p += coeff.TwoStrikeSwingBoost;
        if (balls >= 3 && strikes == 0) p *= coeff.ThreeZeroSwingFactor;
        // 初球・序盤カウントの見送りはゾーン内だけ（issue #683）。ゾーン外の球を見送る率まで下げると四球が増えすぎ、
        // 「甘い球を見逃してストライクを先行される」＝実際の初球見送りの姿から外れる。
        if (inZone)
        {
            if (balls == 0 && strikes == 0) p *= coeff.FirstPitchSwingFactor;
            else if (strikes < 2 && balls < 3) p *= coeff.EarlyCountSwingFactor;
        }

        return MathUtil.Clamp(p * swingFactor, 0.02, 0.98);
    }

    /// <summary>スイングするか。<paramref name="swingFactor"/>・<paramref name="zoneEdgeProximity"/>・<paramref name="strikes"/>・<paramref name="balls"/>・<paramref name="leftExperienceDeficit"/> の意味は <see cref="SwingProbability"/> を参照。</summary>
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
        double sidearmUnfamiliarity = 0.0)
        => MathUtil.Chance(
            SwingProbability(inZone, distanceOutsideM, breakMagnitudeM, batter, coeff, swingFactor, zoneEdgeProximity,
                familiarityPa, strikes, balls, leftExperienceDeficit, sidearmUnfamiliarity), rng);
}
