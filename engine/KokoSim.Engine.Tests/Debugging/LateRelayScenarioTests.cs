using System.Linq;
using KokoSim.Config;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using Xunit;

namespace KokoSim.Engine.Tests.Debugging;

/// <summary>
/// 封殺のあと一塁へ投げてセーフになる絵の撮影（issue #2431・captures.yaml の late-relay-2431）が頼る強制発動。
/// 二塁の封殺→一塁への送球が描かれ、打者の到達が先＝セーフで、アウトは1つだけ。
/// </summary>
public sealed class LateRelayScenarioTests
{
    [Fact]
    public void LateRelayToFirst_ThrowsToFirst_AndBatterIsSafe()
    {
        Assert.True(DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet("of-grounder-runner-lf-lab", out var def));
        var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true }, 1UL);
        var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
        prog.ForceNext(ForcedOutcome.LateRelayToFirst);
        while (prog.AdvancePitch() == AdvancePitchResult.Pitch) { }

        var e = prog.PlayLog.First();
        Assert.Equal(1, e.OutsThisPa);
        Assert.True(e.BaseFirstAfter);
        var tl = e.Timeline!;
        var relay = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Throw && b.ToBase == "first");
        var batter = tl.Runners.First(r => r.Label == "打");   // 一塁に着くまで（後ろは駆け抜けて戻る動き）
        Assert.False(batter.OutAtEnd);
        Assert.True(relay.T1 > batter.T1, $"送球 {relay.T1:F2}s が打者 {batter.T1:F2}s より先に着いている");
        Assert.True(relay.T1 < batter.T1 + 0.5, $"送球が {relay.T1 - batter.T1:F2}s も遅れている");
    }
}
