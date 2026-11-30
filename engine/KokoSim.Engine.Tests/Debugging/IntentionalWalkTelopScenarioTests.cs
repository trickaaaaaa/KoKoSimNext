using KokoSim.Config;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Broadcast;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline.Playback;
using Xunit;

namespace KokoSim.Engine.Tests.Debugging;

/// <summary>
/// 申告敬遠のテロップ（issue #1856）の撮影用シナリオ ibb-bases-loaded-lab。
/// 強制の申告敬遠で満塁の押し出し＝点が入る打席になり、テロップを出す打席（投球なし）として判定されること。
/// 点が入ってもサヨナラ・コールドで終局しない（得点のコールがテロップのあとに掲げられる絵を撮れる）。
/// </summary>
public sealed class IntentionalWalkTelopScenarioTests
{
    [Fact]
    public void ForcedIntentionalWalkWithBasesLoaded_ForcesInARunAndShowsTheTelop()
    {
        Assert.True(DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet("ibb-bases-loaded-lab", out var def), "ibb-bases-loaded-lab が無い");
        var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true, CapturePitches = true }, 1UL);
        var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
        prog.ForceNext(ForcedOutcome.IntentionalWalk);

        Assert.True(prog.Advance(), "最初の打席が確定しない");
        var pa = prog.Current!;
        Assert.Equal(PlateAppearanceResult.Walk, pa.Result);
        Assert.True(pa.IntentionalWalk);
        Assert.Equal(1, pa.RunsScored);
        Assert.True(IntentionalWalkTelop.ShouldShow(pa));
        Assert.False(prog.IsFinished);
    }
}
