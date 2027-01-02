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
/// 外野→内野→本塁の中継を撮る場面（issue #3642・data/debug/scenarios.yaml の relay-half-*-lab）が、<b>最初の打者の初球</b>でその場面になるか。
/// 崩れたらシードを選び直す。中継の内野手は、球が着く0.3秒以上前に立ち止まっていること（走りながら受ける中継は、半身の対象外）。
/// </summary>
public sealed class RelayCatchScenarioTests
{
    [Theory]
    [InlineData("relay-half-center-lab", FieldPosition.CenterField, FieldPosition.SecondBase, 0.15, 45.0)]
    [InlineData("relay-half-left-lab", FieldPosition.LeftField, FieldPosition.Shortstop, 0.15, 45.0)]
    [InlineData("relay-half-right-lab", FieldPosition.RightField, FieldPosition.SecondBase, 0.15, 45.0)]
    [InlineData("relay-half-far-lab", FieldPosition.RightField, FieldPosition.SecondBase, 0.15, 60.0)]
    [InlineData("relay-half-high-lab", FieldPosition.CenterField, FieldPosition.SecondBase, 0.45, 45.0)]
    public void TheInfielderRelaysItHome_StandingStill(string id, FieldPosition from, FieldPosition relay, double scatter, double maxThrowM)
    {
        Assert.True(DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet(id, out var def), $"{id} が無い");
        Assert.Null(def.Force);
        var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true, CapturePitches = true }, 1UL);
        var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
        Assert.True(prog.Advance(), "最初の打席が確定しない");
        var e = prog.PlayLog[0]; Assert.Single(e.PitchLog!);
        var throws = PlayTimelineAdapter.ToPlaybackPlay(e.Timeline!).Ball.OfType<EndpointBallSegment>().Where(b => b.Kind == BallSegmentKind.Throw).OrderBy(b => b.T0).ToList();
        var first = throws[0]; var second = throws[1];
        Assert.Equal(from, first.FromRole); Assert.Equal(relay, first.ToRole); Assert.Null(first.ToBase);
        Assert.Equal(relay, second.FromRole); Assert.Equal("home", second.ToBase);
        Assert.InRange(second.T0 - first.T1, 0.4, 0.9);
        Assert.False(first.ScatterIsShortHop); Assert.InRange(Math.Abs(first.ScatterVerticalM), 0.0, scatter);
        var a = second.At(0.0); var b2 = second.At(second.T1 - second.T0);
        Assert.InRange(Math.Sqrt((b2.X - a.X) * (b2.X - a.X) + (b2.Y - a.Y) * (b2.Y - a.Y)), 25.0, maxThrowM);
        var arrived = e.Timeline!.Moves.Where(m => m.Role == relay && m.T1 <= first.T1 + 0.3).Max(m => m.T1);
        Assert.True(first.T1 - arrived >= 0.3, $"着いてから {first.T1 - arrived:F2} 秒で球が来る");
    }
}
