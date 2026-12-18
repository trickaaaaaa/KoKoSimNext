using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// 本塁のタッチの間に合わなかった生還に「セーフ」を出す（issue #2303・案A）。本塁はタッチプレー＝球が先に着いても
/// タッチ（0.45秒）が済む前に走者が踏めばセーフ。その絵は際どいのに「際どい」の旗が立たず、セーフが出なかった。
/// 表示専用＝判定・試合結果は変えない。
/// </summary>
public sealed class HomeTagSafeCallTests
{
    private static readonly TimelinePoint Home = new(0, 0);
    private static readonly TimelinePoint Third = new(-19.4, 19.4);

    private static PlayTimeline Play(double runnerArrive, double throwArrive, bool outAtEnd = false, bool closeCall = false)
        => new()
        {
            Duration = runnerArrive + 2, Result = "ライト前ヒット", ResolvedAt = runnerArrive,
            Ball = new List<BallSegment>
            {
                new() { Kind = BallSegmentKind.Throw, T0 = throwArrive - 1.5, T1 = throwArrive, From = new(30, 60), To = new(0, 0.6) },
            },
            Runners = new List<RunnerLeg>
            {
                new() { Label = "走2", T0 = runnerArrive - 3.5, T1 = runnerArrive, From = Third, To = Home,
                        OutAtEnd = outAtEnd, CloseCall = closeCall },
            },
        };

    [Fact]
    public void BallFirst_RunnerBeatsTheTag_ShowsSafe()
    {
        var play = PlayTimelineAdapter.ToPlaybackPlay(Play(runnerArrive: 7.5, throwArrive: 7.25));

        var j = Assert.Single(play.Judgements);
        Assert.Equal(JudgementKind.Safe, j.Kind);
        Assert.True(j.CloseCall);
        Assert.Equal("走2", j.Label);
        Assert.True(play.Runners.Single().Segs.Single().CloseCall);

        var shown = PlaybackEvaluator.JudgementAt(play, 7.6, 0.6);
        Assert.NotNull(shown);
        Assert.Equal(JudgementKind.Safe, shown!.Value.Kind);
    }

    [Fact]
    public void RunnerWellAhead_OfTheThrow_StaysWithoutACall()
    {
        // 走者が送球より0.5秒先に着いた余裕の生還＝タッチの場面ではない＝今までどおり出さない。
        var play = PlayTimelineAdapter.ToPlaybackPlay(Play(runnerArrive: 7.0, throwArrive: 7.5));
        Assert.Empty(play.Judgements);
        Assert.False(play.Runners.Single().Segs.Single().CloseCall);
    }

    [Fact]
    public void BallFarEarlier_ThanTheTagWindow_IsNotTouched()
    {
        // タッチにかかる時間（0.45秒）より前に球が着いている＝この絵の生還は作りの外。勝手に「際どい」にしない。
        var play = PlayTimelineAdapter.ToPlaybackPlay(Play(runnerArrive: 7.5, throwArrive: 6.8));
        Assert.Empty(play.Judgements);
    }

    [Theory]
    [InlineData(30.0, 60.0, -45.0)]
    [InlineData(-25.0, 55.0, -45.0)]
    [InlineData(10.0, 70.0, -45.0)]
    [InlineData(0.0, 63.0, -45.0)]
    public void WildShortHopAtHome_NeverCountsAsTheBallArriving(double fromX, double fromZ, double verticalCm)
    {
        // 悪送球のショートバウンドは本塁の2.0m手前で終わる＝本塁に届いた送球ではない。2.0と同じ値の判定では誤差で決まっていた。
        var home = new TimelinePoint(0, 0);
        var timeline = new PlayTimeline
        {
            Duration = 9.5, Result = "ライト前ヒット", ResolvedAt = 7.5,
            Ball = new List<BallSegment>
            {
                new() { Kind = BallSegmentKind.Throw, T0 = 5.75, T1 = 7.25, From = new(fromX, fromZ), To = home,
                        FromRole = FieldPosition.RightField, ToRole = FieldPosition.Catcher, ToBase = "home" },
            },
            Runners = new List<RunnerLeg>
            {
                new() { Label = "走2", T0 = 4.0, T1 = 7.5, From = Third, To = Home },
            },
        };
        timeline = TimelineBuilder.AppendWildThrowAtBase(timeline, new FieldGeometry(), "home", FieldPosition.Catcher,
            new ThrowScatterModel.Scatter(0, verticalCm), "走2");
        var shortHop = timeline.Ball.First(s => s.Kind == BallSegmentKind.Throw);
        Assert.InRange(System.Math.Sqrt(shortHop.To.X * shortHop.To.X + shortHop.To.Z * shortHop.To.Z), 1.9, 2.1);

        var tagged = PlayTimelineAdapter.WithHomeTagSafeCalls(timeline);
        Assert.False(tagged.Runners.Any(l => l.CloseCall), "ショートバウンドの手前の終点が「本塁に届いた送球」に数えられている");
    }

    [Fact]
    public void OutAtHome_IsLeftAlone()
    {
        var timeline = Play(runnerArrive: 7.5, throwArrive: 7.25, outAtEnd: true) with
        {
            Judgements = new List<JudgementEvent> { new() { Label = "走2", T = 7.5, Kind = JudgementKind.Out } },
        };
        var play = PlayTimelineAdapter.ToPlaybackPlay(timeline);
        Assert.Equal(JudgementKind.Out, Assert.Single(play.Judgements).Kind);
    }

    [Fact]
    public void AlreadyCloseCall_IsNotDoubled()
    {
        var timeline = Play(runnerArrive: 7.5, throwArrive: 7.25, closeCall: true) with
        {
            Judgements = new List<JudgementEvent> { new() { Label = "走2", T = 7.5, Kind = JudgementKind.Safe, CloseCall = true } },
        };
        var play = PlayTimelineAdapter.ToPlaybackPlay(timeline);
        Assert.Single(play.Judgements);
    }
}
