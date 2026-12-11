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
/// 上の端は頭打ち（issue #2263・案H）: 代表の球速を膝140・幅5で、回転数を膝2200rpm・幅200でなめらかに寝かせる。
/// 比例の検査は膝より下（代表の球速140以下・回転数2200以下）で行い、頭打ちは下の <c>Cap_*</c> で既知の値と突き合わせる。
/// </summary>
public sealed class SpinFromVelocityTests
{
    private const double KmhPerMph = 1.609344;
    private static readonly PitchingCoefficients P = new();
    private static readonly Aerodynamics Aero = new();
    private static readonly MoundGeometry Mound = new();

    private static double Rpm(Vector3D spin) => PitchSpinModel.ToRpmAndTilt(spin).Rpm;

    [Theory]
    [InlineData(114.0, 50, 1730.0)]   // issue の目安（114km/h で 1,700台）
    [InlineData(130.0, 50, 1972.0)]   // issue の目安（130km/h で 1,900〜2,000）
    [InlineData(140.0, 50, 2124.0)]   // 膝ちょうど（頭打ちは掛からない）
    [InlineData(130.0, 25, 1837.0)]   // 球威25＝−6.8%
    [InlineData(130.0, 75, 2107.0)]   // 球威75＝＋6.8%
    public void FastballRpm_KnownValues(double kmh, int power, double expected)
    {
        Assert.Equal(expected, PitchSpinModel.FastballRpm(P, kmh, power), 1.0);   // ±1rpm（係数 15.17 は 2200/145 の丸め）
        Assert.Equal(expected, Rpm(PitchSpinModel.FastballSpin(P, kmh, power)), 1.0);
    }

    [Fact]
    public void FastballRpmPerMph_IsTheSameAtEveryVelocity_AndInsideTheMlbAverage()
    {
        foreach (var kmh in new[] { 100.0, 114.0, 128.0, 140.0 })   // 膝（代表の球速140）より下
        {
            var perMph = PitchSpinModel.FastballRpm(P, kmh, 50) / (kmh / KmhPerMph);
            Assert.InRange(perMph, 24.3, 24.5);   // MLB の平均 24.0〜24.6 rpm/mph（issue #2250 の出典）
        }
    }

    [Fact]
    public void StuffChangesTheRpmByTheSameRatio_AtEveryVelocity()
    {
        foreach (var kmh in new[] { 110.0, 128.0, 135.0 })   // 球威75でも回転数の膝 2200 より下
        {
            var mid = PitchSpinModel.FastballRpm(P, kmh, 50);
            Assert.Equal(1.0 + 25 * 0.00273, PitchSpinModel.FastballRpm(P, kmh, 75) / mid, 9);
            Assert.Equal(1.0 - 25 * 0.00273, PitchSpinModel.FastballRpm(P, kmh, 25) / mid, 9);
        }
    }

    /// <summary>回転数÷球速が一定なのでホップ量は球速によらずほぼ一定（球威50で約43cm）。今までは遅い球ほどホップが大きかった。
    /// 膝（代表の球速140）より上は頭打ちで回転が増えなくなる＝ホップが少しずつ小さくなる（<see cref="Cap_HopShrinksAboveTheKnee_ButStaysAboveTheOldModel"/>）。</summary>
    [Fact]
    public void Hop_IsNearlyConstantAcrossVelocity_AtTheSameStuff()
    {
        var hops = new[] { 100.0, 114.0, 128.0, 140.0 }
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
        foreach (var kmh in new[] { 118.0, 144.0 })   // 代表の球速 114／140（頭打ちの膝まで）
        {
            var attributes = new PitcherAttributes { MaxVelocityKmh = kmh, Repertoire = new[] { PitchSlot.FastballOf(50 - AbilityScale.Delta) } };
            var pitcher = team.BattingOrder[0] with { SourceId = 7, Pitching = attributes };
            var line = PitchSpinLines.Of(team with { BattingOrder = team.BattingOrder.Select((p, i) => i == 0 ? pitcher : p).ToArray() },
                false, ctx.Pitching, ctx.Batting.AbilityEffect).Single(l => l.PlayerId == 7 && l.Type == PitchType.Fastball);
            Assert.Equal((kmh - ctx.Pitching.VelocityDropMeanKmh) * ctx.Pitching.SpinRpmPerKmh, line.Rpm, 6);
        }
    }

    // ── 上の端の頭打ち（issue #2263・2026-12-11 オーナー決定 案H） ──

    /// <summary>なめらかな頭打ちの形: 膝まで恒等・膝で傾き1・上限 膝＋幅・膝0以下は無効。</summary>
    [Fact]
    public void Saturate_KnownValues()
    {
        Assert.Equal(139.0, PitchSpinModel.Saturate(139.0, 140.0, 5.0), 12);
        Assert.Equal(140.0, PitchSpinModel.Saturate(140.0, 140.0, 5.0), 12);
        Assert.Equal(140.0 + 5.0 * (1.0 - System.Math.Exp(-1.0)), PitchSpinModel.Saturate(145.0, 140.0, 5.0), 12);   // 143.1606
        Assert.Equal(143.1606, PitchSpinModel.Saturate(145.0, 140.0, 5.0), 4);
        Assert.True(PitchSpinModel.Saturate(1000.0, 140.0, 5.0) <= 145.0);   // 上限 膝＋幅（遠くでは浮動小数でちょうど145）
        Assert.Equal(1.0, (PitchSpinModel.Saturate(140.001, 140.0, 5.0) - 140.0) / 0.001, 3);   // 膝で傾き1（折れが無い）
        Assert.Equal(3000.0, PitchSpinModel.Saturate(3000.0, 0.0, 5.0), 12);                     // 膝0＝無効
        Assert.Equal(140.0, PitchSpinModel.Saturate(150.0, 140.0, 0.0), 12);                     // 幅0＝膝で切る
    }

