using System.Linq;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Pitching;

/// <summary>
/// 回転数を球速に比例させる（issue #2250・2026-12-10 オーナー決定 案A）。
/// 回転数＝代表の球速×15.17×(1＋(球威−50)×0.00273)。代表の球速＝本来の最速−毎球の平均の落ち（疲れ・調子の最速は読まない）。
/// </summary>
public sealed class SpinFromVelocityTests
{
    private const double KmhPerMph = 1.609344;
    private static readonly PitchingCoefficients P = new();
    private static readonly Aerodynamics Aero = new();
    private static readonly MoundGeometry Mound = new();

    private static double Rpm(Vector3D spin) => PitchSpinModel.ToRpmAndTilt(spin).Rpm;

    [Theory]
    [InlineData(145.0, 50, 2200.0)]   // 今までの基準と同じ（145km/h・球威50で 2200rpm）
    [InlineData(114.0, 50, 1730.0)]   // issue の目安（114km/h で 1,700台）
    [InlineData(130.0, 50, 1972.0)]   // issue の目安（130km/h で 1,900〜2,000）
    [InlineData(145.0, 25, 2050.0)]   // 球威25＝−6.8%
    [InlineData(145.0, 75, 2350.0)]   // 球威75＝＋6.8%
    public void FastballRpm_KnownValues(double kmh, int power, double expected)
    {
        Assert.Equal(expected, PitchSpinModel.FastballRpm(P, kmh, power), 1.0);   // ±1rpm（係数 15.17 は 2200/145 の丸め）
        Assert.Equal(expected, Rpm(PitchSpinModel.FastballSpin(P, kmh, power)), 1.0);
    }

    [Fact]
    public void FastballRpmPerMph_IsTheSameAtEveryVelocity_AndInsideTheMlbAverage()
    {
        foreach (var kmh in new[] { 100.0, 114.0, 128.0, 145.0, 155.0 })
        {
            var perMph = PitchSpinModel.FastballRpm(P, kmh, 50) / (kmh / KmhPerMph);
            Assert.InRange(perMph, 24.3, 24.5);   // MLB の平均 24.0〜24.6 rpm/mph（issue #2250 の出典）
        }
    }

    [Fact]
    public void StuffChangesTheRpmByTheSameRatio_AtEveryVelocity()
    {
        foreach (var kmh in new[] { 110.0, 128.0, 150.0 })
        {
            var mid = PitchSpinModel.FastballRpm(P, kmh, 50);
            Assert.Equal(1.0 + 25 * 0.00273, PitchSpinModel.FastballRpm(P, kmh, 75) / mid, 9);
            Assert.Equal(1.0 - 25 * 0.00273, PitchSpinModel.FastballRpm(P, kmh, 25) / mid, 9);
        }
    }

    /// <summary>回転数÷球速が一定なのでホップ量は球速によらずほぼ一定（球威50で約43cm）。今までは遅い球ほどホップが大きかった。</summary>
    [Fact]
    public void Hop_IsNearlyConstantAcrossVelocity_AtTheSameStuff()
    {
        var hops = new[] { 100.0, 114.0, 128.0, 145.0, 155.0 }
            .Select(v => TrajectoryFeatureTable.LookupFeatures(Aero, Mound, PitchSpinModel.FastballSpin(P, v, 50), v).InducedVerticalBreakM)
            .ToArray();
        foreach (var h in hops) Assert.InRange(h, 0.425, 0.437);
        Assert.True(hops.Max() - hops.Min() < 0.005, $"ホップの幅 {(hops.Max() - hops.Min()) * 100:F2}cm");
    }

    /// <summary>変化球の基準回転（キレ50）も代表の球速に比例する。</summary>
    [Theory]
    [InlineData(PitchType.Slider)]
    [InlineData(PitchType.Curve)]
    [InlineData(PitchType.Fork)]
    [InlineData(PitchType.Changeup)]
    public void BreakingBallNominalSpin_ScalesWithVelocity(PitchType type)
    {
        var fast = Rpm(PitchSpinModel.NominalSpin(P, 145.0, type));
        var slow = Rpm(PitchSpinModel.NominalSpin(P, 114.0, type));
        Assert.Equal(114.0 / 145.0, slow / fast, 9);
        Assert.Equal(145.0 * P.SpinRpmPerKmh * P.AxisFor(type).RpmScale, fast, 6);
        // キレ50の変化球は基準回転そのもの（ストレートの球威に左右されない）＝同じ球速の中では今までどおり。
        Assert.Equal(slow, Rpm(PitchSpinModel.SpinFor(P, 114.0, type, 50, 80)), 6);
    }

