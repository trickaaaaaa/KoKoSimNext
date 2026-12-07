using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Batting;

/// <summary>
/// 緩急（前の球との球速差・issue #2047・2026-12-07 オーナー決定）と打者の隠し能力「緩急への強さ」。前の球との反応球速の差 Δ が
/// 大きいほど空振りが増え・打球が弱くなり、方向は符号付きでずれる（速い＝振り遅れ・遅い＝泳ぐ）。平均の打者にも効き、
/// 緩急への強さが高いほど縮む。打席の頭の1球は Δ＝0（前の球を打席の頭で忘れる）。
/// </summary>
public sealed class SpeedChangeTests
{
    private static readonly BattingCoefficients C = new();

    private static BatterAttributes Batter(int resilience)
        => BatterAttributes.LeagueAverage with
        {
            Hidden = HiddenTraits.Empty.With(HiddenTraitCatalog.SpeedChangeResilience.Id, resilience),
        };

    private static PitchPlan Plan(double speedChangeKmh)
        => new() { Type = PitchType.Curve, AimX = 0, AimY = 0.8, VelocityKmh = 110, Stuff = 0, SpeedChangeKmh = speedChangeKmh };

    [Fact]
    public void AtTheReference_ChangesNothing_AndTheDirectionNeedsAChange()
    {
        foreach (var lv in new[] { 20, AbilityScale.AverageDisplay, 80 })
            Assert.Equal(0.0, SpeedChange.TimingShift(Batter(lv), 0.0, C));
        // 基準ちょうどの |Δ| は平均の打者で空振り・打球の強さとも0（リーグ全体の率は今と揃う）。
        Assert.Equal(0.0, SpeedChange.WhiffLogit(Batter(AbilityScale.AverageDisplay), C.SpeedChangeWhiffRefKmh, C), 12);
        Assert.Equal(0.0, SpeedChange.QualityShift(Batter(AbilityScale.AverageDisplay), -C.SpeedChangeQualityRefKmh, C), 12);
        // 基準より小さい差（打席の頭の1球を含む）は少しだけ楽になる。
        Assert.True(SpeedChange.WhiffLogit(Batter(AbilityScale.AverageDisplay), 0.0, C) < 0.0);
        Assert.Equal(1.0, SpeedChange.Susceptibility(0.0, C));
        Assert.Equal(0.0, SpeedChange.EffectLv(BatterAttributes.LeagueAverage, C.AbilityEffect));   // 持っていない打者
    }

    [Fact]
    public void BiggerSpeedChange_MoreWhiffsAndWeakerContact_EvenForTheAverageBatter()
    {
        var avg = Batter(AbilityScale.AverageDisplay);
        Assert.True(SpeedChange.WhiffLogit(avg, -25, C) > SpeedChange.WhiffLogit(avg, -10, C));
        Assert.True(SpeedChange.WhiffLogit(avg, 25, C) > 0.0);   // 速くなっても崩れる（大きさで効く）
        Assert.Equal(SpeedChange.WhiffLogit(avg, 25, C), SpeedChange.WhiffLogit(avg, -25, C));
        Assert.True(SpeedChange.QualityShift(avg, -25, C) < SpeedChange.QualityShift(avg, -10, C));
        Assert.True(SpeedChange.QualityShift(avg, 25, C) < 0.0);

        var features = default(PitchTrajectoryFeatures);
        Assert.True(ContactModel.WhiffProbability(avg, Plan(-25), features, true, C)
                    > ContactModel.WhiffProbability(avg, Plan(0), features, true, C));
    }

    [Fact]
    public void Timing_IsSigned_FasterIsLate_SlowerIsEarly()
    {
        var avg = Batter(AbilityScale.AverageDisplay);
        Assert.True(SpeedChange.TimingShift(avg, 20, C) > 0.0);    // 前より速い＝振り遅れ
        Assert.True(SpeedChange.TimingShift(avg, -20, C) < 0.0);   // 前より遅い＝泳ぐ
        var features = default(PitchTrajectoryFeatures);
        Assert.True(ContactModel.TimingOffsetMean(avg, Plan(-20), features, C) < ContactModel.TimingOffsetMean(avg, Plan(0), features, C));
    }

