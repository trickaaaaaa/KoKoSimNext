using System;
using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// 外野からの長い送球のワンバウンドの絵（issue #2329・案B）。届く時刻（区間の T0/T1）と終点は変えず、
/// ノーバウンドで描くと頂点が 4m を超える送球だけ、受け手の手前で一度弾ませる。表示専用。
/// </summary>
public sealed class OneHopThrowPictureTests
{
    // 右翼の定位置あたり（本塁から約75m）から本塁への送球
    private static readonly TimelinePoint Right = new(53.0, 53.0);
    private static readonly TimelinePoint Home = new(0.0, 0.0);

    private static EndpointBallSegment Throw(TimelinePoint from, TimelinePoint to, double seconds, ThrowScatterModel.Scatter? scatter = null)
        => EndpointBallSegment.From(new BallSegment
        {
            Kind = BallSegmentKind.Throw, T0 = 0, T1 = seconds, From = from, To = to, ThrowScatter = scatter,
        });

    [Fact]
    public void SlowLongThrow_BouncesOnceBeforeTheReceiver_AndIsCaughtChestHigh()
    {
        // 75m を 2.2 秒（ノーバウンドなら頂点 1.7＋5.9＝7.6m）
        var seg = Throw(Right, Home, 2.2);
        Assert.NotNull(seg.OneHopThrow);
        var start = seg.At(0.0); var end = seg.At(2.2);
        Assert.Equal(EndpointBallSegment.ThrowReleaseHeightM, start.H, 6);
        Assert.Equal(EndpointBallSegment.ScatterCatchHeightM, end.H, 6);
        Assert.Equal(0.0, end.X, 6); Assert.Equal(0.0, end.Y, 6);

        // 途中で一度だけ地面に着き、そこは受け手の手前 12m
        var samples = Enumerable.Range(0, 2201).Select(i => seg.At(i / 1000.0)).ToArray();
        var lowest = samples.Skip(10).Take(2150).MinBy(b => b.H)!;
        Assert.True(lowest.H < 0.02, $"弾んでいない（最低 {lowest.H:F2}m）");
        Assert.Equal(EndpointBallSegment.OneHopProfile.BounceBeforeM, Math.Sqrt(lowest.X * lowest.X + lowest.Y * lowest.Y), 0);

        // 山なりは低くなる（ノーバウンドの 7.6m より明らかに低く、4m 以下）
        Assert.True(samples.Max(b => b.H) <= EndpointBallSegment.OneHopApexThresholdM, $"頂点 {samples.Max(b => b.H):F2}m");
    }

    [Fact]
    public void StrongArm_StaysOnTheFly()
    {
        // 75m を 1.3 秒（ノーバウンドで頂点 1.7＋2.07＝3.8m ≦ 4m）＝強肩は従来の放物線1本
        var seg = Throw(Right, Home, 1.3);
        Assert.Null(seg.OneHopThrow);
        Assert.Equal(EndpointBallSegment.ThrowReleaseHeightM + EndpointBallSegment.ThrowRiseM(1.3), seg.At(0.65).H, 6);
    }

    [Fact]
    public void ShortInfieldThrow_IsNeverBounced_EvenWhenSlow()
    {
        // 遊撃→一塁 38m を 1.5 秒（頂点 4.5m）。40m 未満の送球は役割によらず弾ませない
        var seg = Throw(new TimelinePoint(-10.0, 33.0), new TimelinePoint(19.4, 19.4), 1.5);
        Assert.Null(seg.OneHopThrow);
    }

    private static EndpointBallSegment RoleThrow(TimelinePoint from, TimelinePoint to, double seconds,
        FieldPosition fromRole, FieldPosition toRole, string? toBase = null)
        => EndpointBallSegment.From(new BallSegment
        {
            Kind = BallSegmentKind.Throw, T0 = 0, T1 = seconds, From = from, To = to,
            FromRole = fromRole, ToRole = toRole, ToBase = toBase,
        });

