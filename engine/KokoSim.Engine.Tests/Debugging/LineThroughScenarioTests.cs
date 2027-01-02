using System;
using KokoSim.Config;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline.Playback;
using Xunit;

namespace KokoSim.Engine.Tests.Debugging;

/// <summary>
/// 三塁線・一塁線を抜けるゴロの撮影用の場面（issue #3665・data/debug/scenarios.yaml の *-line-through-lab）が、
/// 最初の1打席でその打球を出すこと。係数を変えて打球が動いたら赤くなる→種を選び直す。
/// </summary>
public sealed class LineThroughScenarioTests
{
    [Theory]
    [InlineData("third-line-through-lab", -1, FieldPosition.LeftField)]
    [InlineData("first-line-through-lab", 1, FieldPosition.RightField)]
    public void FirstPlateAppearance_IsAGrounderDownTheLine_PickedUpInTheOutfield(string id, int side, FieldPosition outfielder)
    {
        Assert.True(DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet(id, out var def), $"{id} が無い");
        var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true, CapturePitches = true }, 1UL);
        var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
        Assert.True(prog.Advance(), "最初の打席が確定しない");

        var play = prog.PlayLog[^1];
        Assert.True(play.BattedClass is BattedBallClass.Grounder or BattedBallClass.Bouncer, $"ゴロでない（{play.BattedClass}）");
        Assert.InRange(play.BattedBearingDeg!.Value * side, 41.5, 45.0);
        Assert.True(play.Result.IsHit(), $"安打でない（{play.Result}）");
        Assert.Equal(outfielder, play.FieldedBy);
    }

    /// <summary>内野手の横っ飛びの撮影用の場面（data/debug/scenarios.yaml の dive-*-lab）が、狙った野手・投げ方・結果で出ること。</summary>
    [Theory]
    [InlineData("dive-third-hole-lab", FieldPosition.ThirdBase, InfieldDive.GetUp, false)]
    [InlineData("dive-short-middle-lab", FieldPosition.Shortstop, InfieldDive.GetUp, false)]
    [InlineData("dive-short-single-lab", FieldPosition.Shortstop, InfieldDive.GetUp, true)]
    [InlineData("dive-second-knee-lab", FieldPosition.SecondBase, InfieldDive.Kneel, false)]
    public void DiveScenes_StartWithThatDive(string id, FieldPosition who, InfieldDive dive, bool hit)
    {
        Assert.True(DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet(id, out var def), $"{id} が無い");
        var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true, CapturePitches = true }, 1UL);
        var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
        Assert.True(prog.Advance(), "最初の打席が確定しない");
        var play = prog.PlayLog[^1];
        Assert.Equal((who, dive, hit), (play.FieldedBy!.Value, play.Timeline!.Dive, play.Result.IsHit()));
    }
}
