using System.Collections.Generic;
using KokoSim.Engine.Analytics;
using KokoSim.Engine.Analytics.Metrics;
using Xunit;

namespace KokoSim.Engine.Tests.Analytics;

/// <summary>全国での「上位◯%」の引き方（設計書24 §14・issue #1958）。</summary>
public sealed class MetricStandingTests
{
    /// <summary>引き方だけを確かめる＝測り直しで動く本番の分位は使わず、ここで決めた表で見る（#2538）。</summary>
    private static readonly AnalyticsCoefficients C = new()
    {
        Quantiles = new Dictionary<string, IReadOnlyList<double>>
        {
            ["A12"] = new[] { 0.182, 0.221, 0.262, 0.304, 0.343 },
            ["D2"] = new[] { 1.86, 2.74, 3.63, 4.66, 6.05 },
            ["B6"] = new[] { 0.210, 0.253, 0.308, 0.364, 0.419 },
        },
    };

    private static MetricValue V(string id, double? v, MetricState s = MetricState.Normal)
        => new(id, v, null, null, s);

    private static int? Top(string id, double? v, MetricState s = MetricState.Normal)
        => MetricStanding.TopPercent(MetricCatalog.Default[id], V(id, v, s), C);

    [Fact]
    public void HigherIsBetter_MedianIsTop50_AndKnotsAreExact()
    {
        // A12 の分位表: 10%=.182 25%=.221 50%=.262 75%=.304 90%=.343
        Assert.Equal(50, Top("A12", 0.262));
        Assert.Equal(25, Top("A12", 0.304));
        Assert.Equal(10, Top("A12", 0.343));
        Assert.Equal(75, Top("A12", 0.221));
    }

    [Fact]
    public void InterpolatesBetweenKnots()
    {
        // 50%点(.262)と75%点(.304)の中ほど＝62.5 パーセンタイル→上位37.5%→四捨五入で38
        Assert.Equal(38, Top("A12", 0.283));
    }

    [Fact]
    public void OutsideTheTable_ClampsToTheEnds()
    {
        Assert.Equal(10, Top("A12", 0.500));
        Assert.Equal(90, Top("A12", 0.050));
    }

    [Fact]
    public void LowerIsBetter_CountsFromTheLowSide()
    {
        // D2（防御率）は低いほど良い。50%点 3.63 は上位50%、10%点 1.86 は上位10%
        Assert.Equal(50, Top("D2", 3.63));
        Assert.Equal(10, Top("D2", 1.86));
        Assert.Equal(90, Top("D2", 9.00));
    }

    [Fact]
    public void NoBaseline_OrAbnormalState_OrNoTable_GiveNull()
    {
        Assert.Null(Top("B6", 0.308));                                  // 優劣なし
        Assert.Null(Top("A12", 0.262, MetricState.Insufficient));       // サンプル不足
        Assert.Null(Top("A12", null, MetricState.None));                // 分母0
        Assert.Null(Top("D17", 0.5));                                   // 分位表なし（順位も付けない指標）
    }
}