    [Theory]
    [InlineData(FieldPosition.ThirdBase)]
    [InlineData(FieldPosition.Shortstop)]
    [InlineData(FieldPosition.SecondBase)]
    public void InfielderToFirst_IsNeverBounced_EvenPast40mAndSlow(FieldPosition thrower)
    {
        // 三遊間の深い位置→一塁 43m を 1.6 秒（ノーバウンドなら頂点 約5m＝距離・高さの条件は満たす）。
        // 位置が条件を満たしても、内野手から一塁への送球は弾ませない（issue #2368 指摘4）
        var seg = RoleThrow(new TimelinePoint(-22.0, 33.0), new TimelinePoint(19.4, 19.4), 1.6,
            thrower, FieldPosition.FirstBase, "first");
        Assert.True(Math.Sqrt(Math.Pow(41.4, 2) + Math.Pow(13.6, 2)) >= EndpointBallSegment.OneHopMinThrowM);
        Assert.True(EndpointBallSegment.ThrowReleaseHeightM + EndpointBallSegment.ThrowRiseM(1.6) > EndpointBallSegment.OneHopApexThresholdM);
        Assert.Null(seg.OneHopThrow);
    }

    [Theory]
    [InlineData(FieldPosition.SecondBase, FieldPosition.Catcher, "home")]
    [InlineData(FieldPosition.Shortstop, FieldPosition.Catcher, "home")]
    [InlineData(FieldPosition.SecondBase, FieldPosition.ThirdBase, "third")]
    public void RelayFromAnInfielder_BouncesLikeAnOutfieldThrow(FieldPosition thrower, FieldPosition receiver, string toBase)
    {
        // 外野から受けた中継（二塁手・遊撃手→捕手／三塁手。40〜64m）は一塁行きでないので従来どおり弾む（オーナー決定・案B）
        var seg = RoleThrow(new TimelinePoint(20.0, 40.0), Home, 2.0, thrower, receiver, toBase);
        Assert.NotNull(seg.OneHopThrow);
    }

    [Theory]
    [InlineData(FieldPosition.LeftField)]
    [InlineData(FieldPosition.CenterField)]
    [InlineData(FieldPosition.RightField)]
    public void OutfielderToFirst_StillBounces(FieldPosition thrower)
    {
        var seg = RoleThrow(Right, new TimelinePoint(19.4, 19.4), 2.0, thrower, FieldPosition.FirstBase, "first");
        Assert.NotNull(seg.OneHopThrow);
    }

    [Fact]
    public void ShortHopScatter_KeepsItsOwnPicture()
    {
        var seg = Throw(Right, Home, 2.2, new ThrowScatterModel.Scatter(0, -45));
        Assert.True(seg.ScatterIsShortHop);
        Assert.Null(seg.OneHopThrow);
    }

    [Fact]
    public void ScatteredLongThrow_EndsAtTheScatteredCatchPoint()
    {
        var seg = Throw(Right, Home, 2.2, new ThrowScatterModel.Scatter(40, 25));
        Assert.NotNull(seg.OneHopThrow);
        var end = seg.At(2.2);
        Assert.Equal(EndpointBallSegment.ScatterCatchHeightM + 0.25, end.H, 6);
        var (ox, oy) = seg.ScatterEndOffset();
        Assert.Equal(ox, end.X, 6); Assert.Equal(oy, end.Y, 6);
    }

    [Fact]
    public void BounceTakesMoreTimeThanDistance_BecauseTheBallSlowsAfterTheBounce()
    {
        var hop = EndpointBallSegment.OneHopProfile.For(75.0, EndpointBallSegment.ScatterCatchHeightM);
        Assert.Equal(1 - 12.0 / 75.0, hop.BounceDistFraction, 9);
        Assert.True(hop.BounceTimeFraction < hop.BounceDistFraction);
        // 弾んだ後の水平の速さ ÷ 弾む前 ＝ 0.6
        var before = hop.BounceDistFraction / hop.BounceTimeFraction;
        var after = (1 - hop.BounceDistFraction) / (1 - hop.BounceTimeFraction);
        Assert.Equal(EndpointBallSegment.OneHopProfile.ReboundSpeedRatio, after / before, 9);
    }
}
