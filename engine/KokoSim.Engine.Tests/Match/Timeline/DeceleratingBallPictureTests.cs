using System;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// 外野へ落ちた打球の絵の減速（issue #2278・表示専用）。飛行は着地の速さに、転がりは判定の一定減速
/// （<see cref="ExtraBaseResolver.RollPath.PositionAt"/>）に合わせて描く。端点と時刻は変えない。
/// </summary>
public sealed class DeceleratingBallPictureTests
{
    private static readonly TimelinePoint Land = new(-30, 80);
    private static readonly TimelinePoint Field = new(-36, 88);   // 着地点から 10m 先

    private static EndpointBallSegment Seg(BallSegment s) => EndpointBallSegment.From(s);

    private static double Along(PlaybackBall b, TimelinePoint from, TimelinePoint to)
    {
        var dx = to.X - from.X; var dz = to.Z - from.Z;
        var len = Math.Sqrt(dx * dx + dz * dz);
        return ((b.X - from.X) * dx + (b.Y - from.Z) * dz) / len;
    }

    [Fact]
    public void Roll_WithStartSpeed_MatchesTheJudgedConstantDeceleration()
    {
        // 判定の転がり: 初速 12.9 m/s・減速 2.60 m/s² で 10m 進むのにかかる秒で区間を作る。
        const double v0 = 12.9, a = 2.60, d = 10.0;
        var tEnd = (v0 - Math.Sqrt(v0 * v0 - 2 * a * d)) / a;
        var seg = Seg(new BallSegment
        {
            Kind = BallSegmentKind.Roll, T0 = 3.0, T1 = 3.0 + tEnd, From = Land, To = Field, StartSpeedMps = v0,
        });

        for (var i = 0; i <= 10; i++)
        {
            var t = tEnd * i / 10.0;
            var expected = v0 * t - 0.5 * a * t * t;
            Assert.Equal(expected, Along(seg.At(t), Land, Field), 6);
        }
    }

    [Fact]
    public void Flight_WithEndSpeed_LandsAtThatSpeed_AndKeepsEndpoints()
    {
        // 間のライナーの中央値: 平均 28.5 m/s で飛んで、着地の水平の速さは 22.3 m/s。
        var from = new TimelinePoint(0, 0);
        var to = new TimelinePoint(-50, 82);
        var dist = Math.Sqrt(50 * 50 + 82 * 82);
        var dur = dist / 28.5;
        var seg = Seg(new BallSegment
        {
            Kind = BallSegmentKind.Flight, T0 = 0.5, T1 = 0.5 + dur, From = from, To = to,
            ApexHeightM = 8, EndSpeedMps = 22.3,
        });

        Assert.Equal(0.0, Along(seg.At(0), from, to), 9);
        Assert.Equal(dist, Along(seg.At(dur), from, to), 9);
        Assert.Equal(0.0, seg.At(dur).H, 9);

        const double dt = 1e-4;
        var endSpeed = (Along(seg.At(dur), from, to) - Along(seg.At(dur - dt), from, to)) / dt;
        Assert.Equal(22.3, endSpeed, 1);
        var startSpeed = (Along(seg.At(dt), from, to) - Along(seg.At(0), from, to)) / dt;
        Assert.Equal(2 * 28.5 - 22.3, startSpeed, 1);
        // 途中は等速の絵より先にいる（前半が速い）
        Assert.True(Along(seg.At(dur / 2), from, to) > dist / 2);
    }

    [Fact]
    public void WithoutSpeeds_IsTheOldUniformPicture()
    {
        var seg = Seg(new BallSegment { Kind = BallSegmentKind.Roll, T0 = 0, T1 = 2, From = Land, To = Field });
        Assert.Equal(5.0, Along(seg.At(1.0), Land, Field), 9);
    }

    [Fact]
    public void SpeedsOutOfRange_AreClampedToUniformOrStop()
    {
        // 平均より遅い初速（加速になる）は等速、平均の2倍超（途中で止まる）は終わりで止まる形に収める。
        var slow = Seg(new BallSegment { Kind = BallSegmentKind.Roll, T0 = 0, T1 = 2, From = Land, To = Field, StartSpeedMps = 1.0 });
        Assert.Equal(5.0, Along(slow.At(1.0), Land, Field), 9);
        var fast = Seg(new BallSegment { Kind = BallSegmentKind.Roll, T0 = 0, T1 = 2, From = Land, To = Field, StartSpeedMps = 50.0 });
        Assert.Equal(7.5, Along(fast.At(1.0), Land, Field), 9);   // k=2: 2u − u² = 0.75
        Assert.Equal(10.0, Along(fast.At(2.0), Land, Field), 9);
    }

    [Fact]
    public void FlightWithHomeRunPassPoint_StaysUniform()
    {
        var from = new TimelinePoint(0, 0);
        var to = new TimelinePoint(0, 120);
        var seg = Seg(new BallSegment
        {
            Kind = BallSegmentKind.Flight, T0 = 0, T1 = 4, From = from, To = to, ApexHeightM = 30,
            PassFraction = 0.8, PassHeightM = 4, EndSpeedMps = 20,
        });
        Assert.Equal(60.0, Along(seg.At(2.0), from, to), 9);
    }
}
