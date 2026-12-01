using System;

namespace KokoSim.Engine.Match.Timeline;

public static partial class TimelineBuilder
{
    /// <summary>塁を回る弧の制御点を、レッグの長さの何割だけ端点から出すか（出す向き＝出発側は塁間の向き・到着側は次の塁へ向かう向き）。</summary>
    private const double RoundBaseHandleFraction = 0.25;

    /// <summary>
    /// 塁（<paramref name="to"/>）を回って次の塁（<paramref name="next"/>）へ続く走者のレッグを、手前でふくらむ弧にする
    /// 制御点を返す（issue #1928・表示専用）。弧は出発側が塁間の向き・到着側が次の塁へ向かう向きの3次ベジェ＝
    /// 前のレッグの終端の向きと滑らかに繋がり、塁を踏んだ瞬間にはもう次の塁を向いている。
    /// 端点も時刻も動かさない（到達時刻は判定の時計＝回る損失はそこに入っている）。
    /// </summary>
    internal static TimelineCurve RoundingCurve(TimelinePoint from, TimelinePoint to, TimelinePoint next)
    {
        var len = Distance(from, to);
        var nextLen = Distance(to, next);
        if (len <= 1e-6 || nextLen <= 1e-6) return new TimelineCurve(from, to);
        var h = len * RoundBaseHandleFraction;
        var inX = (to.X - from.X) / len;
        var inZ = (to.Z - from.Z) / len;
        var outX = (next.X - to.X) / nextLen;
        var outZ = (next.Z - to.Z) / nextLen;
        return new TimelineCurve(
            new TimelinePoint(from.X + inX * h, from.Z + inZ * h),
            new TimelinePoint(to.X - outX * h, to.Z - outZ * h));
    }
}
