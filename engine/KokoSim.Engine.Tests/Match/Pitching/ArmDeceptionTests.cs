using System;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Pitching;

/// <summary>
/// 腕の振り（隠し能力・issue #2062・設計書25 §4.7）: 変化球のときだけ、ボール球スイングと空振りを上げる。
/// 平均の投手・ストレートでは0（従来と1ビットも変わらない）・効きの入口を通す・新しい乱数を引かないことを確かめる。
/// </summary>
public sealed class ArmDeceptionTests
{
    private static readonly BattingCoefficients C = new();
    private static readonly PitchingCoefficients P = new();
    private static readonly BatterAttributes Batter = new() { Contact = 50, Discipline = 50 };
    private static PitchTrajectoryFeatures Feat(double breakM) => new(breakM, 0.0, 0.42);

    private static PitchPlan Plan(PitchType type, double armLv) => new()
    {
        Type = type, AimX = 0, AimY = 0.6, VelocityKmh = 125, Stuff = 0.5, ControlLevel = 60, ArmDeceptionLv = armLv,
    };

    private static PitcherAttributes Pitcher(double? displayLv)
    {
        var p = new PitcherAttributes
        {
            MaxVelocityKmh = 140,
            Repertoire = new[]
            {
                PitchSlot.FastballOf(50),
                new PitchSlot { Type = PitchType.Slider, Power = 50, Sharpness = 50 },
                new PitchSlot { Type = PitchType.Fork, Power = 50, Sharpness = 50 },
            },
        };
        return displayLv is { } lv ? p with { Hidden = HiddenTraits.Empty.With(HiddenTraitCatalog.PitcherArmDeception.Id, lv) } : p;
    }

    [Fact]
    public void Definition_IsTheCatalogRow_ForPitchers_InLevels()
    {
        var d = ArmDeception.Definition;
        Assert.Same(HiddenTraitCatalog.Find(HiddenTraitCatalog.PitcherArmDeception.Id), d);
        Assert.Equal(HiddenTraitKind.Level, d.Kind);
        Assert.Equal(HiddenTraitRole.Pitcher, d.Role);
        Assert.Equal(AbilityEntry.Pitching, d.Entry);
        Assert.Equal(0x2062UL, d.StreamSalt);
        Assert.Equal(AbilityScale.AverageDisplay, d.Neutral);
    }

    [Fact]
    public void AppliesTo_BreakingBallsOnly_SameAsTheG16Split()
    {
        foreach (PitchType t in Enum.GetValues(typeof(PitchType)))
        {
            Assert.Equal(PitchSlot.IsBreaking(t), ArmDeception.AppliesTo(t));
            Assert.Equal(t != PitchType.Fastball, ArmDeception.AppliesTo(t));
        }
    }

    [Fact]
    public void EffectLv_IsZeroAtAverage_AndForFastballs_AndGoesThroughTheEntry()
    {
        var e = C.AbilityEffect;
        Assert.Equal(0.0, ArmDeception.EffectLv(Pitcher(null), PitchType.Slider, e));                       // 持っていない＝平均
        Assert.Equal(0.0, ArmDeception.EffectLv(Pitcher(AbilityScale.AverageDisplay), PitchType.Slider, e));
        Assert.Equal(0.0, ArmDeception.EffectLv(Pitcher(80), PitchType.Fastball, e));                       // ストレートは0
        Assert.Equal(0.0, ArmDeception.EffectLv(Pitcher(20), PitchType.Fastball, e));
        // 効きの入口（不変条件#1）: effect(Lv) − effect(平均)。表示の 20／80（物差しの Delta を引いた値）は実効 35／65＝±15。
        var high = ArmDeception.EffectLv(Pitcher(AbilityCatalog.Disp(80)), PitchType.Fork, e);
        var low = ArmDeception.EffectLv(Pitcher(AbilityCatalog.Disp(20)), PitchType.Fork, e);
        Assert.Equal(e.Pitching(AbilityCatalog.Disp(80)) - e.Pitching(AbilityScale.AverageDisplay), high);
        Assert.Equal(15.0, high);
        Assert.Equal(-15.0, low);
        // 効きが恒等（1.0・Delta 0）なら表示の差そのまま。
        Assert.Equal(30.0, ArmDeception.EffectLv(Pitcher(AbilityScale.AverageDisplay + 30), PitchType.Curve,
            AbilityEffectCoefficients.Identity));
    }

