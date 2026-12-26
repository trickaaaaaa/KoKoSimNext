using System;
using System.Diagnostics;
using System.Linq;
using KokoSim.Engine.Analytics;
using KokoSim.Engine.Analytics.Metrics;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Analytics;

/// <summary>
/// 10年分の記録で選手分析1人ぶん（打者・投手の全指標＋部員の順位）を出す時間（issue #2537）。
/// 経過時間そのものでなく、旧セーブの形（学年表なし＝在籍の絞り込みが効かず全試合を走査）との<b>比</b>に上限を付ける番人（issue #3068）。
/// 同じ機械・同じ負荷で交互に測った比なので、実行環境の速さに左右されにくい。
/// 時間の計測なので <see cref="PerfCollection"/> で他の Perf テストと直列に回す。
/// </summary>
[Collection(PerfCollection.Name)]
public class MetricScaleTimingTests
{
    private readonly ITestOutputHelper _out;
    public MetricScaleTimingTests(ITestOutputHelper o) => _out = o;

    /// <summary>絞り込みあり／なしの所要時間の比の上限。在籍が3年ぶん＝10年の約3割しか読まないので、実測はこれよりずっと小さい。</summary>
    private const double MaxScopedToLegacyRatio = 0.7;

    [Fact]
    [Trait("Category", "Perf")]
    public void BuildView_TenYears_ScopedIsFasterThanLegacy()
    {
        var scoped = new MetricCalculator(TenYearLedger.Build(legacy: false));
        var legacy = new MetricCalculator(TenYearLedger.Build(legacy: true));
        var team = TenYearLedger.Enrolled(TenYearLedger.Years).Select(TenYearLedger.Key).ToList();

        long Run(MetricCalculator calc, int i)
        {
            var q = new AnalyticsQuery(team[i]);
            var sw = Stopwatch.StartNew();
            calc.EvaluateAll(MetricSubject.Batter, q, team);
            calc.EvaluateAll(MetricSubject.Pitcher, q, team);
            return sw.ElapsedTicks;
        }

        Run(scoped, 0); Run(legacy, 0);   // 暖機
        var ratios = new System.Collections.Generic.List<double>();
        long sumScoped = 0, sumLegacy = 0;
        for (var i = 0; i < 5; i++)
        {
            var a = Run(scoped, i); var b = Run(legacy, i);   // 交互に測り、周りの負荷を両側に同じだけ乗せる
            sumScoped += a; sumLegacy += b;
            ratios.Add((double)a / b);
        }
        ratios.Sort();
        var median = ratios[ratios.Count / 2];
        var ms = 1000.0 / Stopwatch.Frequency;
        _out.WriteLine($"TIMING EvaluateAll打者+投手 1人あたり 絞り込みあり {sumScoped * ms / 5:F0} ms／なし {sumLegacy * ms / 5:F0} ms・比の中央値 {median:F2}（部員{team.Count}人・{TenYearLedger.Years}年×{TenYearLedger.GamesPerYear}試合）");
        Assert.True(median < MaxScopedToLegacyRatio, $"在籍の絞り込みが効いていない？ 比の中央値 {median:F2}（上限 {MaxScopedToLegacyRatio}）");
    }
}

/// <summary>時間を測る Perf テストを他のテストと並列に回さないための直列化（issue #3068）。</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PerfCollection
{
    public const string Name = "Perf (timing)";
}
