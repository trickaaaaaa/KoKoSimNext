using System;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Pitching;
using System.Collections.Generic;

namespace KokoSim.Engine.Match.Fielding;

/// <summary>
/// ファウルをどこで見せるか（issue #1074・表示専用）。判定・乱数には一切効かない。
/// </summary>
public enum FoulViewKind
{
    /// <summary>対決ビューのまま（ボテボテ・バックネット行き・打球の無いファウルなど）。</summary>
    None,
    /// <summary>野手が落下点へ追ったが、あと一歩届かなかったファウルフライ（守備ビューで見せる）。</summary>
    ChasedFly,
    /// <summary>ポール際・スタンドへ入る大ファウル（守備ビューで行方まで見せる）。</summary>
    BigFoul,
    /// <summary>三塁線・一塁線のすぐ外を抜けるファウル（守備ビューで、角の内野手が追い、判定が出るまで見せる。issue #3675）。</summary>
    LineFoul,
    /// <summary>真後ろへ上がって、バックネットに直接当たるファウル（issue #3675）。</summary>
    Backstop,
}

/// <summary>
/// ファウルフライを一番早く追える野手（issue #1074・表示専用）。捕れなかったファウルの打球について、
/// 判定（<see cref="FieldingResolver.ResolveFoulFly"/>）と同じ式で「誰が・どこから・何秒で落下点に着くか」を写す。
/// 乱数は使わない。
/// </summary>
/// <param name="Role">一番早く着く野手。</param>
/// <param name="StartX">その野手の出発点 X[m]（+X＝一塁側）。</param>
/// <param name="StartZ">その野手の出発点 Z[m]（+Z＝中堅方向）。</param>
/// <param name="ReachSeconds">接触から落下点に着くまで[s]（反応込み）。</param>
/// <param name="HangSeconds">接触から球が落ちるまで[s]。</param>
public sealed record FoulChase(FieldPosition Role, double StartX, double StartZ, double ReachSeconds, double HangSeconds)
{
    /// <summary>
    /// 絵に描く「落下より何秒遅れて着くか」（常に正＝間に合わない）。判定の捕球予算は落下時間より短い
    /// （<c>CatchTimeBudget</c>）ので、素の到達（<see cref="ReachSeconds"/>）が落下より先でも落球になる。
    /// そのまま描くと落下より先に着いた野手が捕らない絵になる＝<see cref="MinLateSeconds"/> を下限にして
    /// 「あと一歩届かなかった」に揃える。
    /// </summary>
    public double LateSeconds => Math.Max(ReachSeconds - HangSeconds, MinLateSeconds);

    /// <summary>線ぎわの打球（issue #3675）で、その野手が球にいちばん近づく点[m]と、走り出すまで[s]。フライでは null／0。</summary>
    public double? PointX { get; init; }
    public double? PointZ { get; init; }
    public double StartSeconds { get; init; }

    /// <summary>落球の絵で、野手が落下点に着くのを落下より遅らせる最小の秒（表示専用）。</summary>
    public const double MinLateSeconds = 0.1;
}

/// <summary>守備ビューで見せるファウルの判定（issue #1074・オーナー決定 2026-11-17）。純関数・乱数不使用。</summary>
public static class FoulView
{
    /// <summary>
    /// 打ち上がってファウルグラウンド（スタンドより内側）に落ちる飛球について、一番早く着く野手を返す。
    /// 低い打球・スタンドに入る打球は null。捕れる打球（アウト）はこの前に判定側で処理されている。
    /// </summary>
    public static FoulChase? Chase(
        BattedBall ball, FieldGeometry field, Aerodynamics aero,
        IReadOnlyList<Fielder> fielders, FieldingCoefficients coeff)
    {
        var ground = BallisticIntegrator.IntegrateToGround(
            ball.ContactPoint(), ball.InitialVelocity(), ball.SpinVector(), aero, wind: field.Wind);
        if (ground.ApexHeightM < coeff.FlyApexThresholdM) return null;
        var landing = ground.LandingPosition;
        if (!field.InFoulTerritory(landing)) return null;

        Fielder? best = null;
        var bestReach = double.MaxValue;
        foreach (var f in fielders)
        {
            // 判定（ResolveFoulFly の BestAirCatcher）と同じ式（外野手の加速・投手の出遅れ込み。issue #2626）
            var t = FieldingResolver.AirReachTime(f, landing, coeff);
            if (t < bestReach) { bestReach = t; best = f; }
        }
        if (best is null) return null;
        return new FoulChase(best.Position, best.Location.X, best.Location.Z, bestReach, ground.HangTimeSeconds);
    }

