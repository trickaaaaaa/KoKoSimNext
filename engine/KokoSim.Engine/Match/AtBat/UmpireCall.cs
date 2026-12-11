using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;

namespace KokoSim.Engine.Match.AtBat;

/// <summary>
/// 見送った球の球審の判定（issue #2072・設計書25 §4.4・2026-12-10 オーナー決定）。ゾーンの縁から ±帯
/// （<see cref="BattingCoefficients.UmpireEdgeBandM"/>）の球だけ、ストライクと判定される確率を
/// <c>p = σ(−距離/スケール + 補正(カウント) + フレーミング)</c> で決める（距離は <see cref="StrikeZone.SignedEdgeDistanceM"/>・内側が負）。
/// 帯の外は今までどおり <see cref="StrikeZone.Contains"/> の機械判定。審判の個性（ゾーンの広さ）は入れない＝全員同じ式。
///
/// <para>乱数は呼び出し側が専用の Fork（<see cref="StreamSalt"/>）で渡す＝今の試合の乱数列を1つも消費しない（不変条件#2）。
/// 判定が変わればその後の展開は変わる（決定論の指紋は変わる）が、同じ種なら同じ結果。</para>
/// </summary>
public static class UmpireCall
{
    /// <summary>判定の乱数の Fork の目印（issue 番号）。ファウルフライの捕球などと重ならない値。</summary>
    public const ulong StreamSalt = 0x2072_0CA1UL;

    /// <summary>この球が確率で判定する帯の中か（帯の幅0なら常に偽＝旧コードと同じ）。</summary>
    public static bool InBand(double signedEdgeDistanceM, BattingCoefficients c)
        => c.UmpireEdgeBandM > 0.0 && System.Math.Abs(signedEdgeDistanceM) < c.UmpireEdgeBandM;

    /// <summary>
    /// 帯の中の見送りがストライクと判定される確率。<paramref name="strikesBefore"/> はこの球を投げる前のストライク数
    /// （2ストライクとそれ以外で補正を分ける）。<paramref name="framing"/> は捕手のフレーミング[logit]（平均0）。乱数を使わない。
    /// </summary>
    public static double StrikeProbability(double signedEdgeDistanceM, int strikesBefore, double framing, BattingCoefficients c)
    {
        var bias = strikesBefore >= 2 ? c.UmpireEdgeBiasTwoStrikes : c.UmpireEdgeBiasOther;
        return MathUtil.Logistic(-signedEdgeDistanceM / c.UmpireEdgeScaleM + bias + framing);
    }

    /// <summary>
    /// 見送った球をストライクと判定するか。帯の外は <paramref name="inZone"/> のまま（乱数を引かない）。帯の中は
    /// <paramref name="rng"/> の Fork で1回引く（親の乱数は進めない）。<paramref name="probability"/> は帯の中で使った確率（帯の外は null）。
    /// </summary>
    public static bool IsStrike(
        StrikeZone zone, double x, double y, bool inZone, int strikesBefore, double framing, BattingCoefficients c,
        IRandomSource rng, out double? probability)
    {
        probability = null;
        if (c.UmpireEdgeBandM <= 0.0) return inZone;
        var d = zone.SignedEdgeDistanceM(x, y);
        if (!InBand(d, c)) return inZone;
        var p = StrikeProbability(d, strikesBefore, framing, c);
        probability = p;
        return rng.Fork(StreamSalt).NextDouble() < p;
    }
}
