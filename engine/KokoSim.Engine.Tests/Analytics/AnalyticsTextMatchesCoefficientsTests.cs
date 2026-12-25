using System.Globalization;
using KokoSim.Engine.Analytics;
using KokoSim.Engine.Analytics.Metrics;
using KokoSim.Engine.Analytics.Splits;
using KokoSim.Engine.Match.Batting;
using Xunit;

namespace KokoSim.Engine.Tests.Analytics;

/// <summary>
/// 指標の説明・切り口の名前に直書きした数字が、計算が読む係数（C# 既定）と一致することを固定する（不変条件#4・issue #3022）。
/// 係数を変えたらここが赤になる＝文の直し忘れに気づく。文は設計書24 の承認済みの表に沿うので言い回しは変えない。
/// </summary>
public sealed class AnalyticsTextMatchesCoefficientsTests
{
    private static string F(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);

    [Fact]
    public void FieldingDescriptions_QuoteTheCoefficientValues()
    {
        var a = new AnalyticsCoefficients();
        var margin = $"余裕 ±{F(a.HardPlayMarginSeconds)}秒";
        Assert.Contains(margin, MetricCatalog.Default["H1"].Description);
        Assert.Contains(margin, MetricCatalog.Default["H2"].Description);
        Assert.Contains($"初速{F(a.StrongBallMinKmh)}km/h以上", MetricCatalog.Default["H3"].Description);
        Assert.Contains($"滞空{F(a.HighFlyMinHangSeconds)}秒以上", MetricCatalog.Default["H4"].Description);
        Assert.Contains($"±{F(new BattingCoefficients().UmpireEdgeBandM * 100)}cm", MetricCatalog.Default["H8"].Description);
    }

    [Fact]
    public void RecentSplit_NameQuotesRecentGames()
        => Assert.Equal($"直近{new AnalyticsCoefficients().RecentGames}試合", AnalyticsSplits.Recent.Name);
}
