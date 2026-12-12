using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// 始めるときの強さ（体験版だけ選べる・issue #2288／#2298）。弱小は今までどおり（上書きしない）、中堅・強豪は
/// 新設校の1年生10人の才能中心と開始名声を上げる。才能中心は県の大きさ（県大会の出場校数）の3段で決まる
/// （1年目の春季県大会の実測で校正・値と表は data/coefficients.yaml の start_strength:）。
/// </summary>
public sealed class StartStrengthTests
{
    private static readonly StartStrengthCoefficients C = new();
    private static readonly RosterCoefficients Roster = new();
    private static readonly TeamStrengthCoefficients Team = new();

    /// <summary>新設校の初年度（Unity の RosterService.Build と同じ: 1年生だけ・人数固定10）。</summary>
    private const int NewSchoolIntake = 10;

    /// <summary>各段の代表の出場校数（滋賀57・岩手70台・神奈川200前後）。</summary>
    private static readonly int[] Sizes = { 57, 80, 200 };

    [Fact]
    public void Weak_OverridesNothing()
    {
        // 弱小＝製品版と同じ開始。才能中心も名声も上書きしない（呼び手が今までどおりの既定を使う）。
        foreach (var n in Sizes) Assert.Null(StartStrengths.TalentCenter(StartStrength.Weak, C, n));
        Assert.Null(StartStrengths.Fame(StartStrength.Weak, C));
    }

    [Theory]
    [InlineData(1, PrefectureSize.Small)]
    [InlineData(60, PrefectureSize.Small)]
    [InlineData(61, PrefectureSize.Medium)]
    [InlineData(119, PrefectureSize.Medium)]
    [InlineData(120, PrefectureSize.Large)]
    [InlineData(288, PrefectureSize.Large)]
    public void SizeOf_SplitsAtTheConfiguredSchoolCounts(int schools, PrefectureSize expected)
        => Assert.Equal(expected, StartStrengths.SizeOf(schools, C));

    [Fact]
    public void Levels_AreOrdered_InEverySize()
    {
        foreach (var n in Sizes)
        {
            var mid = StartStrengths.TalentCenter(StartStrength.Middle, C, n)!.Value;
            var strong = StartStrengths.TalentCenter(StartStrength.Strong, C, n)!.Value;
            Assert.True(Roster.TalentCenterDefault < mid && mid < strong, $"{n}校: 中堅 {mid} / 強豪 {strong}");
        }
        var midFame = StartStrengths.Fame(StartStrength.Middle, C)!.Value;
        var strongFame = StartStrengths.Fame(StartStrength.Strong, C)!.Value;
        Assert.True(0 < midFame && midFame < strongFame && strongFame <= 100);
    }

    [Fact]
    public void BiggerPrefectures_StartStronger_ButNeverAboveTheCap()
    {
        // 大きい県ほど8強・優勝に要る勝ち数が多い＝同じ立ち位置にするには強く始める（issue #2298）。
        // 1年生が規格外にならないよう、強豪の大きい県（92）を上限にする（オーナー決定）。
        foreach (var level in new[] { StartStrength.Middle, StartStrength.Strong })
        {
            var centers = Sizes.Select(n => StartStrengths.TalentCenter(level, C, n)!.Value).ToList();
            Assert.True(centers[0] <= centers[1] && centers[1] <= centers[2], $"{level}: {string.Join("/", centers)}");
            Assert.All(centers, x => Assert.True(x <= 92.0, $"{level}: 才能中心 {x} が上限 92 を超えた"));
        }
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
    public void StrongerLevels_GiveStrongerRosters()
    {
        // 段と県の大きさで変わるのは才能中心だけ＝部員の強さ（選手層抜きの総合の平均）がその順に並ぶ。
        var weak = MeanFive(null);
        var mid = MeanFive(StartStrengths.TalentCenter(StartStrength.Middle, C, 57));
        var strong = MeanFive(StartStrengths.TalentCenter(StartStrength.Strong, C, 57));
        var strongLarge = MeanFive(StartStrengths.TalentCenter(StartStrength.Strong, C, 200));
        Assert.True(weak < mid && mid < strong && strong < strongLarge, $"{weak:F1} < {mid:F1} < {strong:F1} < {strongLarge:F1}");
    }

    [Fact]
    public void SameSeed_DifferentLevels_KeepTheSameHeadcount()
    {
        // 段で変わるのは才能中心だけ＝人数・乱数の流れの形は変わらない（新設校は10人固定）。
        foreach (var level in new[] { StartStrength.Weak, StartStrength.Middle, StartStrength.Strong })
            foreach (var n in Sizes)
                Assert.Equal(NewSchoolIntake, Build(StartStrengths.TalentCenter(level, C, n), 42UL).Count);
    }

    private static List<DevelopingPlayer> Build(double? talentCenter, ulong seed)
    {
        var rng = new Xoshiro256Random(seed);
        var list = ProspectGenerator.Intake(1, Roster, rng, talentCenter: talentCenter, fixedCount: NewSchoolIntake).ToList();
        foreach (var p in list) p.Grade = 1;
        return list;
    }

    private static double MeanFive(double? talentCenter)
    {
        var sum = 0.0;
        for (var i = 0; i < 100; i++)
        {
            var s = TeamStrengthProfile.Compute(Build(talentCenter, 0x2298_0000UL + (ulong)i), Team);
            sum += TeamStrengthProfile.OverallWithoutDepth(s, Team);
        }
        return sum / 100;
    }
}
