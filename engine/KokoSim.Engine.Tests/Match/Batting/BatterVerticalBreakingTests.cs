using System;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Batting;

/// <summary>
/// 縦横の得手（隠し能力・issue #2051・設計書25 §4.7・2026-12-10 オーナー決定「符号つき1行」）: 縦に落ちる球（カーブ・フォーク・チェンジアップ・シンカー）に
/// ＋値・横に曲がる球（ツーシーム・カット・スライダー・シュート）に−値を、変化球対応の Lv に足してから効きの入口を通す。
/// 値0の打者とストレートは今と1ビットも同じ・乱数は引かない。
/// </summary>
public sealed class BatterVerticalBreakingTests
{
    private static readonly BattingCoefficients C = new();
    private static readonly PitchType[] Vertical = { PitchType.Curve, PitchType.Fork, PitchType.Changeup, PitchType.Sinker };
    private static readonly PitchType[] Horizontal = { PitchType.TwoSeam, PitchType.Cutter, PitchType.Slider, PitchType.Shuuto };

    private static BatterAttributes Batter(double split, double? curveball = null)
    {
        var h = HiddenTraits.Empty.With(HiddenTraitCatalog.BatterVerticalBreaking.Id, split);
        if (curveball is { } cb) h = h.With(HiddenTraitCatalog.BatterCurveballAdjustment.Id, cb);
        return new BatterAttributes { Contact = 50, Discipline = 50, Hidden = h };
    }

    private static PitchPlan Plan(PitchType type) => new()
    {
        Type = type, AimX = 0, AimY = 0.6, VelocityKmh = 125, Stuff = 0.5, ControlLevel = 60,
    };

    [Fact]
    public void Definition_IsTheCatalogRow_AsOneSignedPhysicalValueInLvDifference()
    {
        var d = HiddenTraitCatalog.BatterVerticalBreaking;
        Assert.Same(d, HiddenTraitCatalog.Find("batter_vertical_breaking"));
        Assert.Equal(HiddenTraitKind.Physical, d.Kind);
        Assert.Equal(HiddenTraitRole.Batter, d.Role);
        Assert.Equal(AbilityEntry.None, d.Entry);
        Assert.Equal("Lv差", d.Unit);
        Assert.Equal(0x2051UL, d.StreamSalt);
        Assert.Equal(0.0, d.Neutral);
        Assert.Null(d.ZeroSumGroup);
        Assert.Null(d.Growth);
        Assert.Null(d.Experience);
        var r = new KokoSim.Engine.Season.RosterCoefficients();
        Assert.Equal(15.0, d.Sigma(r));
        Assert.Equal(30.0, d.Clip(r));
    }

    [Fact]
    public void Shift_IsPlusOnVertical_MinusOnHorizontal_ZeroOnFastball()
    {
        var b = Batter(12);
        foreach (var t in Vertical) Assert.Equal(12.0, BatterCurveballAdjustment.VerticalBreakingShiftLv(b, t));
        foreach (var t in Horizontal) Assert.Equal(-12.0, BatterCurveballAdjustment.VerticalBreakingShiftLv(b, t));
        Assert.Equal(0.0, BatterCurveballAdjustment.VerticalBreakingShiftLv(b, PitchType.Fastball));
        Assert.Equal(0.0, BatterCurveballAdjustment.VerticalBreakingShiftLv(Batter(0), PitchType.Fork));
    }

    [Fact]
    public void EffectLv_GoesThroughTheEntry_WithOppositeSignsOnTheTwoGroups_AndNotOnFastballs()
    {
        var e = C.AbilityEffect;
        var avg = AbilityScale.AverageDisplay;
        var b = Batter(20);
        Assert.Equal(e.Batting(avg + 20) - e.Batting(avg), BatterCurveballAdjustment.EffectLv(b, PitchType.Fork, e));
        Assert.Equal(e.Batting(avg - 20) - e.Batting(avg), BatterCurveballAdjustment.EffectLv(b, PitchType.Slider, e));
        Assert.True(BatterCurveballAdjustment.EffectLv(b, PitchType.Fork, e) > 0 && BatterCurveballAdjustment.EffectLv(b, PitchType.Slider, e) < 0);
        Assert.Equal(0.0, BatterCurveballAdjustment.EffectLv(b, PitchType.Fastball, e));
        // 効きが恒等なら Lv 差そのまま。
        Assert.Equal(20.0, BatterCurveballAdjustment.EffectLv(b, PitchType.Curve, AbilityEffectCoefficients.Identity));
        Assert.Equal(-20.0, BatterCurveballAdjustment.EffectLv(b, PitchType.Shuuto, AbilityEffectCoefficients.Identity));
    }

    [Fact]
    public void EffectLv_AddsToCurveballAdjustment_BeforeTheEntry_AndClampsTo1To99()
    {
        var e = AbilityEffectCoefficients.Identity;
        var avg = AbilityScale.AverageDisplay;
        // 変化球対応 +10 と縦横 +20＝縦の球は +30・横の球は −10。
        var b = Batter(20, avg + 10);
        Assert.Equal(30.0, BatterCurveballAdjustment.EffectLv(b, PitchType.Fork, e));
        Assert.Equal(-10.0, BatterCurveballAdjustment.EffectLv(b, PitchType.Slider, e));
        // 1〜99で打ち切り（平均 43 に −30 を足しても Lv は 13 まで・上は 99 で止まる）。
        Assert.Equal(99 - avg, BatterCurveballAdjustment.EffectLv(Batter(30, 90), PitchType.Fork, e));
        Assert.Equal(1 - avg, BatterCurveballAdjustment.EffectLv(Batter(-60, 20), PitchType.Fork, e));
    }

    [Fact]
    public void Whiff_FallsOnTheStrongGroup_RisesOnTheWeakGroup_AndFastballIsUntouched()
    {
        var zero = Batter(0);
        var up = Batter(20);
        double W(BatterAttributes b, PitchType t) => ContactModel.WhiffProbability(b, Plan(t), new PitchTrajectoryFeatures(0.2, 0.0, 0.42), true, C);
        Assert.True(W(up, PitchType.Fork) < W(zero, PitchType.Fork));
        Assert.True(W(up, PitchType.Slider) > W(zero, PitchType.Slider));
        Assert.Equal(W(zero, PitchType.Fastball), W(up, PitchType.Fastball));
        // 値0の打者は持っていない打者と同じ（恒等）。
        var none = new BatterAttributes { Contact = 50, Discipline = 50 };
        foreach (PitchType t in Enum.GetValues(typeof(PitchType))) Assert.Equal(W(none, t), W(zero, t));
    }

    [Fact]
    public void Chase_FallsOnTheStrongGroup_RisesOnTheWeakGroup()
    {
        var up = Batter(20);
        double P(PitchType t) => BatterDecision.SwingProbability(false, 0.05, 0.2, up, C,
            curveballAdjustmentLv: BatterCurveballAdjustment.EffectLv(up, t, C.AbilityEffect));
        var baseline = BatterDecision.SwingProbability(false, 0.05, 0.2, up, C);
        Assert.True(P(PitchType.Fork) < baseline);
        Assert.True(P(PitchType.Slider) > baseline);
        Assert.Equal(baseline, P(PitchType.Fastball));
    }
}
