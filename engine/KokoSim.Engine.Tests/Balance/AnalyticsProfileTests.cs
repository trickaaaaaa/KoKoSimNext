using System.Collections.Generic;
using System.Linq;
using KokoSim.Balance;
using Xunit;

namespace KokoSim.Engine.Tests.Balance;

/// <summary>指標の校正ツールの計算（issue #1911）を手計算の値と突き合わせる。</summary>
public sealed class AnalyticsProfileTests
{
    /// <summary>2人×2区切り: 平均 2 と 6・1人の中の分散 2 → 選手間の平均平方 16、(16−2)/2＝7。</summary>
    [Fact]
    public void Variance_SplitsBetweenAndWithin()
    {
        var (between, within) = AnalyticsProfile.Variance(new List<List<double>> { new() { 1, 3 }, new() { 5, 7 } });
        Assert.Equal(2.0, within, 10);
        Assert.Equal(7.0, between, 10);
    }

    /// <summary>選手間に差が無ければ 0（負にしない）。</summary>
    [Fact]
    public void Variance_IsNeverNegative()
        => Assert.Equal(0.0, AnalyticsProfile.Variance(new List<List<double>> { new() { 1, 3 }, new() { 3, 1 } }).Between);

    [Fact]
    public void Ols_RecoversExactCoefficients_WithWeights()
    {
        var x = Enumerable.Range(0, 8).Select(i => new[] { 1.0, i, i % 3 }).ToList();
        var y = x.Select(r => 2.5 + 3 * r[1] - 4 * r[2]).ToList();
        var b = AnalyticsProfile.Ols(x, y, x.Select((_, i) => 1.0 + i).ToList());
        Assert.Equal(2.5, b[0], 8);
        Assert.Equal(3.0, b[1], 8);
        Assert.Equal(-4.0, b[2], 8);
    }

    [Fact]
    public void Corr_And_Quantile()
    {
        Assert.Equal(1.0, AnalyticsProfile.Corr(new double[] { 1, 2, 3 }, new double[] { 2, 4, 6 }), 10);
        Assert.Equal(-1.0, AnalyticsProfile.Corr(new double[] { 1, 2, 3 }, new double[] { 3, 2, 1 }), 10);
        var s = new double[] { 0, 10, 20, 30 };
        Assert.Equal(0.0, AnalyticsProfile.Q(s, 0));
        Assert.Equal(15.0, AnalyticsProfile.Q(s, 0.5), 10);
        Assert.Equal(30.0, AnalyticsProfile.Q(s, 1));
    }
}