    /// <summary>
    /// 線のすぐ外（<see cref="FieldingCoefficients.FoulViewLineDeg"/> 度以内）を抜ける低い打球について、追う角の内野手と、球にいちばん近づく点を返す
    /// （issue #3675・表示専用）。線の内側のゴロと同じ弾み・同じ到達の式を使う。弱すぎる打球・高い打球は null。乱数は使わない。
    /// </summary>
    public static FoulChase? LineChase(BattedBall ball, FieldGeometry field, Aerodynamics aero, IReadOnlyList<Fielder> fielders, FieldingCoefficients coeff)
    {
        var abs = Math.Abs(ball.BearingDeg);
        if (abs <= 45.0 || abs > 45.0 + coeff.FoulViewLineDeg || ball.ExitVelocityKmh < LineFoulMinKmh) return null;
        var ground = BallisticIntegrator.IntegrateToGround(ball.ContactPoint(), ball.InitialVelocity(), ball.SpinVector(), aero, wind: field.Wind);
        if (ground.ApexHeightM >= coeff.FlyApexThresholdM) return null;
        var role = ball.BearingDeg < 0 ? FieldPosition.ThirdBase : FieldPosition.FirstBase;
        var corner = new List<Fielder>(); foreach (var f in fielders) if (f.Position == role) corner.Add(f);
        var path = BouncePath.Compute(ground.LandingPosition, ground.LandingVelocity, ground.HangTimeSeconds, coeff, IrregularBounce.None);
        if (corner.Count == 0) return null;
        if (FieldingResolver.FindClosestInfielderMiss(corner, path, coeff) is not { } miss)
        {
            // 内野では弾まないライナー: 野手から見て真横を通る点へ追う
            var f = corner[0]; var land = ground.LandingPosition; var far = Math.Sqrt(land.X * land.X + land.Z * land.Z); var along = (f.Location.X * land.X + f.Location.Z * land.Z) / far;
            var beside = new Vector3D(land.X / far * along, 0, land.Z / far * along);
            if (SecondsAtRange(path, ground, along) is not { } t) return null;
            var mps = ball.ExitVelocityMps;
            return new FoulChase(role, f.Location.X, f.Location.Z, FieldingResolver.FielderReachSeconds(f, beside, 0.0, mps, coeff), t)
                { PointX = beside.X, PointZ = beside.Z, StartSeconds = FieldingResolver.FielderStartDelaySeconds(f, mps, coeff) };
        }
        var range = Math.Sqrt(miss.Point.X * miss.Point.X + miss.Point.Z * miss.Point.Z);
        if (SecondsAtRange(path, ground, range - 0.01) is not { } pass) return null;
        return new FoulChase(role, miss.Fielder.Location.X, miss.Fielder.Location.Z, miss.Chase.ArriveSeconds, pass)
        {
            PointX = miss.Point.X, PointZ = miss.Point.Z, StartSeconds = miss.Chase.StartSeconds,
        };
    }

    /// <summary>球が本塁から <paramref name="rangeM"/> の所を通る時刻[s]。最初に弾むまでの飛んでいる区間も数える。届かなければ null。</summary>
    internal static double? SecondsAtRange(BouncePath path, in BallisticIntegrator.GroundResult ground, double rangeM)
    {
        var land = Math.Sqrt(ground.LandingPosition.X * ground.LandingPosition.X + ground.LandingPosition.Z * ground.LandingPosition.Z);
        return rangeM <= land ? ground.HangTimeSeconds * Math.Max(0.0, rangeM) / land : path.TimeCrossingRange(rangeM, 0.01);
    }

    /// <summary>これより弱い打球[km/h]は、線のそばでも守備ビューにしない（本塁の前で止まる）。</summary>
    private const double LineFoulMinKmh = 80.0;

    /// <summary>
    /// ファウルの見せ方を決める（オーナー決定 2026-11-17・案A）。
    /// (a) 一番早い野手が落下点に着く時刻 − 落下時刻 ≤ <see cref="FieldingCoefficients.FoulViewChaseSeconds"/> のファウルフライ
    /// (b) |方位角| ≤ 45° + <see cref="FieldingCoefficients.FoulViewPoleMarginDeg"/> で、両翼フェンスの距離より遠くへ飛ぶ打球
    /// のどちらかだけを守備ビューへ移す。それ以外は対決ビューのまま。
    /// </summary>
    /// <param name="landingAlongLineM">落下点のファウルライン方向の距離[m]（本塁から）。</param>
    public static FoulViewKind Classify(
        double bearingDeg, double landingAlongLineM, FoulChase? chase, FieldGeometry field, FieldingCoefficients coeff)
    {
        if (chase is { PointX: null } c && c.LateSeconds <= coeff.FoulViewChaseSeconds) return FoulViewKind.ChasedFly;
        var abs = Math.Abs(bearingDeg);
        var lineFence = bearingDeg >= 0 ? field.RightFenceM : field.LeftFenceM;
        if (abs > 45.0 && abs <= 45.0 + coeff.FoulViewPoleMarginDeg && landingAlongLineM >= lineFence)
            return FoulViewKind.BigFoul;
        // 線ぎわ（issue #3675・オーナー決定 2027-01-02）: 低い打球は角の内野手が、飛球は一番早い野手が追う。間に合わない飛球も、線ぎわなら見せる
        if (chase is not null && abs > 45.0 && abs <= 45.0 + coeff.FoulViewLineDeg) return chase.PointX is not null ? FoulViewKind.LineFoul : FoulViewKind.ChasedFly;
        return FoulViewKind.None;
    }

    /// <summary>落下点のファウルライン方向の距離[m]（ライン＝±45° への射影）。</summary>
    public static double AlongLine(double x, double z)
    {
        var r = Math.Sqrt(x * x + z * z);
        if (r < 1e-9) return 0;
        var off = Math.Abs(Math.Atan2(x, z)) - Math.PI / 4;
        return r * Math.Cos(off);
    }
}
