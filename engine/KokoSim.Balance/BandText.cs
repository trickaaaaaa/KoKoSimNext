using System.Globalization;
using KokoSim.Config;

namespace KokoSim.Balance;

/// <summary>
/// レポートの「目標帯」列の文字列。帯は <c>data/balance-targets.yaml</c> を読んだ <see cref="Band"/> から作る
/// （直書きすると校正のたびに古くなる・issue #3092）。帯が無い（null）ときは「参考」とだけ書く。
/// </summary>
public static class BandText
{
    private static readonly CultureInfo C = CultureInfo.InvariantCulture;

    /// <summary>比率の帯を百分率で（0.004–0.014 → "0.4–1.4%"）。</summary>
    public static string Pct(Band? b) =>
        b is null ? "参考" : $"{(b.Min * 100).ToString("0.##", C)}–{(b.Max * 100).ToString("0.##", C)}%";

    /// <summary>打率・長打率の3桁表記（0.235–0.290 → ".235–.290"）。</summary>
    public static string Avg(Band? b) =>
        b is null ? "参考" : $"{Dot(b.Min)}–{Dot(b.Max)}";

    /// <summary>数値の帯をそのまま。</summary>
    public static string Num(Band? b, string format) =>
        b is null ? "参考" : $"{b.Min.ToString(format, C)}–{b.Max.ToString(format, C)}";

    private static string Dot(double v) => v.ToString("0.000", C).TrimStart('0');
}