    [Fact]
    public void SpinVelocity_IsTheTopSpeedMinusTheMeanDrop()
    {
        var p = new PitcherAttributes { MaxVelocityKmh = 145.0 };
        Assert.Equal(145.0 - P.VelocityDropMeanKmh, PitchSpinModel.SpinVelocityKmh(P, p), 9);
    }

    /// <summary>疲れで最速が下がっても代表の球速は動かない＝回転は球威の低下（stuff_drop_*）だけで下がる（二重に下げない）。</summary>
    [Fact]
    public void Fatigue_DoesNotLowerTheSpinVelocity_OnlyTheStuffDropLowersTheSpin()
    {
        var fresh = new PitcherAttributes { MaxVelocityKmh = 140.0, StaminaPitches = 100, Repertoire = new[] { PitchSlot.FastballOf(60) } };
        var tired = PitchingFatigue.Effective(fresh, 130.0, new FatigueCoefficients());
        Assert.True(tired.MaxVelocityKmh < fresh.MaxVelocityKmh, "疲れで最速は下がる");
        Assert.Equal(PitchSpinModel.SpinVelocityKmh(P, fresh), PitchSpinModel.SpinVelocityKmh(P, tired), 9);
        var freshPower = fresh.Repertoire!.Single().Power;
        var tiredPower = tired.Repertoire!.Single().Power;
        Assert.True(tiredPower < freshPower, "疲れで球威は下がる");
        var v = PitchSpinModel.SpinVelocityKmh(P, tired);
        Assert.Equal(PitchSpinModel.FastballRpm(P, v, tiredPower), Rpm(PitchSpinModel.FastballSpin(P, v, tiredPower)), 6);
    }

    /// <summary>調子で最速が動いても代表の球速は動かない（調子は有効軸＝球威・キレで回転に入る）。疲れの後に調子が掛かっても本来の最速が残る。</summary>
    [Fact]
    public void Form_DoesNotMoveTheSpinVelocity_EvenAfterFatigue()
    {
        var fresh = new PitcherAttributes { MaxVelocityKmh = 140.0, StaminaPitches = 100 };
        var form = new FormCoefficients();
        var hot = FormModel.ApplyPitcher(fresh, Condition.Excellent, 0.8, form);
        Assert.NotEqual(fresh.MaxVelocityKmh, hot.MaxVelocityKmh);
        Assert.Equal(140.0, hot.BaseMaxVelocityKmh, 9);
        var tiredThenHot = FormModel.ApplyPitcher(PitchingFatigue.Effective(fresh, 130.0, new FatigueCoefficients()), Condition.Excellent, 0.8, form);
        Assert.Equal(140.0, tiredThenHot.BaseMaxVelocityKmh, 9);
    }

    /// <summary>選手分析の回転数（E2・<see cref="PitchSpinLines"/>）も同じ代表の球速で出す。</summary>
    [Fact]
    public void PitchSpinLines_UseTheSpinVelocityOfEachPitcher()
    {
        var ctx = new GameContext();
        var team = StrengthTeamFactory.Create(55, "A", new Xoshiro256Random(4));
        foreach (var kmh in new[] { 118.0, 145.0 })
        {
            var attributes = new PitcherAttributes { MaxVelocityKmh = kmh, Repertoire = new[] { PitchSlot.FastballOf(50 - AbilityScale.Delta) } };
            var pitcher = team.BattingOrder[0] with { SourceId = 7, Pitching = attributes };
            var line = PitchSpinLines.Of(team with { BattingOrder = team.BattingOrder.Select((p, i) => i == 0 ? pitcher : p).ToArray() },
                false, ctx.Pitching, ctx.Batting.AbilityEffect).Single(l => l.PlayerId == 7 && l.Type == PitchType.Fastball);
            Assert.Equal((kmh - ctx.Pitching.VelocityDropMeanKmh) * ctx.Pitching.SpinRpmPerKmh, line.Rpm, 6);
        }
    }
}
