using System;
using System.Collections.Generic;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Pitching;

namespace KokoSim.Engine.Match.Timeline;

public static partial class TimelineBuilder
{
    /// <summary>線ぎわのファウルで、球をどこまで描くか（本塁からの距離[m]と、打ってからの秒）。</summary>
    private const double LineFoulEndRangeM = 62.0, LineFoulEndSeconds = 3.0;
    /// <summary>塁審が判定を示すまで（ベースの横を通って[s]）と、判定のあと守備ビューに残す秒。</summary>
    private const double LineFoulCallSeconds = 0.20, LineFoulAfterCallSeconds = 1.1;
    /// <summary>とても間に合わない線ぎわの飛球を、落ちてから何秒追うか。</summary>
    private const double ChasedFlyQuitSeconds = 0.3;
    /// <summary>届かない野手が、球に抜かれてから追うのをやめるまで[s]と、持ち場へ戻る速さ[m/s]。</summary>
    private const double LineFoulQuitSeconds = 0.35, LineFoulWalkMps = 1.5;
    /// <summary>打者走者が走り出すまで[s]・走る速さ[m/s]・判定を見て止まるまで[s]。</summary>
    private const double LineFoulBatterStartSeconds = 0.10, LineFoulBatterMps = 6.6, LineFoulBatterStopSeconds = 0.45;

    /// <summary>時刻 <paramref name="seconds"/> の球の場所（最初に弾むまでは、着地点へまっすぐ）。</summary>
    private static (double X, double Z) PathPointAt(BouncePath path, in BallisticIntegrator.GroundResult ground, double seconds)
    {
        if (seconds >= ground.HangTimeSeconds) { var q = path.PositionAt(seconds); return (q.X, q.Z); }
        var k = seconds / ground.HangTimeSeconds; return (ground.LandingPosition.X * k, ground.LandingPosition.Z * k);
    }