    /// <summary>係数の既定（YAML と同じ）: 代表の球速の膝140・幅5、回転数の膝2200・幅200。</summary>
    [Fact]
    public void Cap_Defaults()
    {
        Assert.Equal(140.0, P.SpinVelocityCapKneeKmh);
        Assert.Equal(5.0, P.SpinVelocityCapWidthKmh);
        Assert.Equal(2200.0, P.FastballRpmCapKneeRpm);
        Assert.Equal(200.0, P.FastballRpmCapWidthRpm);
    }

    /// <summary>頭打ち後の回転数（既知の値。代表の球速 km/h・球威）。145＝代表の球速の頭打ちだけ・球威の高い行は回転数の頭打ちも掛かる。</summary>
    [Theory]
    [InlineData(145.0, 50, 2171.75)]   // 143.16×15.17
    [InlineData(145.0, 25, 2023.52)]
    [InlineData(145.0, 75, 2290.22)]   // 143.16×15.17×1.06825＝2319.9 → 回転数の頭打ちで 2290
    [InlineData(150.0, 50, 2189.38)]
    [InlineData(161.0, 50, 2198.51)]   // 最速165km/h（極端な値）
    [InlineData(161.0, 99, 2353.69)]   // 最速165km/h・球威99（全能力99）: 頭打ち前は 2769rpm
    [InlineData(140.0, 99, 2329.27)]   // 膝ちょうど・球威99（回転数の頭打ちだけ）
    [InlineData(128.0, 99, 2201.50)]   // 平均の投手（最速132）の球威99はほとんど変わらない
    public void Cap_FastballRpm_KnownValues(double kmh, int power, double expected)
    {
        Assert.Equal(expected, PitchSpinModel.FastballRpm(P, kmh, power), 0.02);   // ±0.02rpm（期待値は小数2桁に丸めた値）
        Assert.Equal(expected, Rpm(PitchSpinModel.FastballSpin(P, kmh, power)), 0.02);
    }

    /// <summary>頭打ちは上限を超えない（代表の球速 145・回転数 2400）・球速と球威の向きは逆転しない（単調に増える）。</summary>
    [Fact]
    public void Cap_NeverExceedsTheCeiling_AndKeepsTheDirection()
    {
        for (var power = 1; power <= 99; power += 7)
        {
            var prev = 0.0;
            for (var kmh = 100.0; kmh <= 200.0; kmh += 2.5)
            {
                var rpm = PitchSpinModel.FastballRpm(P, kmh, power);
                Assert.True(rpm <= 2400.0 && rpm <= 145.0 * P.SpinRpmPerKmh * (1.0 + (power - 50) * P.SpinPowerRatioPerLevel) + 1e-9,
                    $"{kmh}km/h・球威{power}: {rpm:F1}rpm");
                Assert.True(rpm >= prev, $"{kmh}km/h・球威{power}: 球速で回転が減った");
                prev = rpm;
            }
        }
        for (var power = 2; power <= 99; power++)
            Assert.True(PitchSpinModel.FastballRpm(P, 160.0, power) > PitchSpinModel.FastballRpm(P, 160.0, power - 1), "球威で回転が増える");
    }

    /// <summary>
    /// 膝より上はホップが少しずつ小さくなる（回転が増えず球速だけ上がる）。球威50で 140→161（最速165）の差は約4cm、
    /// 変化球の基準回転は頭打ちしない（変化球だけ寝かせても極端な値が戻らなかった・#2263 の表）。
    /// </summary>
    [Fact]
    public void Cap_HopShrinksAboveTheKnee_ButStaysAboveTheOldModel()
    {
        double Hop(double v, int power) => TrajectoryFeatureTable.LookupFeatures(Aero, Mound, PitchSpinModel.FastballSpin(P, v, power), v).InducedVerticalBreakM;
        var knee = Hop(140.0, 50);
        var top = Hop(161.0, 50);
        Assert.InRange(knee - top, 0.03, 0.05);
        Assert.True(Hop(150.0, 50) < Hop(145.0, 50) && Hop(155.0, 50) < Hop(150.0, 50), "膝より上は速いほどホップが小さい");
        Assert.InRange(Hop(161.0, 99), 0.40, 0.43);   // 全能力99のストレート（頭打ち前 48.6cm）
        Assert.Equal(161.0 * P.SpinRpmPerKmh * P.AxisFor(PitchType.Slider).RpmScale, Rpm(PitchSpinModel.NominalSpin(P, 161.0, PitchType.Slider)), 6);
    }
}
