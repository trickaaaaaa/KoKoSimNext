using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// 投法（サイドスロー）の生成（設計書02 §2.2・issue #1974）。入部時に専用Forkで決まり固定・主RNG非消費・
/// 投手らしさ(wRole)で確率が薄まること・横手の最高球速が下がることを検証する（issue #1974 完了条件）。
/// </summary>
public sealed class ThrowingStyleGenerationTests
{
    private static readonly RosterCoefficients C = new();

    private static List<DevelopingPlayer> Cohort(RosterCoefficients c, double talentCenter, int seeds = 250)
    {
        var all = new List<DevelopingPlayer>();
        for (var s = 0; s < seeds; s++)
            all.AddRange(ProspectGenerator.Intake(1, c, new Xoshiro256Random((ulong)(2000 + s)), talentCenter: talentCenter));
        return all;
    }

    [Fact]
    public void ThrowingStyle_IsDeterministic_SameSeedSameAssignment()
    {
        var a = ProspectGenerator.Intake(1, C, new Xoshiro256Random(7));
        var b = ProspectGenerator.Intake(1, C, new Xoshiro256Random(7));
        Assert.Equal(a.Count, b.Count);
        for (var i = 0; i < a.Count; i++)
            Assert.Equal(a[i].ThrowingStyle, b[i].ThrowingStyle);
    }

    [Fact]
    public void ThrowingStyle_DefaultsToOverhand_WhenShareIsZero()
    {
        var c = C with { SidearmShare = 0.0 };
        var pop = Cohort(c, C.TalentCenterDefault);
        Assert.All(pop, p => Assert.Equal(ThrowingStyle.Overhand, p.ThrowingStyle));
    }

    [Fact]
    public void ThrowingStyle_HigherShare_ProducesMoreSidearm()
    {
        var low = Cohort(C with { SidearmShare = 0.05 }, C.TalentCenterDefault);
        var high = Cohort(C with { SidearmShare = 0.60 }, C.TalentCenterDefault);

        var lowCount = low.Count(p => p.ThrowingStyle == ThrowingStyle.Sidearm);
        var highCount = high.Count(p => p.ThrowingStyle == ThrowingStyle.Sidearm);
        Assert.True(highCount > lowCount,
            $"sidearm_share 0.60 の横手人数({highCount})は 0.05 の人数({lowCount})より多いはず");
    }

    [Fact]
    public void ThrowingStyle_IsRarer_AmongNonPitchers_ThanPitchers()
    {
        // wRole（投手らしさ）で確率を薄める＝明確な野手(LeansPitcher=false)はほぼ出ない。
        var pop = Cohort(C, C.TalentCenterDefault, seeds: 400);
        var pitchers = pop.Where(p => p.PitcherRoleLastLeansPitcher == true).ToList();
        var fielders = pop.Where(p => p.PitcherRoleLastLeansPitcher == false).ToList();
        Assert.NotEmpty(pitchers);
        Assert.NotEmpty(fielders);

        var pitcherRate = pitchers.Count(p => p.ThrowingStyle == ThrowingStyle.Sidearm) / (double)pitchers.Count;
        var fielderRate = fielders.Count(p => p.ThrowingStyle == ThrowingStyle.Sidearm) / (double)fielders.Count;
        Assert.True(pitcherRate > fielderRate,
            $"投手寄り({pitcherRate:P1})は野手寄り({fielderRate:P1})より横手率が高いはず");
    }

    [Fact]
    public void ThrowingStyle_DoesNotDisturb_OtherAbilityRolls()
    {
        // 専用Forkで抽選＝主RNG非消費（不変条件#2）。sidearm_share を変えても、球速以外の能力ロール列は
        // 1ビットも変わらない。横手に実際に当たらなかった選手（Overhand固定）は球速も不変。
        var seed = new Xoshiro256Random(123);
        var withSidearm = ProspectGenerator.Intake(1, C, seed, talentCenter: C.TalentCenterDefault);
        var seed2 = new Xoshiro256Random(123);
        var withoutSidearm = ProspectGenerator.Intake(1, C with { SidearmShare = 0.0 }, seed2, talentCenter: C.TalentCenterDefault);

        Assert.Equal(withSidearm.Count, withoutSidearm.Count);
        for (var i = 0; i < withSidearm.Count; i++)
        {
            var a = withSidearm[i];
            var b = withoutSidearm[i];
            Assert.Equal(a.Name, b.Name);
            Assert.Equal(a.Throws, b.Throws);
            Assert.Equal(a.Bats, b.Bats);
            foreach (var k in AbilityKinds.All)
            {
                if (k == AbilityKind.Velocity && a.ThrowingStyle == ThrowingStyle.Sidearm)
                {
                    // 横手ぶんだけ球速levelが下がる（下は専用テストで検証）。ここでは「下がる方向」だけ見る。
                    Assert.True(a.Level(k) <= b.Level(k));
                    continue;
                }
                Assert.Equal(a.Level(k), b.Level(k));
            }
        }
    }

    [Fact]
    public void Sidearm_HasLowerVelocityLevel_ThanOverhand_OnAverage()
    {
        var pop = Cohort(C, C.TalentCenterDefault, seeds: 400);
        var sidearm = pop.Where(p => p.ThrowingStyle == ThrowingStyle.Sidearm).ToList();
        var overhand = pop.Where(p => p.ThrowingStyle == ThrowingStyle.Overhand).ToList();
        Assert.NotEmpty(sidearm);
        Assert.NotEmpty(overhand);

        var sidearmMean = sidearm.Average(p => p.Level(AbilityKind.Velocity));
        var overhandMean = overhand.Average(p => p.Level(AbilityKind.Velocity));
        Assert.True(sidearmMean < overhandMean,
            $"横手の最高球速Level平均({sidearmMean:F1})は上手({overhandMean:F1})より低いはず");
    }

    [Fact]
    public void Clone_PreservesThrowingStyle()
    {
        var pop = Cohort(C, C.TalentCenterDefault, seeds: 20);
        var sidearm = pop.FirstOrDefault(p => p.ThrowingStyle == ThrowingStyle.Sidearm);
        Assert.NotNull(sidearm);
        var clone = sidearm!.Clone();
        Assert.Equal(ThrowingStyle.Sidearm, clone.ThrowingStyle);
    }
}
