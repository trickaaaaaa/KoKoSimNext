using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// ゴロ系の打球を、エンジンの実際の弾み列どおりの高さで描く（issue #759・表示専用）。
/// 従来は「バウンド」分類が決め打ちの3山、「ゴロ」分類は高さ0の地這いだった。
/// </summary>
public class GroundHopPlaybackTests
{
    private static FieldingPlay Resolve(double exitMps, double launchDeg, double bearingDeg)
    {
        var field = new FieldGeometry();
        var coeff = new FieldingCoefficients { ErrorBaseProb = 0, IrregularBounceProb = 0 };
        return FieldingResolver.ResolveDetailed(
            new BattedBall { ExitVelocityMps = exitMps, LaunchAngleDeg = launchDeg, BearingDeg = bearingDeg },
            field, new Aerodynamics(), BatterAttributes.LeagueAverage, field.StandardAlignment(), coeff,
            new Xoshiro256Random(42));
    }

    private static EndpointBallSegment GroundSegment(FieldingPlay play)
    {
        var field = new FieldGeometry();
        var tl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));
        var seg = Assert.Single(tl.Ball, b => b.Kind is BallSegmentKind.Roll or BallSegmentKind.Bounce);
        Assert.NotNull(seg.Hops);
        return EndpointBallSegment.From(seg);
    }

    private static double MaxHeight(EndpointBallSegment seg, double fromU = 0.0)
    {
        var dur = seg.T1 - seg.T0;
        var max = 0.0;
        for (var i = (int)(fromU * 2000); i <= 2000; i++) max = Math.Max(max, seg.At(dur * i / 2000.0).H);
        return max;
    }

    [Fact]
    public void Chopper_IsDrawnAtItsRealBounceApex()
    {
        // 強く叩きつけた打球＝高いバウンド
        var play = Resolve(exitMps: 40.0, launchDeg: -35.0, bearingDeg: -15.0);
        Assert.Equal(BattedBallClass.Bouncer, play.Class);
        Assert.False(play.ThroughInfield);
        Assert.True(play.BounceApexHeightM >= 2.0, $"頂点 {play.BounceApexHeightM:F2}m");

        var seg = GroundSegment(play);
        var landU = play.HangTimeSeconds / play.GroundPathCatchSeconds!.Value;
        // 最初の接地のあとの最高点 ≒ エンジンの最大バウンド頂点（サンプリング誤差 2%）
        Assert.InRange(MaxHeight(seg, landU), play.BounceApexHeightM * 0.98, play.BounceApexHeightM * 1.001);
    }

    [Fact]
    public void Grounder_IsNoLongerFlatOnTheGround_ButStartsAtTheBat()
    {
        var play = Resolve(exitMps: 38.0, launchDeg: -6.0, bearingDeg: -20.0);
        Assert.Equal(BattedBallClass.Grounder, play.Class);
        Assert.False(play.ThroughInfield);
        var seg = GroundSegment(play);

        // 打点の高さから始まる（従来の地這いは 0）
        Assert.Equal(play.LaunchHeightM, seg.At(0).H, 3);
        Assert.True(play.LaunchHeightM > 0.3);
        // 着地後も小さく弾む（ゴロ分類＝頂点 1.2m 未満）
        var landU = play.HangTimeSeconds / play.GroundPathCatchSeconds!.Value;
        var afterLanding = MaxHeight(seg, landU + 1e-3);
        Assert.InRange(afterLanding, 0.01, 1.2);
    }

    [Fact]
    public void HopHeight_ReachesApex_AndTouchesDownAtBothEnds()
    {
        var hops = new[] { new SegmentHop(0.0, 0.2, 1.5, 1.0), new SegmentHop(0.2, 0.6, 3.0) };
        Assert.Equal(1.0, EndpointBallSegment.HopHeight(hops, 0.0), 6);
        Assert.Equal(0.0, EndpointBallSegment.HopHeight(hops, 0.2), 6);
        Assert.Equal(3.0, EndpointBallSegment.HopHeight(hops, 0.4), 6); // 始点0の山は中央が頂点
        Assert.Equal(0.0, EndpointBallSegment.HopHeight(hops, 0.8), 6); // 山の後は転がり
        var peak = 0.0;
        for (var i = 0; i <= 1000; i++) peak = Math.Max(peak, EndpointBallSegment.HopHeight(hops, 0.2 * i / 1000));
        Assert.InRange(peak, 1.499, 1.5001); // 打点1.0mから頂点1.5mを通る
    }

    /// <summary>高く弾んで内野を抜けた打球（issue #3613）: 計算した弾みのとおりに描き、抜けたあとは弾むたびに低くなって、拾う所では地面にある。</summary>
    [Fact]
    public void ThroughInfield_FollowsTheComputedBounces_ThenRolls()
    {
        int seen = 0;
        foreach (var (play, hit, roll) in ThroughBalls())
        {
            seen++;
            var from = play.GroundRollFrom!.Value;
            // 2本がつながり、終わりは判定の回収点・回収時刻のまま
            Assert.Equal(TimelineBuilder.ContactAt + from.Seconds, hit.T1, 9);
            Assert.Equal(hit.T1, roll.T0, 9);
            Assert.Equal(TimelineBuilder.ContactAt + play.FieldedAtSeconds!.Value, roll.T1, 9);
            var end = roll.At(roll.T1 - roll.T0);
            Assert.Equal(play.FieldedX!.Value, end.X, 6);
            Assert.Equal(play.FieldedZ!.Value, end.Y, 6);
            Assert.Equal(0.0, end.H, 6);

            // 高さは計算した弾みと同じ（転がり始めてからは、拾う所で地面に着くよう最後の弾みだけ短くなる）
            for (var t = play.HangTimeSeconds; t < play.FieldedAtSeconds.Value; t += 0.02)
            {
                var drawn = t < from.Seconds ? hit.At(t).H : roll.At(t - from.Seconds).H;
                var real = play.GroundHops!.Where(h => t >= h.T0 && t < h.T0 + h.DurationSeconds).Select(h => h.HeightAt(t - h.T0)).FirstOrDefault();
                if (t < from.Seconds) Assert.Equal(real, drawn, 2);
                else Assert.True(drawn <= real + 0.01, $"{t:F2}秒: 計算{real:F2}m より高い{drawn:F2}m");
            }
        }
        Assert.True(seen > 10, $"前提: 抜けた打球が足りない（{seen}）");
    }

    /// <summary>抜けたあとの弾みは、いちばん高い弾みの4分の1より低い（以前の決め打ちは、外野でも半分の高さで跳ねていた）。</summary>
    [Fact]
    public void ThroughInfield_DoesNotBounceHighInTheOutfield()
    {
        foreach (var (play, _, roll) in ThroughBalls())
            Assert.True(MaxHeight(roll) <= play.BounceApexHeightM * 0.25, $"頂点{play.BounceApexHeightM:F2}m の打球が、抜けたあとも{MaxHeight(roll):F2}m 跳ねる");
    }

    /// <summary>抜けたあとの転がりは、だんだん遅くなる（弾みがあっても等速に戻らない）。</summary>
    [Fact]
    public void ThroughInfield_SlowsDownWhileRolling()
    {
        var withHops = 0;
        foreach (var (_, _, roll) in ThroughBalls())
        {
            var dur = roll.T1 - roll.T0;
            if (dur < 0.5) continue;
            double Step(double a, double b) { var p = roll.At(a * dur); var q = roll.At(b * dur); return Math.Sqrt((p.X - q.X) * (p.X - q.X) + (p.Y - q.Y) * (p.Y - q.Y)); }
            Assert.True(Step(0.0, 0.2) > Step(0.8, 1.0) * 1.02, "転がりが等速のまま");
            if (MaxHeight(roll) > 0.02) withHops++;
        }
        Assert.True(withHops > 0, "前提: 弾みながら転がる打球がある");
    }

    /// <summary>ゴロで内野を抜けた打球は、従来どおり本塁から拾う所まで1本で地を這う（あと一歩で届かない滑り込みの絵が、この速さに合わせてある）。</summary>
    [Fact]
    public void GrounderThroughInfield_StillRollsInOnePiece()
    {
        var field = new FieldGeometry();
        var seen = 0;
        for (var exit = 30.0; exit <= 48.0; exit += 2.0)
        for (var launch = -8.0; launch <= 8.0; launch += 1.0)
        foreach (var bearing in new[] { -44.0, -32.0, -24.0, -20.0, -16.0, -12.0, -8.0 })
        {
            var play = Resolve(exit, launch, bearing);
            if (!play.ThroughInfield || play.Class != BattedBallClass.Grounder || play.ErrorKind is not null || play.Carom is not null) continue;
            var tl = TimelineBuilder.BuildBattedBall(
                play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));
            var seg = Assert.Single(tl.Ball, b => b.Kind is BallSegmentKind.Roll or BallSegmentKind.Bounce);
            Assert.Null(seg.Hops);
            seen++;
        }
        Assert.True(seen > 5, $"前提: 抜けたゴロが足りない（{seen}）");
    }

    private static IEnumerable<(FieldingPlay Play, EndpointBallSegment Hit, EndpointBallSegment Roll)> ThroughBalls()
    {
        var field = new FieldGeometry();
        for (var exit = 34.0; exit <= 52.0; exit += 1.0)
        for (var launch = -44.0; launch <= -12.0; launch += 2.0)
        foreach (var bearing in new[] { -32.0, -20.0, -12.0, 0.0, 6.0, 24.0 })
        {
            var play = Resolve(exit, launch, bearing);
            if (!play.ThroughInfield || play.Class != BattedBallClass.Bouncer || play.ErrorKind is not null || play.Carom is not null) continue;
            var tl = TimelineBuilder.BuildBattedBall(
                play, field.StandardAlignment(), field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));
            var ground = tl.Ball.Where(b => b.Kind is BallSegmentKind.Roll or BallSegmentKind.Bounce).ToList();
            if (ground.Count == 1)
            {
                // 弾み終わった所で外野手がそのまま拾う: 1本のまま、計算した弾みで描き、拾う所では地面にある
                var whole = EndpointBallSegment.From(ground[0]);
                Assert.NotNull(ground[0].Hops);
                Assert.Equal(0.0, whole.At(whole.T1 - whole.T0).H, 6);
                continue;
            }
            Assert.Equal(2, ground.Count);
            yield return (play, EndpointBallSegment.From(ground[0]), EndpointBallSegment.From(ground[1]));
        }
    }
}
