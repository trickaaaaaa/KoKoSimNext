using System;
using KokoSim.Engine.Core;

namespace KokoSim.Engine.Match.Pitching;

/// <summary>
/// コントロール由来の投球散布（設計書01 §2②）。狙ったコースからの誤差を2次元正規分布でサンプリングする。
/// 乱数は必ず注入された IRandomSource を使う（不変条件#2）。
/// </summary>
public static class ControlScatter
{
    /// <summary>本塁面での実着弾位置(X=左右, Y=高さ)[m]。</summary>
    public readonly struct Location
    {
        public readonly double X;
        public readonly double Y;
        public Location(double x, double y)
        {
            X = x;
            Y = y;
        }
    }

    /// <summary>
    /// 狙い位置(aimX, aimY)[m]・コントロール値・係数から、実際の着弾位置をサンプリングする。
    /// 横・縦それぞれ独立に N(0, σ) の誤差を加える。
    /// </summary>
    public static Location Sample(
        double aimX,
        double aimY,
        int control,
        PitchingCoefficients coefficients,
        IRandomSource rng)
        => Sample(aimX, aimY, control, control, coefficients, rng);

    /// <summary>本来の制球（疲れる前・issue #1589）を別に渡す版。σ は <see cref="PitchingCoefficients.ControlSigmaMeters(int, int)"/>。</summary>
    public static Location Sample(
        double aimX,
        double aimY,
        int control,
        int baseControl,
        PitchingCoefficients coefficients,
        IRandomSource rng)
        => Sample(aimX, aimY, control, baseControl, coefficients, rng, 1.0);

    /// <summary>
    /// 制球の形（投手の隠し能力・issue #2057）を渡す版。<paramref name="verticalRatio"/>＝縦÷横の散らばりの比 r
    /// （<see cref="ShapeRatio"/>）。σ（下限を掛けた後）に対し、縦は σ×√r×g(r)・横は σ÷√r×g(r)、g(r)＝r^α
    /// （α は r&lt;1 で <see cref="PitchingCoefficients.ControlShapeWideExponent"/>・r&gt;1 で <see cref="PitchingCoefficients.ControlShapeTallExponent"/>＝
    /// r を変えても四球率が揃うように測って決めた補正・案a）。
    /// <b>r＝1.0 は掛け算をしない</b>＝今までと1ビットも変わらない。乱数は横→縦の順に1回ずつ（r によらず同じ）。
    /// </summary>
    public static Location Sample(
        double aimX,
        double aimY,
        int control,
        int baseControl,
        PitchingCoefficients coefficients,
        IRandomSource rng,
        double verticalRatio)
    {
        var sigma = coefficients.ControlSigmaMeters(control, baseControl);
        var sigmaX = sigma;
        var sigmaY = sigma;
        if (verticalRatio != 1.0)
        {
            var root = Math.Sqrt(verticalRatio);
            var g = Math.Pow(verticalRatio, verticalRatio < 1.0 ? coefficients.ControlShapeWideExponent : coefficients.ControlShapeTallExponent);
            sigmaX = sigma / root * g;
            sigmaY = sigma * root * g;
        }
        var dx = rng.NextGaussian(0.0, sigmaX);
        var dy = rng.NextGaussian(0.0, sigmaY);
        return new Location(aimX + dx, aimY + dy);
    }

    /// <summary>
    /// 球種ごとの制球（投手の隠し能力・issue #2058・2026-12-07 オーナー決定 A-1）: その球種の差分 <paramref name="offsetLv"/>[表示Lv] を
    /// 制球に足す（σ を出す前・実効と本来の両方に同じだけ）。差分は整数に丸め、1 を下回らない。
    /// <b>0（ストレート・平均・持っていない投手）はそのまま返す</b>＝今までと1ビットも変わらない。
    /// </summary>
    public static int PitchControl(int control, double offsetLv)
        => offsetLv == 0.0 ? control : Math.Max(1, control + (int)Math.Round(offsetLv, MidpointRounding.AwayFromZero));

    /// <summary>
    /// 制球の形の値（定義表の物理量＝ln r・平均0）から縦÷横の比 r を出す。0（平均・持っていない投手）は 1.0 ちょうど。
    /// </summary>
    public static double ShapeRatio(double lnRatio) => lnRatio == 0.0 ? 1.0 : Math.Exp(lnRatio);
}
