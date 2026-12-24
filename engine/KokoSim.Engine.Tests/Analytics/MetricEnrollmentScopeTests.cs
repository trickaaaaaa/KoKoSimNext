using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Analytics;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Analytics.Metrics;
using KokoSim.Engine.Analytics.Splits;
using Xunit;
using R = KokoSim.Engine.Match.AtBat.PlateAppearanceResult;
using static KokoSim.Engine.Tests.Analytics.MetricTestData;

namespace KokoSim.Engine.Tests.Analytics;

/// <summary>在籍していない年の試合を読まない・まとめて出しても値が変わらない（issue #2537）。</summary>
public class MetricEnrollmentScopeTests
{
    private static GameEventLog Own(int seq, Dictionary<int, int> grades)
        => Game(Header(seq: seq) with { OwnGrades = grades }, Pa(R.Single));

    [Fact]
    public void GamesBeforeEnrollment_AreNotRead()
    {
        // 本人が学年表に居ない試合（入学前）は、記録に本人の打席が紛れていても数えない。居る試合と、学年表が空の旧記録は数える。
        var calc = new MetricCalculator(Store(
            Own(1, new Dictionary<int, int> { [9] = 3 }),
            Own(2, new Dictionary<int, int> { [5] = 1 }),
            Own(3, new Dictionary<int, int>())));
        var v = calc.Evaluate("A2", new AnalyticsQuery(Batter));
        Assert.Equal(2, v.Value);
    }

    [Fact]
    public void OpponentPlayers_AreUnaffectedByOwnGrades()
    {
        // 相手校の選手の問い合わせは、自校の学年表に載っていなくても読む。
        var calc = new MetricCalculator(Store(Game(Header() with { OwnGrades = new Dictionary<int, int> { [9] = 1 } },
            Pa(R.Single))));
        Assert.Contains(calc.EvaluateAll(MetricSubject.Pitcher, new AnalyticsQuery(Pitcher)), v => v.Denominator > 0);
    }

    [Fact]
    public void EvaluateSubjects_MatchesEvaluateAll_IncludingRanks()
    {
        var games = Enumerable.Range(1, 6).Select(i => Own(i, new Dictionary<int, int> { [5] = 1, [6] = 2 })).ToArray();
        var calc = new MetricCalculator(Store(games));
        var team = new[] { Batter, new PlayerKey(Batter.SchoolId, 6) };
        var q = new AnalyticsQuery(Batter);
        var all = calc.EvaluateSubjects(new[] { MetricSubject.Batter, MetricSubject.Pitcher }, q, team);
        Assert.Equal(calc.EvaluateAll(MetricSubject.Batter, q, team), all[MetricSubject.Batter]);
        Assert.Equal(calc.EvaluateAll(MetricSubject.Pitcher, q, team), all[MetricSubject.Pitcher]);
    }

    [Fact]
    public void RecentSplit_StillCountsOnlyTheLatestGames()
    {
        var games = Enumerable.Range(1, 15).Select(i => Own(i, new Dictionary<int, int> { [5] = 1 })).ToArray();
        var calc = new MetricCalculator(Store(games));
        var v = calc.EvaluateMany(new[] { "A2" }, new AnalyticsQuery(Batter) { Splits = new[] { AnalyticsSplits.Recent } });
        Assert.Equal(new AnalyticsCoefficients().RecentGames, v["A2"].Value);
    }
}
