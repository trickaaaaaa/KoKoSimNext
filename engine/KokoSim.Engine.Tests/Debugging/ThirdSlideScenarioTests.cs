using System.Linq;
using KokoSim.Config;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using Xunit;

namespace KokoSim.Engine.Tests.Debugging;

/// <summary>
/// 一塁走者が単打で三塁を狙い、滑り込む場面（data/debug/scenarios.yaml の third-slide-*-lab）が、<b>最初の打者の初球</b>でその場面になるか。
/// 崩れたらシードを選び直す。見た目（足先・タッチ）は EditMode の StealSlideViewTests が見張る。
/// </summary>
public sealed class ThirdSlideScenarioTests
{
    [Theory]
    [InlineData("third-slide-safe-lab", false)]
    [InlineData("third-slide-out-lab", true)]
    public void TheRunnerFromFirstSlidesIntoThird_OnASingle(string id, bool isOut)
    {
        Assert.True(DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet(id, out var def), $"{id} が無い");
        Assert.Null(def.Force);
        var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true, CapturePitches = true }, 1UL);
        var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
        Assert.True(prog.Advance(), "最初の打席が確定しない");
        var e = prog.PlayLog[0]; Assert.Single(e.PitchLog!); Assert.Equal(PlateAppearanceResult.Single, e.Result); Assert.Null(e.ErrorKind);
        var play = PlayTimelineAdapter.ToPlaybackPlay(e.Timeline!);
        var slide = Assert.Single(play.Runners.SelectMany(r => r.Segs), s => s.Slide);
        Assert.Equal(isOut, slide.OutAtEnd);
        var throws = play.Ball.OfType<EndpointBallSegment>().Where(b => b.Kind == BallSegmentKind.Throw).OrderBy(b => b.T0).ToList();
        Assert.Equal("third", Assert.Single(throws).ToBase);   // 外野から三塁へ直接
        Assert.InRange(throws[0].T1 - slide.T1, -0.6, 0.6);
    }
}
