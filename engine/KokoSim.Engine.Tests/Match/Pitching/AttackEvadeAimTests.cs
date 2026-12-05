using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Pitching;

/// <summary>
/// 攻め・かわし（隠し能力・issue #2061・設計書25 §4.7）: 狙いの中心をゾーンの真ん中寄り（攻め）／四隅寄り（かわし）へずらす。
/// 平均の Lv で今と1ビットも同じ・乱数を引かない・広さ（制球）は変えない・効きの入口を通す、を見張る。
/// </summary>
public sealed class AttackEvadeAimTests
{
    private static readonly StrikeZone Zone = new();
    private static readonly BattingCoefficients Bat = new();
    private static readonly PitchingCoefficients Pit = new();
    private const int Draws = 4000;

    private static PitcherAttributes Pitcher(double? attackLv, int control = 50) => new()
    {
        MaxVelocityKmh = 140.0,
        Control = control,
        Hidden = attackLv is { } lv ? HiddenTraits.Empty.With(HiddenTraitCatalog.PitcherAttack.Id, lv) : HiddenTraits.Empty,
    };

    private static List<PitchPlan> Plans(PitcherAttributes p, ulong seed, BattingCoefficients? bat = null)
    {
        var rng = new Xoshiro256Random(seed);
        return Enumerable.Range(0, Draws).Select(_ => PitchSelection.Select(p, Zone, bat ?? Bat, Pit, rng)).ToList();
    }

    [Fact]
    public void AverageLevel_IsBitIdentical_ToNotHavingTheTrait_AndDrawsNoRandom()
    {
        var none = new Xoshiro256Random(5);
        var avg = new Xoshiro256Random(5);
        var evade = new Xoshiro256Random(5);
        for (var i = 0; i < 500; i++)
        {
            var a = PitchSelection.Select(Pitcher(null), Zone, Bat, Pit, none);
            var b = PitchSelection.Select(Pitcher(AbilityScale.AverageDisplay), Zone, Bat, Pit, avg);
            Assert.Equal(a, b);
            Assert.Equal(0.0, b.AimAttackShiftSigma);
            PitchSelection.Select(Pitcher(10), Zone, Bat, Pit, evade);
        }
        // 乱数の消費が同じ（ずらしは乱数を引かない）。
        var next = none.NextDouble();
        Assert.Equal(next, avg.NextDouble());
        Assert.Equal(next, evade.NextDouble());
    }

    [Fact]
    public void Shift_GoesThroughThePitchingEffect_AndIsZeroAtTheAverage()
    {
        Assert.Equal(0.0, PitchSelection.AttackAimShiftSigma(Pitcher(null), Bat));
        Assert.Equal(0.0, PitchSelection.AttackAimShiftSigma(Pitcher(AbilityScale.AverageDisplay), Bat));
        // 攻め（高い）は負＝真ん中へ・かわし（低い）は正＝四隅へ。大きさは効きの入口を通した Lv の差に比例する。
        var attack = PitchSelection.AttackAimShiftSigma(Pitcher(73), Bat);
        var evade = PitchSelection.AttackAimShiftSigma(Pitcher(13), Bat);
        var e = Bat.AbilityEffect;
        Assert.Equal(-Bat.AimAttackShiftSigmaPerPoint * (e.Pitching(73) - e.Pitching(AbilityScale.AverageDisplay)), attack, 12);
        Assert.Equal(-Bat.AimAttackShiftSigmaPerPoint * (e.Pitching(13) - e.Pitching(AbilityScale.AverageDisplay)), evade, 12);
        Assert.True(attack < 0.0 && evade > 0.0);
        // 効きを寝かせない（恒等）と大きくなる＝入口を通っている。
        var identity = Bat with { AbilityEffect = AbilityEffectCoefficients.Identity };
        Assert.True(PitchSelection.AttackAimShiftSigma(Pitcher(73 + AbilityScale.Delta), identity) < attack);
        // 係数0なら誰でも0。
        Assert.Equal(0.0, PitchSelection.AttackAimShiftSigma(Pitcher(99), Bat with { AimAttackShiftSigmaPerPoint = 0.0 }));
    }

