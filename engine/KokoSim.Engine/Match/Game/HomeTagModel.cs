using System;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Fielding;

namespace KokoSim.Engine.Match.Game;

/// <summary>
/// 本塁への送球の横のずれと、捕手が捕ってタッチし終えるまでの秒（issue #3550・設計書12 §3.7.1・2026-12-31 オーナー決定）。
///
/// <para>横のずれは「角度×投げた距離」＝遠くから投げるほど大きい。捕手はずれた所まで動いて捕り、戻ってタッチする。
/// グラブが届く所までは腕を伸ばすだけ、その先は体ごと戻る分だけ遅れる。走者が来る三塁線の側へずれた球は、戻らずに
/// 線上で触れるので早い。高い球・低い球（ショートバウンド）も、下ろす・捕り直す分だけ遅れる。</para>
///
/// <para>判定（<see cref="HomePlayResolver"/>）と絵（<c>TimelineBuilder.AppendBackHomeThrows</c>）が同じ式を読む。乱数を引かない純関数。</para>
/// </summary>
public static class HomeTagModel
{
    /// <summary>横のずれの標準偏差[m]。送球精度50で <see cref="BaserunningCoefficients.HomeThrowMissAngleDeg"/>、精度が高いほど小さい（送球の逸れの共通モデルと同じ比）。</summary>
    public static double LateralSigmaM(int throwAccuracy, double throwDistanceM, BaserunningCoefficients c)
        => Math.Tan(c.HomeThrowMissAngleDeg * Math.PI / 180.0) * throwDistanceM
           * ThrowScatterModel.SigmaCmForAccuracy(throwAccuracy) / ThrowScatterModel.SigmaCmForAccuracy(50);

    /// <summary>本塁へ投げた球が横へ <paramref name="lateralM"/>（進行方向の左が正＝絵の逸れと同じ符号）ずれたとき、本塁から見たずれの向きと量。</summary>
    public static Vector3D CatchOffset(Vector3D throwFrom, double lateralM)
    {
        var len = Math.Sqrt(throwFrom.X * throwFrom.X + throwFrom.Z * throwFrom.Z);
        return len < 1e-6 ? new Vector3D(0, 0, 0) : new Vector3D(throwFrom.Z / len * lateralM, 0, -throwFrom.X / len * lateralM);
    }

    /// <summary>三塁線の側へどれだけ寄っているか（0＝寄っていない、1＝まっすぐ横かそれ以上に三塁側）。</summary>
    private static double ThirdSideShare(Vector3D throwFrom, double lateralSign)
    {
        var off = CatchOffset(throwFrom, lateralSign);
        // 三塁線の向き（本塁→三塁）は (-1, +1)/√2。センターからの送球が真横（三塁側）へずれたときを1とする。
        return MathUtil.Clamp(off.Z - off.X, 0.0, 1.0);
    }

    /// <summary>球が捕手に届いてから、タッチし終えるまでの秒。</summary>
    public static double TagSeconds(Vector3D throwFrom, double lateralM, double verticalCm, BaserunningCoefficients c)
    {
        var side = SideFactor(throwFrom, lateralM < 0 ? -1.0 : 1.0, c);
        return c.HomeTagOnTargetSeconds + side * SidewaysSeconds(Math.Abs(lateralM), c)
               + c.HomeTagHighSecPerCm * Math.Max(0.0, verticalCm) + c.HomeTagLowSecPerCm * Math.Max(0.0, -verticalCm);
    }

    /// <summary>1本ごとに引かずに求めた、タッチの秒の期待値（送り判断・采配の読み）。</summary>
    public static double ExpectedTagSeconds(Vector3D throwFrom, double throwDistanceM, int throwAccuracy, BaserunningCoefficients c)
    {
        var sigma = LateralSigmaM(throwAccuracy, throwDistanceM, c);
        var side = (SideFactor(throwFrom, 1.0, c) + SideFactor(throwFrom, -1.0, c)) / 2.0;
        var vertical = ThrowScatterModel.SigmaCmForAccuracy(throwAccuracy) * 0.3989422804014327;   // max(0, X) の平均 σ/√(2π)
        return c.HomeTagOnTargetSeconds
               + side * ExpectedSidewaysSeconds(sigma, c)
               + (c.HomeTagHighSecPerCm + c.HomeTagLowSecPerCm) * vertical;
    }

    /// <summary>横へ <paramref name="awayM"/>[m] ずれた球を捕って、タッチへ戻すまでに余分にかかる秒（走者と反対の側。走者の側は倍率を掛ける）。塁の受け手（<see cref="StealTagModel"/>）も同じ。</summary>
    internal static double SidewaysSeconds(double awayM, BaserunningCoefficients c)
        => c.HomeTagReachSeconds * Math.Min(awayM, c.HomeTagGloveReachM) / c.HomeTagGloveReachM
           + Math.Max(0.0, awayM - c.HomeTagGloveReachM) / c.HomeTagReturnMps;

    /// <summary>ずれ ~ N(0,σ) のときの <see cref="SidewaysSeconds"/> の平均。</summary>
    internal static double ExpectedSidewaysSeconds(double sigma, BaserunningCoefficients c)
    {
        var mean = sigma * 0.7978845608028654;                          // |X| の平均 σ√(2/π)
        var beyond = HalfNormalExcess(sigma, c.HomeTagGloveReachM);     // max(0, |X|−届く幅) の平均
        return c.HomeTagReachSeconds * (mean - beyond) / c.HomeTagGloveReachM + beyond / c.HomeTagReturnMps;
    }

    private static double SideFactor(Vector3D throwFrom, double lateralSign, BaserunningCoefficients c)
        => 1.0 - (1.0 - c.HomeTagThirdSideFactor) * ThirdSideShare(throwFrom, lateralSign);

    /// <summary>X~N(0,σ) の max(0, |X|−<paramref name="limit"/>) の平均。</summary>
    private static double HalfNormalExcess(double sigma, double limit)
    {
        if (sigma <= 1e-9) return 0.0;
        var z = limit / sigma;
        return 2.0 * (sigma * 0.3989422804014327 * Math.Exp(-z * z / 2.0) - limit * UpperTail(z));
    }

    /// <summary>標準正規分布の上側確率（z≥0。Abramowitz &amp; Stegun 26.2.17・誤差 7.5e-8 以内）。</summary>
    private static double UpperTail(double z)
    {
        var t = 1.0 / (1.0 + 0.2316419 * z);
        return 0.3989422804014327 * Math.Exp(-z * z / 2.0)
               * t * (0.319381530 + t * (-0.356563782 + t * (1.781477937 + t * (-1.821255978 + t * 1.330274429))));
    }
}
