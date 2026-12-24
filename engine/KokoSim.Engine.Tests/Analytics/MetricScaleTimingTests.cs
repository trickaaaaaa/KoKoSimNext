using System.Diagnostics;
using System.Linq;
using KokoSim.Engine.Analytics;
using KokoSim.Engine.Analytics.Metrics;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Analytics;

/// <summary>10年分の記録で選手分析1人ぶん（打者・投手の全指標＋部員の順位）を出す時間（issue #2537）。出力を PR に貼る。</summary>
public class MetricScaleTimingTests
{
    private readonly ITestOutputHelper _out;
    public MetricScaleTimingTests(ITestOutputHelper o) => _out = o;

    [Fact]
    [Trait("Category", "Perf")]
    public void BuildView_TenYears_Timing()
    {
        var calc = new MetricCalculator(TenYearLedger.Build(legacy: false));
        var team = TenYearLedger.Enrolled(TenYearLedger.Years).Select(TenYearLedger.Key).ToList();
        var q = new AnalyticsQuery(team[0]);
        // 暖機
        calc.EvaluateAll(MetricSubject.Batter, q, team);
        var sw = Stopwatch.StartNew();
        for (var i = 0; i < 3; i++)
        {
            q = new AnalyticsQuery(team[i]);
            calc.EvaluateAll(MetricSubject.Batter, q, team);
            calc.EvaluateAll(MetricSubject.Pitcher, q, team);
        }
        _out.WriteLine($"TIMING EvaluateAll打者+投手 1人あたり {sw.ElapsedMilliseconds / 3} ms（部員{team.Count}人・{TenYearLedger.Years}年×{TenYearLedger.GamesPerYear}試合）");
    }
}
