using System.Linq;
using KokoSim.Config;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline.Playback;
using Xunit;

namespace KokoSim.Engine.Tests.Debugging;

/// <summary>
/// 走者が還るたびに得点を1点ずつ出す場面（issue #3589・score-each-*-lab）が、最初の打席で狙った点数になり、
/// 1点ずつ別の時刻に掲げられること。係数が動いて崩れたら、種を選び直す。
/// </summary>
public sealed class ScoreEachRunScenarioTests
{
    [Theory]
    [InlineData("score-each-two-run-lab", PlateAppearanceResult.Single, new[] { 2, 3 })]
    [InlineData("score-each-close-lab", PlateAppearanceResult.Single, new[] { 2, 3 })]
    [InlineData("score-each-three-run-lab", PlateAppearanceResult.Double, new[] { 2, 3, 4 })]
    [InlineData("score-each-slam-lab", PlateAppearanceResult.HomeRun, new[] { 2, 3, 4, 5 })]
    public void EachRunIsShownAtItsOwnMoment(string id, PlateAppearanceResult result, int[] scores)
    {
        Assert.True(DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet(id, out var def), id + " が無い");
        var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true }, 1UL);
        var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
        var before = prog.Snapshot().AwayLine.Runs;
        while (prog.PlayLog.Count == 0 && prog.AdvancePitch() == AdvancePitchResult.Pitch) { }
        var e = prog.PlayLog[0];
        Assert.Equal(result, e.Result);
        var final = prog.Snapshot().AwayLine;
        var reveal = new RunScoreReveal();
        reveal.Begin(PlaybackDisplaySync.RunScoreTimes(PlayTimelineAdapter.ToPlaybackPlay(e.Timeline!), final.Runs - before, 0.5, def.Outs));
        var shown = Enumerable.Range(0, 4000).Select(i => reveal.At(i * 0.01)).Where(s => s is not null)
            .Select(s => final.WithRunsStillRunning(s!.Value.StillRunning).Runs).ToArray();
        Assert.Equal(scores, shown);
    }
}
