using System;
using KokoSim.Engine.Analytics.Splits;

namespace KokoSim.Engine.Analytics.Metrics;

/// <summary>
/// 「指標×切り口」のキー（例 <c>PC7@G16</c>＝変化球の SwStr%・<c>PB13@G18.High</c>＝高めの被打球初速）。
/// 能力の掃引の主指標（<c>data/balance-targets.yaml</c> の <c>metrics:</c>）に、切り口で絞った指標を書くための書き方
/// （2026-12-05 オーナー承認・親 issue #2043）。切り口の無いキーは指標の番号そのもの。
/// </summary>
public static class MetricKeys
{
    public const char Separator = '@';

    public static string Of(string metricId, AnalyticsSplit split) => metricId + Separator + split.Id;

    public static bool HasSplit(string key) => key.IndexOf(Separator) >= 0;

    /// <summary>キーの指標の番号（切り口を外したもの）。</summary>
    public static string MetricIdOf(string key)
    {
        var at = key.IndexOf(Separator);
        return at < 0 ? key : key.Substring(0, at);
    }

    /// <summary>キーを指標の番号と切り口に分ける。知らない切り口は例外（打ち間違いを黙って空にしない）。</summary>
    public static (string MetricId, AnalyticsSplit? Split) Parse(string key)
    {
        var at = key.IndexOf(Separator);
        if (at < 0) return (key, null);
        var splitId = key.Substring(at + 1);
        var split = AnalyticsSplits.Find(splitId)
                    ?? throw new ArgumentException($"知らない切り口 '{splitId}'（キー '{key}'）。G5・G12 はキーに書けない");
        return (key.Substring(0, at), split);
    }

    /// <summary>表示名（切り口があれば「名称（切り口の名前）」＝例「SwStr%（対変化球）」）。</summary>
    public static string NameOf(MetricCatalog catalog, string key)
    {
        var (id, split) = Parse(key);
        return split is null ? catalog[id].Name : $"{catalog[id].Name}（{split.Name}）";
    }
}
