using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// 弾道・選球眼を画面から消す（issue #1914・設計書24 §13）。表示だけを消し、値・総合ランクへの寄与は変えない。
/// 練習の伸びは気づき（<see cref="InsightModel"/>）で数字なしに知らせる。
/// </summary>
public sealed class HiddenAbilityDisplayTests
{
    private static readonly TeamStrengthCoefficients Tsc = new();

    private static DevelopingPlayer WithHistory(int disciplineThen, int disciplineNow, int launchThen, int launchNow)
    {
        var p = new DevelopingPlayer { Name = "選手", Grade = 1 };
        var then = new int[AbilityKinds.All.Length];
        foreach (var k in AbilityKinds.All) then[(int)k] = p.Level(k);
        then[(int)AbilityKind.Discipline] = disciplineThen;
        then[(int)AbilityKind.LaunchTendency] = launchThen;
        p.History.Add(new AbilitySample(1, 1, then));
        p.SetLevel(AbilityKind.Discipline, disciplineNow);
        p.SetLevel(AbilityKind.LaunchTendency, launchNow);
        return p;
    }

    private static InsightCoefficients Always(double accuracy) => new()
    {
        BaseWeeklyProb = 1.0, ProbPerTalentEye = 0.0, AccuracyBase = accuracy, AccuracyPerTalentEye = 0.0,
        AccuracyMax = accuracy, HiddenAbilityGrowthTopicProb = 1.0, NominatedProbFactor = 1.0,
    };

    [Fact]
    public void HiddenAbilities_AreDiscipline_LaunchTendency_AndStuff_Only()
    {
        Assert.Equal(
            new[] { AbilityKind.LaunchTendency, AbilityKind.Discipline, AbilityKind.Stuff }.OrderBy(k => k),
            AbilityKinds.All.Where(AbilityKinds.IsHidden).OrderBy(k => k));
    }

    [Fact]
    public void HiddenAbilities_StillCountInStrengthComposite()
    {
        var a = new DevelopingPlayer();
        var b = new DevelopingPlayer();
        b.SetLevel(AbilityKind.Discipline, a.Level(AbilityKind.Discipline) + 20);
        Assert.True(PlayerStrengthProfile.Compute(b, Tsc).Batting > PlayerStrengthProfile.Compute(a, Tsc).Batting);

        var c = new DevelopingPlayer();
        c.SetLevel(AbilityKind.LaunchTendency, a.Level(AbilityKind.LaunchTendency) + 20);
        Assert.True(PlayerStrengthProfile.Compute(c, Tsc).Batting > PlayerStrengthProfile.Compute(a, Tsc).Batting);
    }

    [Fact]
    public void HiddenGrowths_ReadDisciplineAndLaunchDirection_FromHistory()
    {
        var c = new InsightCoefficients();
        Assert.Equal(new[] { HiddenGrowthKind.Discipline },
            InsightModel.HiddenGrowthsOf(WithHistory(40, 43, 50, 50), c));
        Assert.Equal(new[] { HiddenGrowthKind.LaunchUp },
            InsightModel.HiddenGrowthsOf(WithHistory(40, 40, 50, 52), c));
        Assert.Equal(new[] { HiddenGrowthKind.LaunchDown },
            InsightModel.HiddenGrowthsOf(WithHistory(40, 40, 50, 47), c));
        Assert.Empty(InsightModel.HiddenGrowthsOf(WithHistory(40, 40, 50, 50), c));
        Assert.Empty(InsightModel.HiddenGrowthsOf(WithHistory(40, 38, 50, 50), c));
        Assert.Empty(InsightModel.HiddenGrowthsOf(new DevelopingPlayer(), c));
    }

    [Fact]
    public void Insight_AccurateReading_NamesWhatActuallyMoved()
    {
        var c = Always(1.0);
        foreach (var (p, expected) in new[]
        {
            (WithHistory(40, 44, 50, 50), HiddenGrowthKind.Discipline),
            (WithHistory(40, 40, 50, 55), HiddenGrowthKind.LaunchUp),
            (WithHistory(40, 40, 50, 45), HiddenGrowthKind.LaunchDown),
        })
        {
            var notices = InsightModel.Week(new[] { p }, 50, new Xoshiro256Random(1), c);
            var n = Assert.Single(notices);
            Assert.Equal(InsightTopic.HiddenAbilityGrowth, n.Topic);
            Assert.True(n.IsAccurate);
            Assert.Equal(expected, n.HiddenGrowth);
        }
    }

    [Fact]
    public void Insight_Misread_NamesSomethingThatDidNotHappen()
    {
        var c = Always(0.0);
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var p = WithHistory(40, 44, 50, 50);
            var n = Assert.Single(InsightModel.Week(new[] { p }, 50, new Xoshiro256Random(seed), c));
            Assert.Equal(InsightTopic.HiddenAbilityGrowth, n.Topic);
            Assert.False(n.IsAccurate);
            Assert.NotEqual(HiddenGrowthKind.Discipline, n.HiddenGrowth);
        }
    }

    [Fact]
    public void Insight_NoRecentMovement_NeverPicksTheHiddenAbilityTopic()
    {
        var c = Always(1.0);
        for (ulong seed = 1; seed <= 200; seed++)
        {
            var p = WithHistory(40, 40, 50, 50);
            foreach (var n in InsightModel.Week(new[] { p }, 50, new Xoshiro256Random(seed), c))
                Assert.NotEqual(InsightTopic.HiddenAbilityGrowth, n.Topic);
        }
    }

    [Fact]
    public void Insight_IsDeterministic()
    {
        var c = Always(0.7);
        InsightNotice One(ulong seed) => InsightModel.Week(new[] { WithHistory(40, 44, 50, 55) }, 50, new Xoshiro256Random(seed), c).Single();
        for (ulong seed = 1; seed <= 10; seed++)
        {
            Assert.Equal(One(seed).HiddenGrowth, One(seed).HiddenGrowth);
            Assert.Equal(One(seed).IsAccurate, One(seed).IsAccurate);
        }
    }
}
