using System;
using System.Collections.Generic;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;

namespace KokoSim.Engine.Match.Timeline;

public static partial class TimelineBuilder
{
    /// <summary>二塁・三塁・本塁の悪送球の逸れ方の境目（issue #2327・表示専用）。縦の逸れ[cm]がこれより低いと手前で弾む。</summary>
    internal const double WildAtBaseShortHopBelowCm = -30.0;
    /// <summary>縦の逸れ[cm]がこれより高いと受け手の頭上を越える。間は横へ逸れる。</summary>
    internal const double WildAtBaseSailAboveCm = 45.0;

    /// <summary>判定が引いた逸れ（cm）から、塁への悪送球の逸れ方を決める（issue #2327・表示専用・決定論）。</summary>
    public static WildThrowStyle ClassifyWildAtBase(ThrowScatterModel.Scatter? scatter)
        => scatter is not { } s ? WildThrowStyle.Wide
            : s.VerticalCm < WildAtBaseShortHopBelowCm ? WildThrowStyle.ShortHop
            : s.VerticalCm > WildAtBaseSailAboveCm ? WildThrowStyle.Sail
            : WildThrowStyle.Wide;

    /// <summary>
    /// 塁（二塁・三塁・本塁）へ投げた送球を悪送球の絵に描き替える（issue #2327）。最後にその塁へ届く送球の区間を探し、
    /// 受け手（<paramref name="receiver"/>）が捕り損ねて球が後ろへ抜ける区間へ置き換える。球が塁（の脇）を通る時刻は元の送球の
    /// 到着時刻のまま＝判定の秒は変えない。判定イベント「エラー」をその時刻に立てる（テロップ「エラー」と失策した野手の印）。
    /// その塁へ届く送球が無ければ（送球を描いていない場面）何もしない。表示専用・乱数不使用。
    /// </summary>
    public static PlayTimeline AppendWildThrowAtBase(
        PlayTimeline timeline, FieldGeometry field, string baseName, FieldPosition receiver,
        ThrowScatterModel.Scatter? scatter, string runnerLabel)
    {
        var basePoint = BasePoint(field, baseName);
        var index = -1;
        for (var i = timeline.Ball.Count - 1; i >= 0; i--)
        {
            var s = timeline.Ball[i];
            if (s.Kind == BallSegmentKind.Throw && Distance(s.To, basePoint) < 1.0 && s.MissedBy is null) { index = i; break; }
        }
        if (index < 0) return timeline;

        var throwSeg = timeline.Ball[index];
        var len = Math.Max(1e-6, Distance(throwSeg.From, basePoint));
        var dur = Math.Max(1e-3, throwSeg.T1 - throwSeg.T0);
        var speed = len / dur;
        var d = new TimelinePoint((basePoint.X - throwSeg.From.X) / len, (basePoint.Z - throwSeg.From.Z) / len);
        // 進行方向の左（逸れの横が正）
        var left = new TimelinePoint(-d.Z, d.X);
        var side = scatter is { LateralCm: < 0 } ? new TimelinePoint(-left.X, -left.Z) : left;
        TimelinePoint Along(TimelinePoint p, TimelinePoint dir, double m) => new(p.X + dir.X * m, p.Z + dir.Z * m);

        var style = ClassifyWildAtBase(scatter);
        var tBase = throwSeg.T1;
        var segs = new List<BallSegment>();
        double deadAt;
        switch (style)
        {
            case WildThrowStyle.ShortHop:
            {
                // 塁の手前で弾み、受け手のグラブに当たって横へ転がる
                var bounce = Along(basePoint, d, -2.0);
                var glove = Along(basePoint, d, -0.3);
                var tBounce = tBase - 1.7 / speed;
                var deflect = new TimelinePoint(d.X * 0.5 + side.X * 0.85, d.Z * 0.5 + side.Z * 0.85);
                var rest = Along(glove, deflect, 6.0);
                deadAt = tBase + 6.0 / WildRollSpeedMps;
                segs.Add(throwSeg with
                {
                    T1 = tBounce, To = bounce, ToBase = null, ToRole = null,
                    Hops = new[] { new SegmentHop(0, 1, PlayTimelineAdapterReleaseHeight + PlayTimelineAdapterRise(tBounce - throwSeg.T0) * 0.5, PlayTimelineAdapterReleaseHeight) },
                });
                segs.Add(new BallSegment
                {
                    Kind = BallSegmentKind.Bounce, T0 = tBounce, T1 = tBase, From = bounce, To = glove,
                    ApexHeightM = WildShortHopApexM, Hops = new[] { new SegmentHop(0, 1.25, WildShortHopApexM) },
                    MissedBy = receiver, MissFraction = 1.0, WildThrow = style,
                });
                segs.Add(new BallSegment { Kind = BallSegmentKind.Roll, T0 = tBase, T1 = deadAt, From = glove, To = rest });
                break;
            }
            case WildThrowStyle.Sail:
            {
                // 受け手の頭上を越え、先に落ちて転がる
                var land = Along(basePoint, d, WildLandBeyondM);
                var tLand = tBase + WildLandBeyondM / speed;
                var rest = Along(basePoint, d, WildLandBeyondM + 6.0);
                deadAt = tLand + 6.0 / WildRollSpeedMps;
                var throwDist = Distance(throwSeg.From, land);
                segs.Add(throwSeg with
                {
                    T1 = tLand, To = land, ToBase = null, ToRole = null,
                    LaunchHeightM = PlayTimelineAdapterReleaseHeight, ApexHeightM = WildSailPassHeightM + 0.3,
                    PassFraction = len / throwDist, PassHeightM = WildSailPassHeightM,
                    MissedBy = receiver, MissFraction = len / throwDist, WildThrow = style,
                });
                segs.Add(new BallSegment { Kind = BallSegmentKind.Roll, T0 = tLand, T1 = deadAt, From = land, To = rest });
                break;
            }
            default:
            {
                // 塁の脇を抜けて後ろへ。受け手は手を伸ばすが届かない
                var passBy = Along(basePoint, side, WildWideOffsetM);
                var land = Along(passBy, d, WildLandBeyondM);
                var tLand = tBase + WildLandBeyondM / speed;
                var rest = Along(passBy, d, WildLandBeyondM + 6.0);
                deadAt = tLand + 6.0 / WildRollSpeedMps;
                var throwDist = Distance(throwSeg.From, land);
                var passU = Distance(throwSeg.From, passBy) / throwDist;
                segs.Add(throwSeg with
                {
                    T1 = tLand, To = land, ToBase = null, ToRole = null,
                    LaunchHeightM = PlayTimelineAdapterReleaseHeight,
                    ApexHeightM = PlayTimelineAdapterReleaseHeight + PlayTimelineAdapterRise(tBase - throwSeg.T0),
                    PassFraction = passU, PassHeightM = WildWidePassHeightM,
                    MissedBy = receiver, MissFraction = passU, WildThrow = style,
                });
                segs.Add(new BallSegment { Kind = BallSegmentKind.Roll, T0 = tLand, T1 = deadAt, From = land, To = rest });
                break;
            }
        }

        // 置き換える送球の後に積まれた、その塁から先の球（捕った後の持ち運び・転送）は描かない＝球は抜けている
        var ball = new List<BallSegment>(timeline.Ball.Count + 2);
        for (var i = 0; i < timeline.Ball.Count; i++)
        {
            if (i == index) { ball.AddRange(segs); continue; }
            var s = timeline.Ball[i];
            if (i > index && Distance(s.From, basePoint) < 1.0) continue;
            ball.Add(s);
        }

        var judgements = new List<JudgementEvent>(timeline.Judgements)
        {
            new() { Label = runnerLabel, T = tBase, Kind = JudgementKind.Error },
        };
        return timeline with
        {
            Ball = ball,
            Judgements = judgements,
            Duration = Math.Max(timeline.Duration, deadAt + 0.5),
        };
    }
}
