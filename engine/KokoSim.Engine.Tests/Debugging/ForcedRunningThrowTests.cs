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
/// 走りながら一塁へ投げるゴロの強制発動（issue #3288・captures.yaml の running-throw-* が頼る）。初球が三塁手／遊撃手の
/// 突っ込んで捕るゴロになり、印（<see cref="FieldingPlay.RunningThrow"/>）が守備ビューの再生データまで届く。
/// </summary>
public sealed class ForcedRunningThrowTests
{
    [Theory]
    [InlineData(ForcedOutcome.RunningThrowThird, FieldPosition.ThirdBase, false)]
    [InlineData(ForcedOutcome.RunningThrowShort, FieldPosition.Shortstop, false)]
    [InlineData(ForcedOutcome.BareHandThird, FieldPosition.ThirdBase, true)]
    [InlineData(ForcedOutcome.BareHandShort, FieldPosition.Shortstop, true)]
    public void RunningThrowGrounder_MarksTheFielderInPlayback(ForcedOutcome force, FieldPosition who, bool bareHand)
    {
        Assert.True(DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet("of-grounder-norunner-lab", out var def));
        var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true }, 1UL);
        var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
        prog.ForceNext(force);
        while (prog.AdvancePitch() == AdvancePitchResult.Pitch) { }

        var e = prog.PlayLog.First();
        var play = prog.PlayLog.Count > 0 ? e.Timeline : null;
        Assert.NotNull(play);
        Assert.Equal(who, play!.RunningThrowBy);
        var pb = PlayTimelineAdapter.ToPlaybackPlay(play);
        Assert.Equal(who, pb.RunningThrowBy);
        Assert.Equal(bareHand, pb.BareHandPickup);   // 素手でつかむ版（issue #3291）とグラブ版は別々に出せる
        var thr = play.Ball.First(b => b.Kind == BallSegmentKind.Throw);
        Assert.Equal("first", thr.ToBase);
        Assert.Equal(who, thr.FromRole);
    }
}
