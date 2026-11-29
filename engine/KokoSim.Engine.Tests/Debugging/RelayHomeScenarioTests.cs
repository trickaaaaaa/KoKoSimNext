using System;
using System.Linq;
using KokoSim.Config;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using Xunit;

namespace KokoSim.Engine.Tests.Debugging;

/// <summary>
/// 走者二塁・外野前ヒットで、外野手→中継→本塁と送球してセーフになる場面のシナリオ（issue #1854・
/// data/debug/scenarios.yaml の relay-home-safe-lab）が、<b>最初の1打席でその場面を出す</b>こと。
/// 係数変更で打球が動いたら赤くなる→シードを選び直す。
/// </summary>
public sealed class RelayHomeScenarioTests
{
    private static PlayTimeline? FirstPlay(ScenarioDefinition def)
    {
        var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true, CapturePitches = true },
            ScenarioBuilder.DeclaredSeedTeamBase);
        var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
        return prog.Advance() ? prog.PlayLog[^1].Timeline : null;
    }

    /// <summary>本塁への送球が「外野手→中継→本塁」の2本で、走者が本塁へ還った打席か。</summary>
    private static bool IsRelayHomeSafe(PlayTimeline tl, out double extraHeld)
    {
        extraHeld = 0;
        var throws = tl.Ball.Where(b => b.Kind == BallSegmentKind.Throw).OrderBy(b => b.T0).ToList();
        if (throws.Count != 2 || throws[1].ToBase != "home" || throws[0].ToBase is not null) return false;
        var scored = tl.Runners.Any(r => r.Label.StartsWith("走") && !r.OutAtEnd
            && Math.Abs(r.To.X) < 0.5 && Math.Abs(r.To.Z) < 0.5);
        if (!scored) return false;
        extraHeld = throws[1].T0 - throws[0].T1 - new BaserunningCoefficients().RelayTransferSeconds;
        return true;
    }

    [Fact]
    public void Scenario_FirstPlateAppearance_IsARelayedThrowHomeThatIsSafe()
    {
        Assert.True(DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet("relay-home-safe-lab", out var def), "relay-home-safe-lab が無い");
        var tl = FirstPlay(def);
        Assert.NotNull(tl);
        Assert.True(IsRelayHomeSafe(tl!, out _), "最初の打席が「中継して本塁セーフ」になっていない");
        Assert.Contains("ヒット", tl!.Result);
    }
}
