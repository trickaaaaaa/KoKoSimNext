using System;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Pitching;

/// <summary>
/// 左右の得意・苦手（投手・隠し能力・issue #2073・設計書25 §4.7）: 打者の打席側（スイッチは解決済みの側）が投手の投げ手と同じ球だけ、
/// 空振りの対数オッズに 係数×実効Lvのずれ を足す。反対側の打者・平均の投手は0（従来と1ビットも変わらない）・効きの入口を通す・
/// 新しい乱数を引かない・横手の見慣れなさとは足し算（同じ「同じ側」の判定）であることを確かめる。
/// </summary>
public sealed class PitcherPlatoonTests
{
    private static readonly BattingCoefficients C = new();
    private static readonly BatterAttributes Batter = new() { Contact = 50, Discipline = 50 };
    private static PitchTrajectoryFeatures Feat => new(0.2, 0.0, 0.42);

    private static PitchPlan Plan() => new()
    {
        Type = PitchType.Slider, AimX = 0, AimY = 0.6, VelocityKmh = 125, Stuff = 0.5, ControlLevel = 60,
    };

    private static PitcherAttributes Pitcher(double? displayLv)
    {
        var p = new PitcherAttributes { MaxVelocityKmh = 140, Repertoire = new[] { PitchSlot.FastballOf(50) } };
        return displayLv is { } lv ? p with { Hidden = HiddenTraits.Empty.With(HiddenTraitCatalog.PitcherPlatoon.Id, lv) } : p;
    }

    [Fact]
    public void Definition_IsTheCatalogRow_ForPitchers_InLevels_WithItsOwnStream()
    {
        var d = PitcherPlatoon.Definition;
        Assert.Same(HiddenTraitCatalog.Find("pitcher_platoon"), d);
        Assert.Equal(HiddenTraitKind.Level, d.Kind);
        Assert.Equal(HiddenTraitRole.Pitcher, d.Role);
        Assert.Equal(AbilityEntry.Pitching, d.Entry);
        Assert.Equal(0x2073UL, d.StreamSalt);
        Assert.Equal(AbilityScale.AverageDisplay, d.Neutral);
        Assert.Null(d.Growth);       // 生まれつき（伸びない）
        Assert.Null(d.Experience);
        // σ は腕の振り（#2062）と揃えた・打ち切りは2σ。
        var c = KokoSim.Engine.Season.RosterCoefficients.Default;
        Assert.Equal(13.0, d.Sigma(c), 9);
        Assert.Equal(c.PitcherArmDeceptionSigmaLv, d.Sigma(c), 9);
        Assert.Equal(26.0, d.Clip(c), 9);
        // 係数は腕の振りと同じ桁（2026-12-09 オーナー決定 0.03/Lv）。
        Assert.Equal(0.030, C.PitcherPlatoonWhiffPerLevel, 12);
    }

    [Theory]
    [InlineData(Handedness.Right, Handedness.Right, true)]
    [InlineData(Handedness.Left, Handedness.Left, true)]
    [InlineData(Handedness.Left, Handedness.Right, false)]
    [InlineData(Handedness.Right, Handedness.Left, false)]
    [InlineData(Handedness.Switch, Handedness.Right, false)]   // スイッチは投手の逆の打席＝常に反対側
    [InlineData(Handedness.Switch, Handedness.Left, false)]
    public void EffectLv_IsNonZeroOnlyAgainstASameSideBatter(Handedness bats, Handedness throws, bool sameSide)
    {
        var lv = PitcherPlatoon.EffectLv(Pitcher(AbilityCatalog.Disp(80)), bats, throws, C.AbilityEffect);
        Assert.Equal(sameSide ? 15.0 : 0.0, lv);
        Assert.Equal(SameSidePitcher.IsSameSide(bats, throws), sameSide);
    }

