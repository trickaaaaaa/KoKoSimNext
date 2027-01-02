using System;
using System.Linq;
using KokoSim.Config;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using Xunit;

namespace KokoSim.Engine.Tests.Debugging;

/// <summary>
/// 内野手が弾いた球を拾って投げる場面（issue #3641・data/debug/scenarios.yaml の fumble-*-lab）が、<b>1番打者の初球</b>でその場面になるか。
/// 崩れたらシードを選び直す。
/// </summary>
public sealed class FumbleThrowScenarioTests
{
    private static PlayLogEntry First(string id)
    {
        Assert.True(DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet(id, out var def), $"{id} が無い");
        Assert.Null(def.Force);
        var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true, CapturePitches = true }, 1UL);
        var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
        Assert.True(prog.Advance(), "最初の打席が確定しない");
        Assert.Single(prog.PlayLog[0].PitchLog!);
        return prog.PlayLog[0];
    }

    [Theory]
    [InlineData("fumble-out-short-lab", FieldPosition.Shortstop)]
    [InlineData("fumble-out-third-lab", FieldPosition.ThirdBase)]
    [InlineData("fumble-out-second-lab", FieldPosition.SecondBase)]
    [InlineData("fumble-out-pitcher-lab", FieldPosition.Pitcher)]
    public void TheFielderBobblesAndStillThrowsTheBatterOut(string id, FieldPosition who)
    {
        var e = First(id); var tl = e.Timeline!;
        Assert.NotNull(tl.InfieldFumbleAt);
        Assert.Null(e.ErrorKind);
        Assert.Equal(who, e.FieldedBy);
        Assert.Contains(tl.Ball, b => b.Kind == BallSegmentKind.Throw && b.FromRole == who && b.ToBase == "first");
    }

    [Fact]
    public void TheFirstBasemanDropsTheThrow_AndReturnsItToThePitcher()
    {
        var e = First("fumble-first-receive-lab");
        Assert.Equal(FieldingErrorKind.Receive, e.ErrorKind);
        Assert.Contains(e.Timeline!.Ball, b => b.Kind == BallSegmentKind.Throw && b.FromRole == FieldPosition.FirstBase && b.ToRole == FieldPosition.Pitcher);
    }
}
