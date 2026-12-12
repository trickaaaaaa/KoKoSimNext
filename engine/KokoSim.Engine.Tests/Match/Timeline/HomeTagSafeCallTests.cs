using System.Collections.Generic;
using System.Linq;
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
