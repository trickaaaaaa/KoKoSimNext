using System;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Batting;

/// <summary>
/// 変化球対応（隠し能力・issue #2048・設計書25 §4.7）: 変化球のときだけ、ボール球スイングと空振りを下げる。
/// 投手の「腕の振り」（#2062）と対＝同じ2経路に符号だけ逆で効く。平均の打者・ストレートでは0
/// （従来と1ビットも変わらない）・効きの入口を通す・新しい乱数を引かないことを確かめる。
/// </summary>
public sealed class BatterCurveballAdjustmentTests
{
    private static readonly BattingCoefficients C = new();
    private static PitchTrajectoryFeatures Feat(double breakM) => new(breakM, 0.0, 0.42);

    private static PitchPlan Plan(PitchType type) => new()
    {
        Type = type, AimX = 0, AimY = 0.6, VelocityKmh = 125, Stuff = 0.5, ControlLevel = 60,
    };

    private static BatterAttributes Batter(double? displayLv)
    {
        var b = new BatterAttributes { Contact = 50, Discipline = 50 };
        return displayLv is { } lv ? b with { Hidden = HiddenTraits.Empty.With(HiddenTraitCatalog.BatterCurveballAdjustment.Id, lv) } : b;
    }

    [Fact]
    public void Definition_IsTheCatalogRow_ForBatters_InLevels()
    {
        var d = BatterCurveballAdjustment.Definition;
        Assert.Same(HiddenTraitCatalog.Find(HiddenTraitCatalog.BatterCurveballAdjustment.Id), d);
        Assert.Equal(HiddenTraitKind.Level, d.Kind);
        Assert.Equal(HiddenTraitRole.Batter, d.Role);
        Assert.Equal(AbilityEntry.Batting, d.Entry);
        Assert.Equal(0x2048UL, d.StreamSalt);
        Assert.Equal(AbilityScale.AverageDisplay, d.Neutral);
    }

    [Fact]
    public void AppliesTo_BreakingBallsOnly_SameAsTheG16Split()
    {
        foreach (PitchType t in Enum.GetValues(typeof(PitchType)))
        {
            Assert.Equal(PitchSlot.IsBreaking(t), BatterCurveballAdjustment.AppliesTo(t));
            Assert.Equal(t != PitchType.Fastball, BatterCurveballAdjustment.AppliesTo(t));
        }
    }

    [Fact]
    public void EffectLv_IsZeroAtAverage_AndForFastballs_AndGoesThroughTheEntry()
    {
        var e = C.AbilityEffect;
        Assert.Equal(0.0, BatterCurveballAdjustment.EffectLv(Batter(null), PitchType.Slider, e));                       // 持っていない＝平均
        Assert.Equal(0.0, BatterCurveballAdjustment.EffectLv(Batter(AbilityScale.AverageDisplay), PitchType.Slider, e));
        Assert.Equal(0.0, BatterCurveballAdjustment.EffectLv(Batter(80), PitchType.Fastball, e));                       // ストレートは0
        Assert.Equal(0.0, BatterCurveballAdjustment.EffectLv(Batter(20), PitchType.Fastball, e));
        // 効きの入口（不変条件#1）: effect(Lv) − effect(平均)。表示の 20／80（物差しの Delta を引いた値）は実効 35／65＝±15。
        var high = BatterCurveballAdjustment.EffectLv(Batter(AbilityCatalog.Disp(80)), PitchType.Fork, e);
        var low = BatterCurveballAdjustment.EffectLv(Batter(AbilityCatalog.Disp(20)), PitchType.Fork, e);
        Assert.Equal(e.Batting(AbilityCatalog.Disp(80)) - e.Batting(AbilityScale.AverageDisplay), high);
        Assert.Equal(15.0, high);
        Assert.Equal(-15.0, low);
        // 効きが恒等（1.0・Delta 0）なら表示の差そのまま。
        Assert.Equal(30.0, BatterCurveballAdjustment.EffectLv(Batter(AbilityScale.AverageDisplay + 30), PitchType.Curve,
            AbilityEffectCoefficients.Identity));
    }

    [Fact]
    public void Whiff_FallsWithCurveballAdjustment_ByTheCoefficient_InLogit()
    {
        var zero = ContactModel.WhiffProbability(Batter(AbilityScale.AverageDisplay), Plan(PitchType.Slider), Feat(0.2), true, C);
        var up = ContactModel.WhiffProbability(Batter(AbilityCatalog.Disp(80)), Plan(PitchType.Slider), Feat(0.2), true, C);
        var down = ContactModel.WhiffProbability(Batter(AbilityCatalog.Disp(20)), Plan(PitchType.Slider), Feat(0.2), true, C);
        Assert.True(up < zero && zero < down, $"空振り {up:F3} < {zero:F3} < {down:F3} になっていない");
        Assert.Equal(C.BatterCurveballAdjustmentWhiffPerLevel * 15, Logit(zero) - Logit(up), 9);
        // ストレートは0＝持っていない打者と1ビットも変わらない。
        Assert.Equal(
            ContactModel.WhiffProbability(Batter(null), Plan(PitchType.Fastball), Feat(0.0), true, C),
            ContactModel.WhiffProbability(Batter(AbilityCatalog.Disp(80)), Plan(PitchType.Fastball), Feat(0.0), true, C));
    }

    [Fact]
    public void Chase_FallsWithCurveballAdjustment_ButZoneSwingIsUnaffected()
    {
        var batterZero = Batter(AbilityScale.AverageDisplay);
        var zero = BatterDecision.SwingProbability(false, 0.05, 0.2, batterZero, C, curveballAdjustmentLv: 0);
        var up = BatterDecision.SwingProbability(false, 0.05, 0.2, batterZero, C, curveballAdjustmentLv: 15);
        var down = BatterDecision.SwingProbability(false, 0.05, 0.2, batterZero, C, curveballAdjustmentLv: -15);
        Assert.Equal(C.BatterCurveballAdjustmentChasePerLevel * 15, zero - up, 12);
        Assert.Equal(C.BatterCurveballAdjustmentChasePerLevel * 15, down - zero, 12);
        Assert.Equal(zero, BatterDecision.SwingProbability(false, 0.05, 0.2, batterZero, C));   // 既定引数＝0
        // ゾーン内のスイングは変えない（変化球対応はボール球を振るほうにだけ出す）。
        for (var strikes = 0; strikes <= 2; strikes++)
            Assert.Equal(
                BatterDecision.SwingProbability(true, 0, 0.2, batterZero, C, strikes: strikes, curveballAdjustmentLv: 0),
                BatterDecision.SwingProbability(true, 0, 0.2, batterZero, C, strikes: strikes, curveballAdjustmentLv: 15), 12);
    }

    private static double Logit(double p) => Math.Log(p / (1 - p));
}