    /// <summary>
    /// 三塁線・一塁線のすぐ外を抜けるファウル（issue #3675・表示専用）。線の内側を抜けるゴロと同じ弾みで転がし、角の内野手が追い、打者は一塁へ走る。
    /// 球がベースの横を通って塁審が示すまで、フェアかファウルか分からない。判定・乱数には触れない。
    /// </summary>
    private static PlayTimeline BuildLineFoul(
        BattedBall ball, BallisticIntegrator.GroundResult ground, FieldingCoefficients coeff, FieldGeometry field, FoulChase chase, FoulRunners held)
    {
        var path = BouncePath.Compute(ground.LandingPosition, ground.LandingVelocity, ground.HangTimeSeconds, coeff, IrregularBounce.None);
        var endSeconds = Math.Min(FoulView.SecondsAtRange(path, ground, LineFoulEndRangeM) ?? LineFoulEndSeconds, LineFoulEndSeconds);
        var passBase = FoulView.SecondsAtRange(path, ground, field.BaseDistanceM) ?? endSeconds;
        var point = new TimelinePoint(chase.PointX!.Value, chase.PointZ!.Value);
        // 弾んだ後の球に間に合うなら、ファウルでも捕る（弾む前に捕ればアウト＝判定と食い違うので、絵では捕らせない）
        var caught = chase.ReachSeconds < chase.HangSeconds - 0.05 && chase.HangSeconds > ground.HangTimeSeconds;
        var stop = caught ? chase.HangSeconds : Math.Max(endSeconds, passBase);
        var at = PathPointAt(path, ground, stop); var to = caught ? point : new TimelinePoint(at.X, at.Z);
        // 球は弾むたびに遅くなる。ベースの横を通る時刻が合うように、始まりの速さを決める（等速で描くと、判定の時刻にまだベースへ着いていない）
        double whole = Distance(Home, to), u = Math.Min(passBase, stop) / stop, p = Math.Min(1.0, field.BaseDistanceM / whole);
        double? startMps = u is > 0.05 and < 0.95 ? Math.Clamp((p - u * u) / (u - u * u), 1.0, 2.0) * whole / stop : null;

        var hops = new List<SegmentHop> { new(0.0, Math.Min(1.0, ground.HangTimeSeconds / stop), Math.Max(ground.ApexHeightM, ball.ContactHeightM), ball.ContactHeightM) };
        foreach (var h in path.Hops) if (h.T0 < stop - 1e-6) hops.Add(new SegmentHop(h.T0 / stop, Math.Min(1.0, (h.T0 + h.DurationSeconds) / stop), h.ApexHeightM));
        var segments = new List<BallSegment>
        {
            new() { Kind = BallSegmentKind.Pitch, T0 = ContactAt - PitchDuration, T1 = ContactAt, From = Mound, To = Home },
            new() { Kind = BallSegmentKind.Roll, T0 = ContactAt, T1 = ContactAt + stop, From = Home, To = to, ApexHeightM = path.MaxBounceApexM, Hops = hops, StartSpeedMps = startMps },
        };

        var call = ContactAt + Math.Min(passBase, stop) + LineFoulCallSeconds;
        var duration = Math.Max(call + LineFoulAfterCallSeconds, ContactAt + Math.Min(stop, chase.HangSeconds + 0.9));
        var starts = new Dictionary<FieldPosition, TimelinePoint>(StandardStarts()) { [chase.Role] = new(chase.StartX, chase.StartZ) };
        var from = new TimelinePoint(chase.StartX, chase.StartZ);
        // 届かないときは、球の線へ入らず自分の側で見送る（抜けるゴロを追う内野手と同じ）
        var gap = Distance(from, point); var target = caught || gap < 1e-6 ? point
            : new TimelinePoint(point.X + (from.X - point.X) * Math.Min(1.0, ChaseLateralOffsetM / gap), point.Z + (from.Z - point.Z) * Math.Min(1.0, ChaseLateralOffsetM / gap));
        var moves = new List<FielderMove>();
        double go = ContactAt + chase.StartSeconds, quit = ContactAt + Math.Max(caught ? chase.ReachSeconds : chase.HangSeconds + LineFoulQuitSeconds, chase.StartSeconds + 0.35);
        if (!caught)
        {   // 球が行ってしまうまでに走れる所まで追う
            var far = Distance(from, target); var can = 0.5 * coeff.InfielderAccelMps2 * (quit - go) * (quit - go);
            if (can < far) target = new TimelinePoint(from.X + (target.X - from.X) * can / far, from.Z + (target.Z - from.Z) * can / far);
        }
        if (Distance(from, target) >= 0.3)
        {
            moves.Add(new FielderMove { Role = chase.Role, T0 = go, T1 = quit, To = target, Task = caught ? FielderTask.FieldBall : FielderTask.Chase });
            // 判定を見たら、持ち場へ歩いて戻る
            var back = Math.Max(quit + 0.35, call + 0.30);
            if (!caught && duration > back + 0.3)
            {
                var k = Math.Min(1.0, (duration - back) * LineFoulWalkMps / Distance(from, target));
                moves.Add(new FielderMove { Role = chase.Role, T0 = back, T1 = duration, To = new TimelinePoint(target.X + (from.X - target.X) * k, target.Z + (from.Z - target.Z) * k), Task = FielderTask.Chase });
            }
        }

        // 打者は一塁へ走り出し、判定を見て止まって歩いて戻る
        var runners = held.Legs(field, foulKnownAt: call, duration);
        double t0 = ContactAt + LineFoulBatterStartSeconds, t1 = Math.Min(call + LineFoulBatterStopSeconds, t0 + field.BaseDistanceM * 0.95 / LineFoulBatterMps);
        var first = BasePoint(field, "first"); TimelinePoint Toward(double m) => new(Home.X + (first.X - Home.X) * m / field.BaseDistanceM, Home.Z + (first.Z - Home.Z) * m / field.BaseDistanceM);
        var ran = (t1 - t0) * LineFoulBatterMps;
        runners.Add(new RunnerLeg { Label = "打", T0 = t0, T1 = t1, From = Home, To = Toward(ran), OutAtEnd = false });
        if (duration > t1 + 0.2) runners.Add(new RunnerLeg { Label = "打", T0 = t1 + 0.15, T1 = duration, From = Toward(ran), To = Toward(Math.Max(0.0, ran - (duration - t1 - 0.15) * RoundFirstWalkBackMps)), WalkBack = true });

        return new PlayTimeline
        {
            Duration = duration, Result = "ファウル", ResolvedAt = call, FielderStarts = starts, Ball = segments, Moves = moves, Runners = runners,
            // 最初の字幕は当たった直後に置く（守備ビューはこの時刻から始まる）
            Captions = new[] { new TimelineCaption(ContactAt + 0.01, chase.PointX < 0 ? "三塁線！" : "一塁線！"), new TimelineCaption(call, "ファウル！") },
            Judgements = new[] { new JudgementEvent { Label = "打", T = call, Kind = JudgementKind.Foul } },
            FoulView = FoulViewKind.LineFoul, NearMissBy = caught ? null : chase.Role, ExitSpeedKmh = ball.ExitVelocityKmh,
        };
    }
}
