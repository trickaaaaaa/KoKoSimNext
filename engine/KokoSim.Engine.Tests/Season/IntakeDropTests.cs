using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// 入学時の下げ（issue #865・<see cref="RosterCoefficients.IntakeDrop"/>）。練習で伸びる能力だけを下げ、
/// お任せで伸びない能力は下げない（下げると卒業まで戻らず、定常のチーム総合だけが落ちる）。
/// </summary>
public sealed class IntakeDropTests
{
    private static readonly RosterCoefficients C = new();

    private static readonly AbilityKind[] NotGrownByDefault =
    {
        AbilityKind.Baserunning, AbilityKind.Bunt,
        AbilityKind.Velocity, AbilityKind.PitchRank, AbilityKind.Stuff,
    };

    private static readonly AbilityKind[] GrownByDefault =
    {
        AbilityKind.Contact, AbilityKind.Power, AbilityKind.Discipline,
        AbilityKind.Fielding, AbilityKind.Catching, AbilityKind.Control,
        AbilityKind.ThrowAccuracy, // 遠投の副効果（issue #1167）
        AbilityKind.Steal, // 走塁練習の副効果（issue #1168）
    };

    // 下げの対象の集合には入るが、身体系（名声中心から作る）なので生成では下げない能力（下の Drop テストが Speed・肩で固定）。
    private static readonly AbilityKind[] PhysicalInSetButNotLowered =
    {
        AbilityKind.Speed, AbilityKind.ArmStrength, AbilityKind.Stamina,
    };

    [Fact]
    public void DefaultPlan_GrowsExactlyTheExpectedAbilities()
    {
        var grown = TrainingPresets.IntakeDropAbilities();
        Assert.All(GrownByDefault, k => Assert.Contains(k, grown));
        Assert.All(NotGrownByDefault, k => Assert.DoesNotContain(k, grown));
        // どの一覧にも無い能力が紛れていない・一覧の能力が欠けていない＝集合として一致する（スタミナ・走力・肩は身体系の一覧）。
        Assert.True(new HashSet<AbilityKind>(GrownByDefault.Concat(PhysicalInSetButNotLowered)).SetEquals(grown),
            $"伸びる能力: {string.Join(",", grown.OrderBy(k => k))}");
    }

    // issue #2085: お任せには球速練習・変化球練習が少し入る（最速・キレ・球威も少し伸びる）が、伸びが下げ幅に届かないので
    // 入学時の下げの対象（土台で伸びる能力）には入れない。
    [Fact]
    public void DefaultPlan_GrowsPitchingALittle_ButIntakeDropKeepsToTheBase()
    {
        var grown = TrainingPresets.AbilitiesGrownBy(TrainingPlan.Default.Preset);
        Assert.Contains(AbilityKind.Velocity, grown);
        Assert.Contains(AbilityKind.PitchRank, grown);
        Assert.Contains(AbilityKind.Stuff, grown);
        var drop = TrainingPresets.IntakeDropAbilities();
        Assert.All(drop, k => Assert.Contains(k, grown));   // 土台はお任せの一部
    }

    [Fact]
    public void DropFor_IsFullAtDefault_ZeroAtFameCeiling_LinearBetween()
    {
        // issue #1031: 名声→talentCenter写像を再校正した後も、下げ幅の物差し（下端Default・上端Cap）は
        // そのまま＝参照先を FameTalentCenterSpan（写像の頭打ち幅）から FameTalentCenterCap（上端そのもの）へ。
        var mid = (C.TalentCenterDefault + C.FameTalentCenterCap) / 2;
        Assert.Equal(C.IntakeDrop, C.IntakeDropFor(C.TalentCenterDefault), 9);
        Assert.Equal(C.IntakeDrop, C.IntakeDropFor(C.TalentCenterDefault - 5), 9);
        Assert.Equal(0.0, C.IntakeDropFor(C.FameTalentCenterCap), 9);
        Assert.Equal(0.0, C.IntakeDropFor(C.FameTalentCenterCap + 10), 9);
        Assert.Equal(C.IntakeDrop / 2, C.IntakeDropFor(mid), 9);
    }

    [Fact]
    public void Drop_LowersOnlyAbilitiesTheDefaultPlanGrows()
    {
        var noDrop = C with { IntakeDrop = 0.0 };
        var with = Enumerable.Range(0, 200)
            .SelectMany(s => ProspectGenerator.Intake(1, C, new Xoshiro256Random((ulong)(86500 + s)))).ToList();
        var without = Enumerable.Range(0, 200)
            .SelectMany(s => ProspectGenerator.Intake(1, noDrop, new Xoshiro256Random((ulong)(86500 + s)))).ToList();
        Assert.Equal(without.Count, with.Count);   // 乱数消費列は不変（人数・氏名が揃う）
        Assert.Equal(without.Select(p => p.Name), with.Select(p => p.Name));

        foreach (var k in NotGrownByDefault)
        {
            var diff = with.Zip(without, (a, b) => a.Level(k) - b.Level(k)).Average();
            // 下げない。差は総合力の下限クランプ（TalentMin）と丸めの分だけ（実測 最大+0.36）。
            Assert.True(diff > -0.5 && diff < 0.5, $"{k} が動いた（平均差 {diff:F2}）");
        }
        foreach (var k in GrownByDefault)
        {
            var diff = with.Zip(without, (a, b) => a.Level(k) - b.Level(k)).Average();
            Assert.True(diff < -5.0, $"{k} が下がっていない（平均差 {diff:F2}）");
        }
        // 身体系（名声中心から作る）は下げの対象外。
        foreach (var k in new[] { AbilityKind.Speed, AbilityKind.ArmStrength })
            Assert.Equal(without.Select(p => p.Level(k)), with.Select(p => p.Level(k)));
    }
}
