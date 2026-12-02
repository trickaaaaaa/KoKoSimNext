namespace KokoSim.Engine.Analytics.Metrics;

/// <summary>
/// 値が全国（平均的なチームの20試合・<see cref="AnalyticsCoefficients.Quantiles"/>）でおおよそ上位何%かを引く（設計書24 §14）。
/// 優劣の無い指標・正常でない値・分位表を持たない指標は null＝基準を出さない。
/// </summary>
public static class MetricStanding
{
    private static readonly double[] Points = { 10, 25, 50, 75, 90 };

    /// <summary>「上位◯%」の◯（良い側から数えた割合）。分位表の外は端（10〜90）に丸める。</summary>
    public static int? TopPercent(MetricDefinition definition, MetricValue value, AnalyticsCoefficients coefficients)
    {
        if (definition.Baseline == MetricBaseline.None || value.State != MetricState.Normal || value.Value is not { } x) return null;
        if (!coefficients.Quantiles.TryGetValue(definition.Id, out var q) || q.Count != Points.Length) return null;

        var percentile = Points[Points.Length - 1];
        if (x <= q[0]) percentile = Points[0];
        else if (x < q[q.Count - 1])
        {
            for (var i = 1; i < q.Count; i++)
            {
                if (x > q[i]) continue;
                var span = q[i] - q[i - 1];
                var t = span > 0 ? (x - q[i - 1]) / span : 1.0;
                percentile = Points[i - 1] + t * (Points[i] - Points[i - 1]);
                break;
            }
        }
        var top = definition.Baseline == MetricBaseline.HigherIsBetter ? 100.0 - percentile : percentile;
        return (int)System.Math.Round(top, System.MidpointRounding.AwayFromZero);
    }
}