    [Fact]
    public void EffectLv_IsZeroAtAverage_AndGoesThroughTheEntry()
    {
        var e = C.AbilityEffect;
        Assert.Equal(0.0, PitcherPlatoon.EffectLv(Pitcher(null), Handedness.Right, Handedness.Right, e));   // 持っていない＝平均
        Assert.Equal(0.0, PitcherPlatoon.EffectLv(Pitcher(AbilityScale.AverageDisplay), Handedness.Right, Handedness.Right, e));
        // 効きの入口（不変条件#1）: effect(Lv) − effect(平均)。台帳の 20／80（表示へ −Δ）は実効 ±15。
        var high = PitcherPlatoon.EffectLv(Pitcher(AbilityCatalog.Disp(80)), Handedness.Left, Handedness.Left, e);
        var low = PitcherPlatoon.EffectLv(Pitcher(AbilityCatalog.Disp(20)), Handedness.Left, Handedness.Left, e);
        Assert.Equal(e.Pitching(AbilityCatalog.Disp(80)) - e.Pitching(AbilityScale.AverageDisplay), high);
        Assert.Equal(15.0, high);
        Assert.Equal(-15.0, low);
        // 効きが恒等なら表示の差そのまま。
        Assert.Equal(30.0, PitcherPlatoon.EffectLv(Pitcher(AbilityScale.AverageDisplay + 30), Handedness.Right, Handedness.Right,
            AbilityEffectCoefficients.Identity));
    }

    [Fact]
    public void Whiff_RisesByTheCoefficient_InLogit_AndZeroIsBitIdentical()
    {
        var zero = ContactModel.WhiffProbability(Batter, Plan(), Feat, true, C);
        var up = ContactModel.WhiffProbability(Batter, Plan(), Feat, true, C, pitcherPlatoonLv: 15);
        var down = ContactModel.WhiffProbability(Batter, Plan(), Feat, true, C, pitcherPlatoonLv: -15);
        Assert.True(up > zero && zero > down, $"空振り {down:F3} < {zero:F3} < {up:F3} になっていない");
        Assert.Equal(C.PitcherPlatoonWhiffPerLevel * 15, Logit(up) - Logit(zero), 9);
        Assert.Equal(zero, ContactModel.WhiffProbability(Batter, Plan(), Feat, true, C, pitcherPlatoonLv: 0.0));
    }

    [Fact]
    public void Whiff_AddsToTheSidearmBonus_InLogit()
    {
        // 横手の見慣れなさ（投法で決まる平均の上乗せ）と足し算＝どちらかがもう片方を打ち消したり掛け合わさったりしない。
        var none = ContactModel.WhiffProbability(Batter, Plan(), Feat, true, C);
        var sidearm = ContactModel.WhiffProbability(Batter, Plan(), Feat, true, C, sidearmUnfamiliarity: 1.0);
        var both = ContactModel.WhiffProbability(Batter, Plan(), Feat, true, C, sidearmUnfamiliarity: 1.0, pitcherPlatoonLv: 15);
        Assert.Equal(C.SidearmSameSideWhiffBonus, Logit(sidearm) - Logit(none), 9);
        Assert.Equal(C.SidearmSameSideWhiffBonus + C.PitcherPlatoonWhiffPerLevel * 15, Logit(both) - Logit(none), 9);
    }

    [Fact]
    public void Resolve_DrawsNoNewRandoms_AndOnlyTheWhiffMoves()
    {
        // 同じ乱数列で値0と値15を解く。値があっても乱数の消費は同じ（空振りの閾値だけが動く）。
        int sawDifferent = 0, sameKind = 0, sameKindWithBall = 0;
        for (ulong seed = 1; seed <= 300; seed++)
        {
            var r0 = new Xoshiro256Random(seed);
            var r1 = new Xoshiro256Random(seed);
            var (o0, b0) = ContactModel.Resolve(Batter, Plan(), Feat, true, C, r0, pitcherPlatoonLv: 0.0);
            var (o1, b1) = ContactModel.Resolve(Batter, Plan(), Feat, true, C, r1, pitcherPlatoonLv: 15);
            if (o1 != o0)
            {
                sawDifferent++;
                Assert.Equal(ContactOutcome.Whiff, o1);   // 高い投手は空振りが増える向きにだけ変わる
                continue;
            }
            sameKind++;
            Assert.Equal(b0, b1);                          // 打球の質には足さない
            Assert.Equal(r0.NextDouble(), r1.NextDouble()); // 乱数の消費本数が同じ
            if (o0 != ContactOutcome.Whiff) sameKindWithBall++;
        }
        Assert.True(sawDifferent >= 1, "値15で結果が変わった回が無い");
        Assert.True(sameKind >= 100, $"結果の種類が同じだった回が少ない（{sameKind}/300）");
        Assert.True(sameKindWithBall >= 50, $"打球が出た回で比べられていない（{sameKindWithBall}回）");
    }

    private static double Logit(double p) => Math.Log(p / (1 - p));
}