    [Fact]
    public void Evade_MovesEveryAimOutwardByTheShift_KeepingTheSpread()
    {
        // 同じ乱数で、かわしの狙いは各軸ちょうど shift×σ だけ外（その球の象限の隅の向き）へ動く。広さ（|ずれ|の散らばり）は同じ。
        var avg = Plans(Pitcher(null), 7);
        var evade = Plans(Pitcher(13), 7);
        var shift = evade[0].AimAttackShiftSigma;
        Assert.True(shift > 0.0);
        for (var i = 0; i < Draws; i++)
        {
            Assert.Equal(Math.Abs(avg[i].AimX) + shift * Bat.AimSigmaXMeters, Math.Abs(evade[i].AimX), 12);
            Assert.Equal(Math.Abs(avg[i].AimY - Zone.CenterY) + shift * Bat.AimSigmaYMeters, Math.Abs(evade[i].AimY - Zone.CenterY), 12);
            Assert.Equal(Math.Sign(avg[i].AimX), Math.Sign(evade[i].AimX));
        }
        Assert.Equal(Sd(avg.Select(p => Math.Abs(p.AimX))), Sd(evade.Select(p => Math.Abs(p.AimX))), 9);
    }

    [Fact]
    public void Attack_PullsTheAimToTheMiddle_WithoutCrossingIt()
    {
        var avg = Plans(Pitcher(null), 8);
        var attack = Plans(Pitcher(73), 8);
        var shift = attack[0].AimAttackShiftSigma;
        Assert.True(shift < 0.0);
        for (var i = 0; i < Draws; i++)
        {
            var expected = Math.Max(0.0, Math.Abs(avg[i].AimX) + shift * Bat.AimSigmaXMeters);
            Assert.Equal(expected, Math.Abs(attack[i].AimX), 12);
            Assert.True(attack[i].AimX == 0.0 || Math.Sign(attack[i].AimX) == Math.Sign(avg[i].AimX));   // 反対側へ越えない
        }
    }

    [Fact]
    public void AttackAimsInsideTheZoneMoreOften_ThanEvade_AtTheSameControl()
    {
        // 主指標 Zone%／F-Strike% の向き（狙いの段階で）: 攻めほど狙いがゾーンに入る。制球が高くても低くても同じ向き。
        double InZone(IEnumerable<PitchPlan> ps) => ps.Average(p => Zone.Contains(p.AimX, p.AimY) ? 1.0 : 0.0);
        foreach (var control in new[] { 30, 50, 80 })
        {
            var evade = InZone(Plans(Pitcher(13, control), 9));
            var avg = InZone(Plans(Pitcher(null, control), 9));
            var attack = InZone(Plans(Pitcher(73, control), 9));
            Assert.True(evade < avg - 0.02, $"制球{control}: かわし {evade:F3} vs 平均 {avg:F3}");
            Assert.True(attack > avg + 0.02, $"制球{control}: 攻め {attack:F3} vs 平均 {avg:F3}");
        }
    }

    [Fact]
    public void CatalogRow_IsALevelTraitOfThePitcher_WithItsOwnStream()
    {
        var d = HiddenTraitCatalog.PitcherAttack;
        Assert.Same(d, HiddenTraitCatalog.Find("pitcher_attack"));
        Assert.Equal(HiddenTraitKind.Level, d.Kind);
        Assert.Equal(HiddenTraitRole.Pitcher, d.Role);
        Assert.Equal(AbilityEntry.Pitching, d.Entry);
        Assert.Equal(0x2061UL, d.StreamSalt);
        Assert.Equal(AbilityScale.AverageDisplay, d.Neutral);
    }

    private static double Sd(IEnumerable<double> xs)
    {
        var l = xs.ToList();
        var m = l.Average();
        return Math.Sqrt(l.Sum(x => (x - m) * (x - m)) / l.Count);
    }
}
