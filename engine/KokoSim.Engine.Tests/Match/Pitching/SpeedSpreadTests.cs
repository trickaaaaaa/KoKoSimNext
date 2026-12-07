using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Pitching;

/// <summary>
/// 緩急の幅（投手の隠し能力・issue #2063・2026-12-07 オーナー決定）。カーブとチェンジアップの球速比を下げる（下限で止める・
/// フォークは入れない）。変化球練習でカーブかチェンジアップを鍛える球種に選んだ週の副効果で少し伸びる。
/// </summary>
public sealed class SpeedSpreadTests
{
    private static readonly PitchingCoefficients P = new();
    private static readonly AbilityEffectCoefficients E = new BattingCoefficients().AbilityEffect;

    private static PitcherAttributes Pitcher(int spread)
        => PitcherAttributes.LeagueAverage with { Hidden = HiddenTraits.Empty.With(HiddenTraitCatalog.SpeedSpread.Id, spread) };

    [Fact]
    public void Average_AndOtherPitches_KeepTheirRatio()
    {
        Assert.Null(SpeedSpread.RatioOverride(Pitcher(AbilityScale.AverageDisplay), PitchType.Curve, P, E));
        Assert.Null(SpeedSpread.RatioOverride(PitcherAttributes.LeagueAverage, PitchType.Changeup, P, E));   // 持っていない投手
        foreach (var t in new[] { PitchType.Fastball, PitchType.Fork, PitchType.Slider, PitchType.Sinker })
            Assert.Null(SpeedSpread.RatioOverride(Pitcher(76), t, P, E));
    }

    [Fact]
    public void WiderSpread_ThrowsCurveAndChangeupSlower_WithinTheBounds()
    {
        foreach (var t in new[] { PitchType.Curve, PitchType.Changeup })
        {
            var baseRatio = P.AxisFor(t).SpeedRatio;
            Assert.True(SpeedSpread.RatioOverride(Pitcher(76), t, P, E) < baseRatio);
            Assert.True(SpeedSpread.RatioOverride(Pitcher(24), t, P, E) > baseRatio);
            Assert.InRange(SpeedSpread.RatioOverride(Pitcher(99), t, P, E)!.Value, P.SpeedSpreadMinRatio, P.SpeedSpreadMaxRatio);
            Assert.InRange(SpeedSpread.RatioOverride(Pitcher(1), t, P, E)!.Value, P.SpeedSpreadMinRatio, P.SpeedSpreadMaxRatio);
        }
    }

    [Fact]
    public void Generation_GivesEveryPlayerASpread_WithinTheClip()
    {
        var roster = ProspectGenerator.Intake(1, new RosterCoefficients(), new Xoshiro256Random(2063)).ToList();
        var clip = new RosterCoefficients().PitcherSpeedSpreadClipLv;
        var values = roster.Select(p =>
        {
            Assert.True(p.Hidden.Has(HiddenTraitCatalog.SpeedSpread.Id));
            return p.Hidden.Get(HiddenTraitCatalog.SpeedSpread);
        }).ToList();
        Assert.All(values, v => Assert.InRange(v, AbilityScale.AverageDisplay - clip, AbilityScale.AverageDisplay + clip));
        Assert.Contains(values, v => v != AbilityScale.AverageDisplay);
    }

    // ── 育ち方（変化球練習で鍛える球種の副効果） ──

    private const int Ref = 300;

    private static DevelopingPlayer Thrower(int spread)
    {
        var p = new DevelopingPlayer { Name = "投手" };
        PitcherRoleResolver.SeedAptitudeForRole(p, true);
        foreach (var k in AbilityKinds.All)
        {
            p.SetLevel(k, 30);
            p.SetCap(k, 99);
        }
        p.LearnedPitches.Add(new LearnedPitch(PitchType.Slider, 0, 0));
        p.LearnedPitches.Add(new LearnedPitch(PitchType.Curve, 0, 0));
        p.LearnedPitches.Add(new LearnedPitch(PitchType.Changeup, 0, 0));
        p.Hidden = p.Hidden.With(HiddenTraitCatalog.SpeedSpread.Id, spread);
        return p;
    }

    private static void Train(DevelopingPlayer p, int weeks, TrainingCoefficients? c = null)
    {
        c ??= new TrainingCoefficients();
        var stages = new GrowthStageTable();
        var alloc = new[] { new MenuAllocation(TrainingMenu.BreakingBall, Ref) };
        for (var i = 0; i < weeks; i++)
            DevelopmentModel.TrainWeekPlan(p, alloc, Ref, 0, 1.0, stages, c);
    }

    private static double Spread(DevelopingPlayer p) => p.Hidden.Get(HiddenTraitCatalog.SpeedSpread);

    [Theory]
    [InlineData(PitchType.Curve)]
    [InlineData(PitchType.Changeup)]
    public void FocusOnCurveOrChangeup_GrowsTheSpread(PitchType focus)
    {
        var p = Thrower(50);
        p.BreakingBallFocus = focus;
        Train(p, 24);
        Assert.True(Spread(p) > 50, "鍛えた遅い球で緩急の幅が伸びていない");
    }

    [Fact]
    public void FocusOnOtherPitches_OrNoFocus_DoesNotGrowTheSpread()
    {
        var slider = Thrower(50);
        slider.BreakingBallFocus = PitchType.Slider;
        Train(slider, 24);
        Assert.Equal(50.0, Spread(slider));

        var even = Thrower(50);
        Train(even, 24);
        Assert.Equal(50.0, Spread(even));
    }

    [Fact]
    public void Growth_IsSmallerThanTheSharpness_AndStopsAtTheMax()
    {
        var p = Thrower(50);
        p.BreakingBallFocus = PitchType.Curve;
        Train(p, 24);
        Assert.True(Spread(p) - 50 < p.LearnedPitches[1].FocusGain, "副効果がキレの伸びより大きい");

        var c = new TrainingCoefficients();
        var top = Thrower((int)c.HiddenSpeedSpreadMaxLv - 1);
        top.BreakingBallFocus = PitchType.Curve;
        Train(top, 300, c);
        Assert.Equal(c.HiddenSpeedSpreadMaxLv, Spread(top));
    }

    [Fact]
    public void ExtremeHigh_IsTheTrainingMax()
    {
        var a = AbilityCatalog.Get(HiddenTraitCatalog.SpeedSpread.Id);
        Assert.Equal(AbilityScale.Phys(new TrainingCoefficients().HiddenSpeedSpreadMaxLv), a.ExtremeHigh);
    }
}
