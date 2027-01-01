using System;
using KokoSim.Engine.Match.Fielding;

namespace KokoSim.Engine.Match.Game;

/// <summary>
/// 盗塁を刺す捕手の送球の横のずれと、受け手が捕ってタッチし終えるまでの秒（issue #3617・オーナー決定 2027-01-01「捕手の送球も、
/// 外野のバックホームみたいに逸れ幅を大きく」）。本塁の <see cref="HomeTagModel"/> と同じ考え方で、ずれは「角度×投げた距離」。
///
/// <para>受け手はずれた所まで動いて捕り、戻ってタッチする。走者の来る側（二塁なら一塁側、三塁なら二塁側）へずれた球は、戻らずに
/// 触れるので早い。どちらの塁も、捕手から見て右が走者の側になる。受け手の捕球能力で、余分にかかる秒が縮む。</para>
///
/// <para>判定（<see cref="StealResolver"/>）と絵（<c>TimelineBuilder.BuildSteal</c>）が同じ値を読む。乱数を引かない純関数。</para>
/// </summary>
public static class StealTagModel
{
    private static readonly double AverageSigmaCm = ThrowScatterModel.SigmaCmForAccuracy(50);

    /// <summary>送球の逸れの共通モデルの1本（<paramref name="rawLateralCm"/>・σは送球精度で決まる）を、塁での横のずれ[m]に直す。進行方向の左が正。</summary>
    public static double LateralM(double rawLateralCm, double throwDistanceM, BaserunningCoefficients c)
        => rawLateralCm / AverageSigmaCm * Math.Tan(c.StealThrowMissAngleDeg * Math.PI / 180.0) * throwDistanceM;

    /// <summary>球が受け手に届いてから、タッチし終えるまでの秒。</summary>
    public static double TagSeconds(double lateralM, double verticalCm, int receiverCatching, BaserunningCoefficients c)
        => c.TagSeconds + ThrowScatterModel.CatchingReliefFactor(receiverCatching, c.StealThrowScatterCatchingReliefSlope, c.StealThrowScatterCatchingReliefMinFactor)
            * ((lateralM < 0.0 ? c.HomeTagThirdSideFactor : 1.0) * HomeTagModel.SidewaysSeconds(Math.Abs(lateralM), c)
               + c.StealThrowScatterHighSecPerCm * Math.Max(0.0, verticalCm) + c.StealThrowScatterShortHopSecPerCm * Math.Max(0.0, -verticalCm));

    /// <summary>1本ごとに引かずに求めた、<see cref="TagSeconds"/> の期待値（AIの読み・強制発動の絵）。</summary>
    public static double ExpectedTagSeconds(double sigmaCm, double throwDistanceM, int receiverCatching, BaserunningCoefficients c)
        => c.TagSeconds + ThrowScatterModel.CatchingReliefFactor(receiverCatching, c.StealThrowScatterCatchingReliefSlope, c.StealThrowScatterCatchingReliefMinFactor)
            * ((1.0 + c.HomeTagThirdSideFactor) / 2.0 * HomeTagModel.ExpectedSidewaysSeconds(LateralM(sigmaCm, throwDistanceM, c), c)
               + (c.StealThrowScatterHighSecPerCm + c.StealThrowScatterShortHopSecPerCm) * sigmaCm * 0.3989422804014327);   // max(0, X) の平均 σ/√(2π)

    /// <summary>
    /// 勝敗の「運」の幅[s]から、目に見える横のずれになった分のばらつきを引いた幅。運の幅（<see cref="BaserunningCoefficients.StealMarginScale"/>）には
    /// 送球の乱れも入っている＝引かないと、ずれを二重に数えて能力の差が薄まる。合わせたばらつきは前と同じ。
    /// </summary>
    public static double LuckScale(double sigmaCm, double throwDistanceM, int receiverCatching, BaserunningCoefficients c)
    {
        var sigma = LateralM(sigmaCm, throwDistanceM, c);
        double weight = 0.0, mean = 0.0, square = 0.0;
        for (var i = 0; i <= 80; i++)   // 標準正規分布の −4〜+4 を0.1刻みで足す
        {
            var z = -4.0 + i * 0.1;
            var w = Math.Exp(-z * z / 2.0);
            var s = TagSeconds(z * sigma, 0.0, receiverCatching, c);
            weight += w; mean += w * s; square += w * s * s;
        }
        mean /= weight;
        var variance = Math.Max(0.0, square / weight - mean * mean);
        // logistic(0, s) の分散は π²s²/3
        return Math.Sqrt(Math.Max(0.25 * c.StealMarginScale * c.StealMarginScale, c.StealMarginScale * c.StealMarginScale - 3.0 * variance / (Math.PI * Math.PI)));
    }
}
