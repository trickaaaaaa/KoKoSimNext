using System;
using System.Linq;
using KokoSim.Config;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using Xunit;

namespace KokoSim.Engine.Tests.Debugging;

/// <summary>
/// 併殺で二塁に入る野手を撮る場面（data/debug/scenarios.yaml の pivot-*-lab）が、<b>最初の打者の初球</b>でその場面になるか。崩れたらシードを選び直す。
/// 同じゴロを、守備のうまい学校（-fast）・苦手な学校（-slow）でも持つ＝受けてから投げるまでの秒の差を見比べる。
/// </summary>
public sealed class PivotCatchScenarioTests
{
    [Theory]
    [InlineData("pivot-643-lab", FieldPosition.Shortstop, FieldPosition.SecondBase, 0.66, 0.80)]
    [InlineData("pivot-543-lab", FieldPosition.ThirdBase, FieldPosition.SecondBase, 0.66, 0.80)]
    [InlineData("pivot-463-lab", FieldPosition.SecondBase, FieldPosition.Shortstop, 0.66, 0.80)]
    [InlineData("pivot-163-lab", FieldPosition.Pitcher, FieldPosition.Shortstop, 0.66, 0.80)]
    [InlineData("pivot-643-fast-lab", FieldPosition.Shortstop, FieldPosition.SecondBase, 0.58, 0.62)]
    [InlineData("pivot-463-fast-lab", FieldPosition.SecondBase, FieldPosition.Shortstop, 0.58, 0.62)]
    [InlineData("pivot-643-slow-lab", FieldPosition.Shortstop, FieldPosition.SecondBase, 1.00, 1.20)]
    public void TheMiddleInfielderTurnsIt(string id, FieldPosition from, FieldPosition pivot, double minHold, double maxHold)
    {
        Assert.True(DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet(id, out var def), $"{id} が無い");
        Assert.Null(def.Force);
        var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true, CapturePitches = true }, 1UL);
        var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
        Assert.True(prog.Advance(), "最初の打席が確定しない");
        var e = prog.PlayLog[0]; Assert.Single(e.PitchLog!);
        var throws = PlayTimelineAdapter.ToPlaybackPlay(e.Timeline!).Ball.OfType<EndpointBallSegment>().Where(b => b.Kind == BallSegmentKind.Throw).OrderBy(b => b.T0).ToList();
        var feed = throws[0]; var turn = throws[1];
        Assert.Equal(from, feed.FromRole); Assert.Equal(pivot, feed.ToRole); Assert.Equal("second", feed.ToBase);
        Assert.Equal(pivot, turn.FromRole); Assert.Equal("first", turn.ToBase);
        Assert.InRange(turn.T0 - feed.T1, minHold, maxHold);
        // 半身のまま腕だけで受けられる送球（大きく逸れると、今までの捕り方になる）
        Assert.False(feed.ScatterIsShortHop); Assert.InRange(Math.Abs(feed.ScatterVerticalM), 0.0, 0.2); Assert.InRange(Math.Abs(feed.ScatterLateralM), 0.0, 0.25);
    }
}
