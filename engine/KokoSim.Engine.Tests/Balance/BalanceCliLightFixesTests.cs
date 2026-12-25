using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Balance;
using KokoSim.Balance.Calibration;
using KokoSim.Engine.Analytics.Metrics;
using Xunit;

namespace KokoSim.Engine.Tests.Balance;

/// <summary>Balance CLI の軽い不具合（issue #2996）の再現テスト。測定は回さず、手で組んだ値で式と表示だけ見る。</summary>
public sealed class BalanceCliLightFixesTests
{
    private static AbilitySweep.Cell MetricCell(string key, double value, double se)
        => new("x", "x", 0, 100, new AbilitySweep.Totals(), new AbilitySweep.Totals(), 0, 0,
            new AbilityMetricMatrix.MetricSet(
                new Dictionary<string, MetricValue> { [key] = new(key, value, null, 1000, MetricState.Normal) },
                new Dictionary<string, double> { [key] = se }));

    [Fact]
    public void MetricMatrixReport_ListsSplitMetricsInTheByMetricChapter()
    {
        const string key = "PC7@G18.High";
        var cond = new AbilitySweep.Condition("pitcher_stuff", "球威", KokoSim.Engine.Players.AbilityScope.Pitchers, 20, 80, "x", (p, _) => p);
        var low = MetricCell(key, 0.10, 0.005);
        var high = MetricCell(key, 0.30, 0.005);
        var r = new AbilitySweep.Result(100, 1, low, Array.Empty<(AbilitySweep.Condition, AbilitySweep.Cell, AbilitySweep.Cell)>(),
            Array.Empty<AbilitySweep.Cell>(), Array.Empty<AbilitySweep.Cell>(),
            new[] { (cond, (IReadOnlyList<AbilitySweep.Cell>)new[] { low, high }) });
        var text = AbilityMetricMatrix.Report(r);
        var chapter3 = text[text.IndexOf("## 3.", StringComparison.Ordinal)..text.IndexOf("## 4.", StringComparison.Ordinal)];
        Assert.Contains(key, chapter3);
    }

    [Fact]
    public void MetricSpreadGames_RoundsToTheBlockMultiple()
    {
        Assert.Equal(1600, AnalyticsProfile.MetricSpreadGames(1000));
        Assert.Equal(4800, AnalyticsProfile.MetricSpreadGames(5000));
        Assert.Equal(3200, AnalyticsProfile.MetricSpreadGames(3200));
    }

    [Fact]
    public void BearingBin_UsesFloor_SoOutsideFairIsNeverTheLeftmostBin()
    {
        Assert.Equal(-1, AtBatSimulation.BearingBin(-50));   // (int)(-0.5)=0 で左端に入っていた
        Assert.Equal(-1, AtBatSimulation.BearingBin(50));
        Assert.Equal(0, AtBatSimulation.BearingBin(-44));
        Assert.Equal(AtBatSimulation.BearingProfile.BinCount - 1, AtBatSimulation.BearingBin(44));
    }

    private const string TwoSections = """
        fielding:
          wild_throw_scatter_sigma_m: 5.0
          other: 1
        baserunning:
          wild_throw_scatter_sigma_m: 5.0
          only_here: 2
        """;

    [Fact]
    public void BuntFielders_ResolvePath_ScopedNameHitsOnlyThatSection()
    {
        var path = BuntFielders.ResolvePath(TwoSections, "baserunning.wild_throw_scatter_sigma_m");
        var yaml = YamlScalarPatcher.Write(TwoSections, path, "6");
        Assert.Equal(5.0, YamlScalarPatcher.Read(yaml, "fielding.wild_throw_scatter_sigma_m"));
        Assert.Equal(6.0, YamlScalarPatcher.Read(yaml, "baserunning.wild_throw_scatter_sigma_m"));
    }

    [Fact]
    public void BuntFielders_ResolvePath_AmbiguousBareNameThrowsWithCandidates_UniqueNameStillWorks()
    {
        var e = Assert.ThrowsAny<ArgumentException>(() => BuntFielders.ResolvePath(TwoSections, "wild_throw_scatter_sigma_m"));
        Assert.Contains("fielding.wild_throw_scatter_sigma_m", e.Message);
        Assert.Contains("baserunning.wild_throw_scatter_sigma_m", e.Message);
        Assert.Equal("baserunning.only_here", BuntFielders.ResolvePath(TwoSections, "only_here"));
        Assert.ThrowsAny<ArgumentException>(() => BuntFielders.ResolvePath(TwoSections, "nope"));
    }
}
