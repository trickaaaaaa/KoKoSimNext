using System.Linq;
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
/// 2アウト・フルカウントの自動スタートの撮影シナリオ（issue #3567・data/debug/scenarios.yaml の full-count-*-lab）が、最初の1球で
/// 狙いの結果になること。結果はシードで選んであるので、試合の結果が変わる変更をしたら選び直す。
/// </summary>
public sealed class FullCountStartScenarioTests
{
    private static (MatchProgression Prog, AdvancePitchResult Result) ThrowOne(string id)
    {
        Assert.True(DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet(id, out var def), id + " が無い");
        var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true, CapturePitches = true }, 1UL);
        var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
        Assert.Equal(AdvancePitchResult.Pitch, prog.AdvancePitch());   // 投げる前の窓で止まる
        return (prog, prog.AdvancePitch());
    }

    [Fact]
    public void Single_TakesTheRunnerFromFirstToThird()
    {
        var (p, r) = ThrowOne("full-count-single-lab");
        Assert.Equal(AdvancePitchResult.PlateAppearance, r);
        Assert.True(p.LastPitch!.FullCountStarted.First);
        Assert.Equal((PlateAppearanceResult.Single, true, 0), (p.PlayLog[0].Result, p.PlayLog[0].BaseThirdAfter, p.PlayLog[0].OutsThisPa));
    }

    [Fact]
    public void Foul_IsChasedByAFielder()
    {
        var (p, r) = ThrowOne("full-count-foul-lab");
        Assert.Equal(AdvancePitchResult.Pitch, r);
        Assert.True(p.LastPitch!.FullCountStarted.First);
        Assert.Equal(FoulViewKind.ChasedFly, p.LastPitch.Pitch.FoulFlight!.FoulView);
    }

    /// <summary>ファウルのカメラは、追った野手と打球を見せ続ける（走って戻る走者へ流れない）。全景へ戻さない3Dの枠で見る。</summary>
    [Fact]
    public void Foul_CameraIsNotPulledAwayByTheRunner()
    {
        var play = ThrowOne("full-count-foul-lab").Prog.LastPitch!.Pitch.FoulFlight!;
        Assert.Contains(play.Runners, r => r.Segs.Any(s => s.WalkBack));
        var framing = new CameraFraming(40.0, 2.0, CameraFraming.Default.PitchZoom, ThrowFollowsBall: true, HeldBallFollowsRunner: true,
            LooseBallFollowsChaser: true, KeepSubjectFramed: true, ReturnsToWide: false);
        var running = CameraPlanBuilder.Build(play, framing);
        var still = CameraPlanBuilder.Build(play with { Runners = play.Runners.Select(r => r with { Segs = r.Segs.Take(1).ToArray() }).ToArray() }, framing);
        for (var t = 0.0; t < 5.0; t += 0.1) Assert.Equal(CameraEvaluator.ViewportAt(still, t), CameraEvaluator.ViewportAt(running, t));
    }

    [Fact]
    public void LoadedGrounder_SendsAllThree()
    {
        var (p, r) = ThrowOne("full-count-loaded-grounder-lab");
        Assert.Equal(AdvancePitchResult.PlateAppearance, r);
        Assert.True(p.LastPitch!.FullCountStarted is { First: true, Second: true, Third: true });
        Assert.Equal((PlateAppearanceResult.InPlayOut, FieldPosition.Shortstop, false), (p.PlayLog[0].Result, p.PlayLog[0].FieldedBy, p.PlayLog[0].BattedIsFly));
    }
}
