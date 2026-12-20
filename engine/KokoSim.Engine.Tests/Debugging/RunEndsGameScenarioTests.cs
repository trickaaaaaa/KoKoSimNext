using System.Linq;
using KokoSim.Config;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using Xunit;

namespace KokoSim.Engine.Tests.Debugging;

/// <summary>1点で負けが決まる場面の本塁送球の撮影シナリオ（issue #2435・walkoff-home-throw-*-lab）が、狙いどおりの決着になること。</summary>
public sealed class RunEndsGameScenarioTests
{
    [Theory]
    [InlineData("walkoff-home-throw-out-lab", true)]
    [InlineData("walkoff-home-throw-safe-lab", false)]
    public void ShortstopThrowsHome_WithTheExpectedCall(string id, bool outAtHome)
    {
        Assert.True(DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet(id, out var def), id + " が無い");
        Assert.Equal(outAtHome, HomeThrow(def));
    }

    /// <summary>最初の打席で本塁へ送球が描かれ、三塁走者がアウトなら true・生還なら false・場面にならなければ null。</summary>
    internal static bool? HomeThrow(ScenarioDefinition def)
    {
        var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true }, 1UL);
        var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
        Assert.True(ForcedOutcomes.TryParse(def.Force, out var force));
        prog.ForceNext(force);
        while (prog.AdvancePitch() == AdvancePitchResult.Pitch) { }
        if (prog.PlayLog.FirstOrDefault() is not { Timeline: { } tl }) return null;
        if (!tl.Ball.Any(b => b.Kind == BallSegmentKind.Throw && b.ToBase == "home")) return null;
        var lead = tl.Runners.FirstOrDefault(r => r.Label != "打" && System.Math.Abs(r.To.X) + System.Math.Abs(r.To.Z) < 1.0);
        return lead?.OutAtEnd;
    }
}
