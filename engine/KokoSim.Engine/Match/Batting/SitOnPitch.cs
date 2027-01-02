using System;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Batting;

/// <summary>
/// 狙い球の効き目（issue #3683・設計書09 §1.1b・2027-01-02 オーナー決定「中」）。監督の「直球狙え」「変化球狙え」を、その1球へ載せる。
/// <list type="bullet">
/// <item>狙いどおりの球: 速さの差に崩されない（緩急のずれ0）。空振りが減り、強く打ち、球をよく見極める。</item>
/// <item>違う球: 緩急の計算の「前の球の速さ」を<b>狙った球の速さ</b>に替える＝直球狙いは変化球に泳ぎ、変化球狙いは直球に差し込まれる。
///   空振りが増え、当たっても弱く、ボール球に手が出てストライクを見逃す。</item>
/// </list>
/// 乱数は使わない。指示が無い球は <see cref="PitchPlan"/> をそのまま返す＝今と1ビットも同じ。
/// </summary>
public static class SitOnPitch
{
    /// <summary>直球狙いの「直球」か（ストレートだけ。ツーシームなどの動く球は変化球に数える＝配球の選び方と同じ分け方）。</summary>
    public static bool IsFastball(PitchType type) => type == PitchType.Fastball;

    /// <summary>狙い <paramref name="sit"/> をこの球へ載せる。</summary>
    public static PitchPlan Apply(
        PitchPlan plan, PitchSit sit, PitcherAttributes pitcher, BattingCoefficients c, PitchingCoefficients pitching)
    {
        if (sit == PitchSit.None) return plan;
        var fastSit = sit == PitchSit.Fastball;
        if (fastSit == IsFastball(plan.Type))
            return plan with
            {
                Sit = sit, SpeedChangeKmh = 0.0,
                SitWhiffLogit = -(fastSit ? c.SitFastballHitWhiff : c.SitBreakingHitWhiff),
                SitQualityShift = fastSit ? c.SitFastballHitQuality : c.SitBreakingHitQuality,
                SitEye = fastSit ? c.SitFastballHitEye : c.SitBreakingHitEye,
            };

        var ratio = plan.SpeedRatioOverride ?? pitching.AxisFor(plan.Type).SpeedRatio;
        var expectedKmh = plan.ReactionKmh / ratio * (fastSit ? 1.0 : MeanBreakingSpeedRatio(pitcher, pitching));
        return plan with
        {
            Sit = sit, SpeedChangeKmh = plan.ReactionKmh - expectedKmh,
            SitWhiffLogit = fastSit ? c.SitFastballMissWhiff : c.SitBreakingMissWhiff,
            SitQualityShift = -(fastSit ? c.SitFastballMissQuality : c.SitBreakingMissQuality),
            SitEye = -(fastSit ? c.SitFastballMissEye : c.SitBreakingMissEye),
        };
    }

    /// <summary>
    /// 見極めの倍率（スイング確率に掛ける）。見極め＋＝ストライクを振り、ボール球を見送る。−＝その逆。0 は 1.0 ちょうど。
    /// ストライクを振る側は半分の効き（もともと多く振るので）。
    /// </summary>
    public static double SwingFactor(double eye, bool inZone)
        => eye == 0.0 ? 1.0 : Math.Max(0.0, inZone ? 1.0 + 0.5 * eye : 1.0 - eye);

    /// <summary>その投手の変化球の、ストレートに対する速さの比の平均（変化球狙いの打者が待つ速さ）。変化球が無ければ 1。</summary>
    private static double MeanBreakingSpeedRatio(PitcherAttributes pitcher, PitchingCoefficients pitching)
    {
        double sum = 0.0;
        var n = 0;
        foreach (var slot in pitcher.EffectiveRepertoire)
        {
            if (IsFastball(slot.Type)) continue;
            sum += pitching.AxisFor(slot.Type).SpeedRatio;
            n++;
        }
        return n > 0 ? sum / n : 1.0;
    }
}
