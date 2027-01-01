using System;
using System.Collections.Generic;
using KokoSim.Engine.Match.Field;

namespace KokoSim.Engine.Match.Timeline;

/// <summary>
/// 下がりながら捕った外野手の、次の送球の起点をそろえる（issue #3651・表示専用・乱数不使用の純関数）。
/// 捕った後に勢いのまま数歩運ぶ（<see cref="MoveProfile.RunOut"/>）ので、球は捕った場所でなく止まった場所から投げる。
/// 送球は捕球の後に別々の所（犠牲フライ・タッチアップ・返球）で積まれるため、絵のデータの仕上げで1か所にまとめて直す。
/// 投げ始め・着く時刻は変えない。
/// </summary>
public static class RunningCatchThrows
{
    /// <summary>すぐ投げるとき、投げ始めの何秒前までに止まるか・それでも運ぶ最短の秒。</summary>
    private const double StopBeforeThrowSeconds = 0.05, MinCarrySeconds = 0.30;

    public static PlayTimeline Apply(PlayTimeline t)
    {
        if (FindCarry(t) is not { } c) return t;
        var (stopAt, stop) = (c.StopAt, c.StopPoint);
        var moves = t.Moves;
        // 運び終わる前に投げるなら、捕った瞬間の速さのまま減速を早めて、投げ始めまでに止まる
        foreach (var b in t.Ball)
        {
            if (!IsNextBall(b, c)) continue;
            var until = Math.Max(c.CaughtAt + MinCarrySeconds, b.T0 - StopBeforeThrowSeconds);
            if (until >= stopAt - 1e-9) break;
            var k = (until - c.CaughtAt) / (stopAt - c.CaughtAt);
            (stopAt, stop) = (until, new TimelinePoint(c.BodyPoint.X + (stop.X - c.BodyPoint.X) * k, c.BodyPoint.Z + (stop.Z - c.BodyPoint.Z) * k));
            var m = new List<FielderMove>(moves);
            m[c.Index] = m[c.Index] with { T1 = stopAt, To = stop };
            moves = m;
            break;
        }
        List<BallSegment>? ball = null;
        for (var i = 0; i < t.Ball.Count; i++)
        {
            if (!IsNextBall(t.Ball[i], c)) continue;
            ball ??= new List<BallSegment>(t.Ball);
            ball[i] = t.Ball[i] with { From = stop };
        }
        return ball is null ? t : t with { Ball = ball, Moves = moves };
    }

    /// <summary>その外野手が、捕った場所から投げる（持って運ぶ）区間か。</summary>
    private static bool IsNextBall(BallSegment b, Found c)
        => b.Kind is BallSegmentKind.Throw or BallSegmentKind.Carry && b.T0 >= c.CaughtAt + 1e-6
            && Distance(b.From, c.CaughtPoint) <= 0.6 && (b.FromRole is not { } who || who == c.Role);

    internal readonly record struct Found(
        int Index, FieldPosition Role, double CaughtAt, double StopAt, TimelinePoint CaughtPoint, TimelinePoint BodyPoint, TimelinePoint StopPoint);

    /// <summary>下がりながら捕って運んだ区間。無ければ null。</summary>
    internal static Found? FindCarry(PlayTimeline t)
    {
        if (t.CatchMarginSeconds is not >= 0.0) return null;
        for (var i = 0; i < t.Moves.Count; i++)
        {
            var carry = t.Moves[i];
            if (carry.Profile != MoveProfile.RunOut || carry.Task != FielderTask.FieldBall) continue;
            foreach (var run in t.Moves)
                if (run.Role == carry.Role && run.Profile == MoveProfile.RunIn && Math.Abs(run.T1 - carry.T0) < 1e-6)
                    foreach (var b in t.Ball)
                        if (b.Kind == BallSegmentKind.Flight && Math.Abs(b.T1 - carry.T0) < 0.02)
                            return new Found(i, carry.Role, carry.T0, carry.T1, b.To, run.To, carry.To);
        }
        return null;
    }

    private static double Distance(TimelinePoint a, TimelinePoint b)
        => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));
}
