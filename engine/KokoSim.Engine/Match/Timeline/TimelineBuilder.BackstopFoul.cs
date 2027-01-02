using System;
using System.Collections.Generic;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Pitching;

namespace KokoSim.Engine.Match.Timeline;

public static partial class TimelineBuilder
{
    /// <summary>守備ビューで見せる範囲: 真後ろからの左右[m]と、当たる高さの上限・下限[m]（上限7m＝1試合 約1.5球）。</summary>
    private const double NetHalfWidthM = 9.0, NetTopM = 7.0, NetBottomM = 1.5;
    /// <summary>網で止まった球が、手前へ戻って落ちる距離[m]と、落ちたあと弾んで転がる距離[m]・秒。</summary>
    private const double NetDropBackM = 1.3, NetRollM = 1.6, NetRollSeconds = 0.9;
    /// <summary>守備ビューで見せるとき、網に当たってから見せておく秒。</summary>
    private const double NetWatchSeconds = 0.75;
    /// <summary>「ファール」を出すまで（打ってから[s]）。</summary>
    private const double NetCallSeconds = 0.20;

    /// <summary>ファウルが、バックネット（本塁の <see cref="FieldGeometry.BackstopM"/> 後ろの弧）へ直接当たる時刻と点。当たらなければ null。</summary>
    private static (double Seconds, Vector3D At)? BackstopHitOf(BattedBall ball, Aerodynamics aero, FieldGeometry field)
    {
        if (ball.InitialVelocity().Z >= -1.0) return null;
        var g = BallisticIntegrator.IntegrateToGround(ball.ContactPoint(), ball.InitialVelocity(), ball.SpinVector(), aero, fenceDistanceM: field.BackstopM, wind: field.Wind);
        if (!g.CrossedFence) return null;
        var p = g.FenceCrossPosition;
        return p.Z < 0 && Math.Abs(p.X) <= NetHalfWidthM && p.Y is >= NetBottomM and <= NetTopM ? (g.FenceCrossSeconds, p) : null;
    }

    /// <summary>真後ろへ上がって網に当たるファウル（issue #3675・表示専用）。網で止まって落ちる。捕手は動かない（振り向くのは 3D の側。オーナー指摘 2027-01-02「反応が速すぎるので、後ろを向くくらいに」）。</summary>
    private static PlayTimeline BuildBackstopFoul(BattedBall ball, (double Seconds, Vector3D At) hit, FieldGeometry field, FoulRunners held)
    {
        var at = new TimelinePoint(hit.At.X, hit.At.Z); var r = Math.Sqrt(at.X * at.X + at.Z * at.Z);
        TimelinePoint In(double m) => new(at.X * (1 - m / r), at.Z * (1 - m / r));
        double hitAt = ContactAt + hit.Seconds, fall = Math.Sqrt(2 * hit.At.Y / 9.8), landAt = hitAt + fall, stopAt = landAt + NetRollSeconds;
        var segments = new List<BallSegment>
        {
            new() { Kind = BallSegmentKind.Pitch, T0 = ContactAt - PitchDuration, T1 = ContactAt, From = Mound, To = Home },
            new() { Kind = BallSegmentKind.Flight, T0 = ContactAt, T1 = hitAt, From = Home, To = at, LaunchHeightM = ball.ContactHeightM, EndHeightM = hit.At.Y },
            new() { Kind = BallSegmentKind.Flight, T0 = hitAt, T1 = landAt, From = at, To = In(NetDropBackM), LaunchHeightM = hit.At.Y, EndHeightM = 0.0 },
            new()
            {
                Kind = BallSegmentKind.Roll, T0 = landAt, T1 = stopAt, From = In(NetDropBackM), To = In(NetDropBackM + NetRollM),
                Hops = new[] { new SegmentHop(0.0, 0.45, 0.35), new SegmentHop(0.45, 0.70, 0.09) },
            },
        };
        var duration = Math.Min(landAt, hitAt + NetWatchSeconds) + 0.15;
        var call = ContactAt + NetCallSeconds;
        return new PlayTimeline
        {
            Duration = duration, Result = "ファウル", ResolvedAt = call, FielderStarts = StandardStarts(), Ball = segments, Moves = Array.Empty<FielderMove>(),
            Runners = held.Legs(field, foulKnownAt: call, duration),
            Captions = new[] { new TimelineCaption(ContactAt + 0.01, "ファウル！") }, Judgements = new[] { new JudgementEvent { Label = "打", T = call, Kind = JudgementKind.Foul } },
            FoulView = FoulViewKind.Backstop, BackstopHit = (hitAt, at, hit.At.Y), ExitSpeedKmh = ball.ExitVelocityKmh,
        };
    }
}