    [Fact]
    public void Whiff_RisesWithArmDeception_ByTheCoefficient_InLogit()
    {
        var zero = ContactModel.WhiffProbability(Batter, Plan(PitchType.Slider, 0), Feat(0.2), true, C);
        var up = ContactModel.WhiffProbability(Batter, Plan(PitchType.Slider, 15), Feat(0.2), true, C);
        var down = ContactModel.WhiffProbability(Batter, Plan(PitchType.Slider, -15), Feat(0.2), true, C);
        Assert.True(up > zero && zero > down, $"空振り {down:F3} < {zero:F3} < {up:F3} になっていない");
        Assert.Equal(C.ArmDeceptionWhiffPerLevel * 15, Logit(up) - Logit(zero), 9);
        // 既定の PitchPlan（ArmDeceptionLv 未設定）は0と1ビットも変わらない。
        var plain = new PitchPlan { Type = PitchType.Slider, AimX = 0, AimY = 0.6, VelocityKmh = 125, Stuff = 0.5, ControlLevel = 60 };
        Assert.Equal(zero, ContactModel.WhiffProbability(Batter, plain, Feat(0.2), true, C));
    }

    [Fact]
    public void Chase_RisesWithArmDeception_ButZoneSwingIsUnaffected()
    {
        var zero = BatterDecision.SwingProbability(false, 0.05, 0.2, Batter, C, armDeceptionLv: 0);
        var up = BatterDecision.SwingProbability(false, 0.05, 0.2, Batter, C, armDeceptionLv: 15);
        var down = BatterDecision.SwingProbability(false, 0.05, 0.2, Batter, C, armDeceptionLv: -15);
        Assert.Equal(C.ArmDeceptionChasePerLevel * 15, up - zero, 12);
        Assert.Equal(C.ArmDeceptionChasePerLevel * 15, zero - down, 12);
        Assert.Equal(zero, BatterDecision.SwingProbability(false, 0.05, 0.2, Batter, C));   // 既定引数＝0
        // ゾーン内のスイングは変えない（見極めの遅れはボール球を振るほうにだけ出す）。
        for (var strikes = 0; strikes <= 2; strikes++)
            Assert.Equal(
                BatterDecision.SwingProbability(true, 0, 0.2, Batter, C, strikes: strikes, armDeceptionLv: 0),
                BatterDecision.SwingProbability(true, 0, 0.2, Batter, C, strikes: strikes, armDeceptionLv: 15), 12);
    }

    [Fact]
    public void PitchSelection_PutsItOnBreakingBallsOnly_WithoutDrawingNewRandoms()
    {
        var zone = new StrikeZone();
        var plain = Pitcher(null);
        var deceptive = Pitcher(AbilityCatalog.Disp(80));
        var sawBreaking = false;
        var sawFastball = false;
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var ra = new Xoshiro256Random(seed);
            var rb = new Xoshiro256Random(seed);
            var a = PitchSelection.Select(plain, zone, C, P, ra);
            var b = PitchSelection.Select(deceptive, zone, C, P, rb);
            // 腕の振り以外は1ビットも同じ・乱数の消費も同じ（新しい乱数を引かない）。
            Assert.Equal(a with { ArmDeceptionLv = b.ArmDeceptionLv }, b);
            Assert.Equal(ra.NextDouble(), rb.NextDouble());
            Assert.Equal(0.0, a.ArmDeceptionLv);
            if (b.Type == PitchType.Fastball) { sawFastball = true; Assert.Equal(0.0, b.ArmDeceptionLv); }
            else { sawBreaking = true; Assert.Equal(15.0, b.ArmDeceptionLv); }
        }
        Assert.True(sawBreaking && sawFastball);
    }

    private static double Logit(double p) => Math.Log(p / (1 - p));
}
