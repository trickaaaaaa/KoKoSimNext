using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// 始めるときの強さ（体験版だけ選べる・issue #2288）。弱小は今までどおり（上書きしない）、中堅・強豪は
/// 新設校の1年生10人の才能中心と開始名声を上げる。才能中心は「選手層を除いた5指標の総合」で校正する。
/// </summary>
public sealed class StartStrengthTests
{
    private static readonly StartStrengthCoefficients C = new();
    private static readonly RosterCoefficients Roster = new();
    private static readonly TeamStrengthCoefficients Team = new();

    /// <summary>新設校の初年度（Unity の RosterService.Build と同じ: 1年生だけ・人数固定10）。</summary>
    private const int NewSchoolIntake = 10;

    private const int Seeds = 200;

    [Fact]
    public void Weak_OverridesNothing()
    {
        // 弱小＝製品版と同じ開始。才能中心も名声も上書きしない（呼び手が今までどおりの既定を使う）。
        Assert.Null(StartStrengths.TalentCenter(StartStrength.Weak, C));
        Assert.Null(StartStrengths.Fame(StartStrength.Weak, C));
    }

    [Fact]
    public void Levels_AreOrdered()
    {
        var mid = StartStrengths.TalentCenter(StartStrength.Middle, C)!.Value;
        var strong = StartStrengths.TalentCenter(StartStrength.Strong, C)!.Value;
        Assert.True(Roster.TalentCenterDefault < mid && mid < strong);

        var midFame = StartStrengths.Fame(StartStrength.Middle, C)!.Value;
        var strongFame = StartStrengths.Fame(StartStrength.Strong, C)!.Value;
        Assert.True(0 < midFame && midFame < strongFame && strongFame <= 100);
    }

    [Fact]
    public void Fame_SitsInTheChosenBand()
    {
        // 開始名声は強さ相応＝中堅は D 帯、強豪は C 帯。
        Assert.Equal(Tier.D, Tiers.FromStrength(StartStrengths.Fame(StartStrength.Middle, C)!.Value));
        Assert.Equal(Tier.C, Tiers.FromStrength(StartStrengths.Fame(StartStrength.Strong, C)!.Value));
    }

    [Fact]
    public void OverallWithoutDepth_IgnoresDepth()
    {
        var a = new TeamStrength(50, 60, 55, 45, 0, 50, 0);
        var b = a with { Depth = 90 };
        Assert.Equal(TeamStrengthProfile.OverallWithoutDepth(a, Team), TeamStrengthProfile.OverallWithoutDepth(b, Team), 9);
    }

    [Fact]
    public void OverallWithoutDepth_MatchesSixFactorOverall_WhenDepthEqualsTheRest()
    {
        // 6指標がすべて同じ値なら、選手層を外しても総合は変わらない（同じ較正を通している）。
        var s = new TeamStrength(55, 55, 55, 55, 55, 55, 0);
        var expected = Math.Clamp(55 * Team.OverallScale + Team.OverallOffset, 0, 100);
        Assert.Equal(expected, TeamStrengthProfile.OverallWithoutDepth(s, Team), 9);
    }

    [Fact]
    public void Middle_StartsAtD_WithoutDepth()
    {
        var (fives, _) = Measure(StartStrength.Middle);
        var inD = fives.Count(x => Tiers.FromDisplayed(x) == Tier.D) / (double)fives.Count;
        Assert.True(inD >= 0.90, $"中堅の開始（選手層抜き）が D に入る割合 {inD:P0}（平均 {fives.Average():F1}）");
        var mean = fives.Average();
        Assert.InRange(mean, 52.0, 57.0);
    }

    [Fact]
    public void Strong_StartsAtUpperC_WithoutDepth()
    {
        var (fives, _) = Measure(StartStrength.Strong);
        var inC = fives.Count(x => Tiers.FromDisplayed(x) == Tier.C) / (double)fives.Count;
        Assert.True(inC >= 0.90, $"強豪の開始（選手層抜き）が C に入る割合 {inC:P0}（平均 {fives.Average():F1}）");
        // B 寄りの C＝平均は C の上半分（65〜69）。
        Assert.InRange(fives.Average(), 64.5, 69.0);
    }

    [Fact]
    public void ShownOverall_StaysBelowTheChosenBand_AtStart()
    {
        // 画面の総合（選手層込み）は選んだ段より低く出る（オーナー了承済み）。逆転していないこと＝
        // 選手層抜きの総合を上回らないことだけを見張る（上回るなら校正の前提が崩れている）。
        foreach (var level in new[] { StartStrength.Middle, StartStrength.Strong })
        {
            var (fives, sixes) = Measure(level);
            Assert.True(sixes.Average() < fives.Average(),
                $"{level}: 画面の総合 {sixes.Average():F1} が選手層抜き {fives.Average():F1} 以上");
        }
    }

    [Fact]
    public void SameSeed_DifferentLevels_KeepTheSameHeadcount()
    {
        // 段で変わるのは才能中心だけ＝人数・乱数の流れの形は変わらない（新設校は10人固定）。
        foreach (var level in new[] { StartStrength.Weak, StartStrength.Middle, StartStrength.Strong })
        {
            var list = Build(level, 42UL);
            Assert.Equal(NewSchoolIntake, list.Count);
        }
    }

    private static List<DevelopingPlayer> Build(StartStrength level, ulong seed)
    {
        var rng = new Xoshiro256Random(seed);
        var list = ProspectGenerator.Intake(1, Roster, rng,
            talentCenter: StartStrengths.TalentCenter(level, C), fixedCount: NewSchoolIntake).ToList();
        foreach (var p in list) p.Grade = 1;
        return list;
    }

    private static (List<double> Fives, List<double> Sixes) Measure(StartStrength level)
    {
        var fives = new double[Seeds];
        var sixes = new double[Seeds];
        System.Threading.Tasks.Parallel.For(0, Seeds, i =>
        {
            var list = Build(level, 0x2288_0000UL + (ulong)i);
            var s = TeamStrengthProfile.Compute(list, Team);
            fives[i] = TeamStrengthProfile.OverallWithoutDepth(s, Team);
            sixes[i] = s.Overall;
        });
        return (fives.ToList(), sixes.ToList());
    }
}
