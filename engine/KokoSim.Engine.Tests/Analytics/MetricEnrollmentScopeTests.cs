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

    [Fact]
    public void TenYears_EnrollmentScope_GivesSameValuesAsReadingEveryGame()
    {
        // 学年表が空の記録＝絞り込みなしで全試合を読む（直す前と同じ）。学年表つき（絞り込みあり）と、全部員・全対象・全指標・切り口ごとに一致する。
        var scoped = new MetricCalculator(TenYearLedger.Build(legacy: false));
        var all = new MetricCalculator(TenYearLedger.Build(legacy: true));
        var team = TenYearLedger.Enrolled(TenYearLedger.Years).Select(TenYearLedger.Key).ToList();
        var splitSets = new[]
        {
            new List<AnalyticsSplit>(),
            new List<AnalyticsSplit> { AnalyticsSplits.Recent },
            new List<AnalyticsSplit> { AnalyticsSplits.VsLeftPitcher },
            new List<AnalyticsSplit> { AnalyticsSplits.ScoringPosition, AnalyticsSplits.Late },
            new List<AnalyticsSplit> { AnalyticsSplits.Fastball },
        };
        var subjects = new[] { MetricSubject.Batter, MetricSubject.Pitcher };
        var checkedValues = 0;
        var pitchBasedWithDenominator = 0;   // 1球から数える指標（C1・PC1・E1）で、分母のある値どうしを実際に比べた数
        foreach (var player in team.Where((_, i) => i % 3 == 0))
            foreach (var splits in splitSets)
            {
                var q = new AnalyticsQuery(player) { Splits = splits };
                var a = scoped.EvaluateSubjects(subjects, q, team);
                foreach (var subject in subjects)
                {
                    Assert.Equal(all.EvaluateAll(subject, q, team), a[subject]);
                    checkedValues += a[subject].Count;
                    pitchBasedWithDenominator += a[subject].Count(mv => mv.MetricId is "C1" or "PC1" or "E1" && mv.Denominator > 0);
                }
            }
        Assert.True(checkedValues > 1000);
        Assert.True(pitchBasedWithDenominator > 20, $"1球単位の指標で分母のある値を比べられていない（{pitchBasedWithDenominator}件）");
    }
}
