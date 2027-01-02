using System;
using System.Collections.Generic;
using KokoSim.Engine.Match.Field;

namespace KokoSim.Engine.Match.Timeline;

/// <summary>
/// 走りながら捕った外野手の、次の送球に合わせた仕上げ（issue #3651・表示専用・乱数不使用の純関数）。
/// 捕った後に勢いのまま数歩運ぶ（<see cref="MoveProfile.RunOut"/>）ので、球は捕った場所でなく止まった場所から投げる。
/// 運び終わる前に投げる打球（飛び出した走者を刺す送球は、捕って0.30秒後）は、走りながら捕らず、先に着いて止まって捕る
/// ＝全力で走ったまま捕って、0.3秒で止まって投げるのは人には無理。
/// 送球は捕球の後に別々の所（犠牲フライ・タッチアップ・返球）で積まれるため、絵のデータの仕上げで1か所にまとめて直す。
/// 捕る時刻と場所・投げ始め・着く時刻は変えない。
/// </summary>
public static class RunningCatchThrows
{
    /// <summary>投げ始めの何秒前までに運び終えるか・先に着いて待つ秒の上限（捕球の余裕がそれより短ければ、余裕のぶんだけ）。</summary>
    private const double StopBeforeThrowSeconds = 0.05, MaxWaitSeconds = 0.30;

    public static PlayTimeline Apply(PlayTimeline t)
    {
        if (FindCarry(t) is not { } c) return t;
        List<BallSegment>? ball = null;
        for (var i = 0; i < t.Ball.Count; i++)
        {
            if (!IsNextBall(t.Ball[i], c)) continue;
            if (t.Ball[i].T0 - StopBeforeThrowSeconds < c.StopAt) return WaitUnderIt(t, c);
            ball ??= new List<BallSegment>(t.Ball);
            ball[i] = t.Ball[i] with { From = c.StopPoint };
        }
        return ball is null ? t : t with { Ball = ball };
    }

    /// <summary>走りながら捕るのをやめ、捕球の余裕のぶんだけ先に着いて止まる形へ戻す。</summary>
    private static PlayTimeline WaitUnderIt(PlayTimeline t, Found c)
    {
        var moves = new List<FielderMove>(t.Moves.Count);
        for (var i = 0; i < t.Moves.Count; i++)
        {
            if (i == c.Index) continue;
            var m = t.Moves[i];
            if (m.Role == c.Role && m.Profile == MoveProfile.RunIn && Math.Abs(m.T1 - c.CaughtAt) < 1e-6)
                m = m with { T1 = c.CaughtAt - Math.Min(MaxWaitSeconds, t.CatchMarginSeconds ?? 0.0), Profile = MoveProfile.Trapezoid };
            moves.Add(m);
        }
        return t with { Moves = moves };
    }

    /// <summary>その外野手が、捕った場所から投げる（持って運ぶ）区間か。</summary>
    private static bool IsNextBall(BallSegment b, Found c)
        => b.Kind is BallSegmentKind.Throw or BallSegmentKind.Carry && b.T0 >= c.CaughtAt + 1e-6
            && Distance(b.From, c.CaughtPoint) <= 0.6 && (b.FromRole is not { } who || who == c.Role);

    internal readonly record struct Found(
        int Index, FieldPosition Role, double CaughtAt, double StopAt, TimelinePoint CaughtPoint, TimelinePoint BodyPoint, TimelinePoint StopPoint);

    /// <summary>走りながら捕って運んだ区間。無ければ null。</summary>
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
