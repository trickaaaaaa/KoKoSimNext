using System;
using System.Globalization;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Stats;

namespace KokoSim.Engine.Analytics.Metrics;

/// <summary>指標の対象。</summary>
public enum MetricSubject { Batter, Pitcher, PitchType, Fielder }

/// <summary>書式。</summary>
public enum MetricFormat
{
    /// <summary>個数。</summary>
    Count,
    /// <summary>割・分・厘（.333）。</summary>
    Rate,
    /// <summary>百分率（33.3%）。</summary>
    Percent,
    /// <summary>整数（四捨五入）。</summary>
    Integer,
    /// <summary>小数1桁。</summary>
    Decimal1,
    /// <summary>小数2桁。</summary>
    Decimal2,
    /// <summary>投球回（値はアウト数）。</summary>
    Innings,
    /// <summary>ティアの文字（値は平均の順位）。</summary>
    Tier,
    /// <summary>時計の向き「h:mm」（値は 12:00 から時計回りの度数＝<see cref="SpinClock"/>）。</summary>
    Clock,
}

/// <summary>基準（チーム内の順位）の出し方。</summary>
public enum MetricBaseline
{
    /// <summary>優劣が無い＝順位を出さない。</summary>
    None,
    HigherIsBetter,
    LowerIsBetter,
}

public enum MetricState
{
    Normal,
    /// <summary>分母が下限未満（値は出すが薄く見せる）。</summary>
    Insufficient,
    /// <summary>値が無い（分母0など）。画面は「-」。</summary>
    None,
}

/// <summary>計算の生の答え。<see cref="Value"/> が null なら「なし」。<see cref="Sample"/> は下限と比べる数（null＝下限なし）。</summary>
public readonly record struct MetricRaw(double? Value, double? Numerator, double? Denominator, double? Sample)
{
    /// <summary>数えるだけの指標（分母なし・下限なし）。null は「なし」。</summary>
    public static MetricRaw Count(double? n) => new(n, n, null, null);

    /// <summary>分子÷分母×倍率。分母が0以下なら「なし」。<paramref name="sample"/> を省くと分母で下限を判定する。</summary>
    public static MetricRaw Ratio(double numerator, double denominator, double scale = 1.0, double? sample = null)
        => new(denominator > 0 ? numerator / denominator * scale : (double?)null, numerator, denominator, sample ?? denominator);

    public static readonly MetricRaw Missing = new(null, null, null, null);
}

/// <summary>指標1つの定義。これを1件足すだけで指標が増える。</summary>
public sealed class MetricDefinition
{
    public MetricDefinition(
        string id, string name, string description, MetricSubject subject, MetricFormat format, MetricBaseline baseline,
        Func<MetricInputs, MetricRaw> compute, Func<AnalyticsCoefficients, int>? minimum = null, string? allPitchesDescription = null)
    {
        Id = id;
        Name = name;
        Description = description;
        Subject = subject;
        Format = format;
        Baseline = baseline;
        Compute = compute;
        Minimum = minimum;
        AllPitchesDescription = allPitchesDescription ?? description;
        Reading = MetricReadings.For(id);
    }

    /// <summary>設計書24 の番号（投手側の選球眼系は P を付ける）。</summary>
    public string Id { get; }
    /// <summary>表示名（設計書24 の名称のまま）。</summary>
    public string Name { get; }
    /// <summary>日本語の説明。常には出さず、カーソルを合わせるか情報ボタンを押したときだけ見せる（設計書24 §14）。</summary>
    public string Description { get; }
    /// <summary>球種を限らずに使う場面（対戦・場面の表）での説明。球種別の指標は「この球種で…」と書くので、それを外した言い方。無ければ <see cref="Description"/>。</summary>
    public string AllPitchesDescription { get; }
    /// <summary>読み方（高い・低いと何が起きるか＋打てる手）。説明と同じく、カーソルを合わせたときだけ見せる。無い指標は null（<see cref="MetricReadings"/>）。</summary>
    public string? Reading { get; }
    public MetricSubject Subject { get; }
    public MetricFormat Format { get; }
    public MetricBaseline Baseline { get; }
    /// <summary>分子・分母から値を出す。</summary>
    public Func<MetricInputs, MetricRaw> Compute { get; }
    /// <summary>下限（null＝下限なし）。</summary>
    public Func<AnalyticsCoefficients, int>? Minimum { get; }

    /// <summary>画面に出す文字。「なし」は「-」。</summary>
    public string Text(MetricValue v)
    {
        if (v.State == MetricState.None || v.Value is not { } x) return "-";
        var c = CultureInfo.InvariantCulture;
        switch (Format)
        {
            case MetricFormat.Count: return x.ToString("0", c);
            case MetricFormat.Rate:
                var s = x.ToString("0.000", c);
                return s.StartsWith("0.", StringComparison.Ordinal) ? s.Substring(1) : s;
            case MetricFormat.Percent: return (x * 100.0).ToString("0.0", c) + "%";
            case MetricFormat.Integer: return x.ToString("0", c);
            case MetricFormat.Decimal1: return x.ToString("0.0", c);
            case MetricFormat.Decimal2: return x.ToString("0.00", c);
            case MetricFormat.Innings: return InningsFormat.Text((int)x);
            case MetricFormat.Tier: return ((Tier)(int)Math.Round(x, MidpointRounding.AwayFromZero)).ToString();
            case MetricFormat.Clock: return SpinClock.Text(x);
            default: throw new ArgumentOutOfRangeException();
        }
    }
}

/// <summary>
/// 指標の値。<see cref="Rank"/> はチーム内の順位（1始まり・同じ値は同じ順位）で、
/// 優劣の無い指標・正常でない値・チームを渡していないときは null。
/// </summary>
public sealed record MetricValue(
    string MetricId, double? Value, double? Numerator, double? Denominator, MetricState State, int? Rank = null);