    [Fact]
    public void Resilient_CollapsesLess_AndNeverReverses()
    {
        var weak = Batter(20);
        var avg = Batter(AbilityScale.AverageDisplay);
        var strong = Batter(80);
        Assert.True(SpeedChange.WhiffLogit(strong, -25, C) < SpeedChange.WhiffLogit(avg, -25, C));
        Assert.True(SpeedChange.WhiffLogit(weak, -25, C) > SpeedChange.WhiffLogit(avg, -25, C));
        Assert.True(SpeedChange.QualityShift(strong, -25, C) > SpeedChange.QualityShift(avg, -25, C));
        // 崩れやすさは0で止まる＝どれだけ強くても、大きな緩急のほうが空振りしにくくなる（逆向き）ことはない。
        Assert.Equal(0.0, SpeedChange.Susceptibility(1000, C));
        Assert.True(SpeedChange.WhiffLogit(Batter(99), -25, C) >= SpeedChange.WhiffLogit(Batter(99), -5, C));
        Assert.True(SpeedChange.QualityShift(Batter(99), -25, C) <= SpeedChange.QualityShift(Batter(99), -5, C));
    }

    [Fact]
    public void Generation_GivesEveryPlayerAResilience_WithinTheClip()
    {
        var roster = ProspectGenerator.Intake(1, new RosterCoefficients(), new Xoshiro256Random(2047)).ToList();
        var clip = new RosterCoefficients().BatterSpeedChangeClipLv;
        var values = roster.Select(p =>
        {
            Assert.True(p.Hidden.Has(HiddenTraitCatalog.SpeedChangeResilience.Id));
            return p.Hidden.Get(HiddenTraitCatalog.SpeedChangeResilience);
        }).ToList();
        Assert.All(values, v => Assert.InRange(v, AbilityScale.AverageDisplay - clip, AbilityScale.AverageDisplay + clip));
        Assert.Contains(values, v => v != AbilityScale.AverageDisplay);
    }

    // ── 育ち方（打席に立った実戦経験・積極性と同じ形） ──

    private static DevelopingPlayer Fielder(int resilience)
    {
        var p = new DevelopingPlayer { Name = "野手" };
        foreach (var k in AbilityKinds.All)
        {
            p.SetLevel(k, 50);
            p.SetCap(k, 99);
        }
        p.Hidden = p.Hidden.With(HiddenTraitCatalog.SpeedChangeResilience.Id, resilience);
        return p;
    }

    [Fact]
    public void BattingExperience_GrowsResilience_Slowly_AndStopsAtTheMax()
    {
        var c = new TrainingCoefficients();
        var p = Fielder(50);
        for (var i = 0; i < 120; i++) MatchGrowthModel.ApplyBattingExperience(p, 1.0, 1.0, c);
        Assert.InRange(p.Hidden.Get(HiddenTraitCatalog.SpeedChangeResilience) - 50, 2, 10);

        var top = Fielder((int)c.HiddenSpeedChangeMaxLv - 1);
        for (var i = 0; i < 5000; i++) MatchGrowthModel.ApplyBattingExperience(top, 1.0, 1.0, c);
        Assert.Equal(c.HiddenSpeedChangeMaxLv, top.Hidden.Get(HiddenTraitCatalog.SpeedChangeResilience));
    }

    [Fact]
    public void ExtremeHigh_IsTheExperienceMax()
    {
        var a = AbilityCatalog.Get(HiddenTraitCatalog.SpeedChangeResilience.Id);
        Assert.Equal(AbilityScale.Phys(new TrainingCoefficients().HiddenSpeedChangeMaxLv), a.ExtremeHigh);
    }
}
