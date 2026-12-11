using System.Linq;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Tests.Match.Game;
using Xunit;

namespace KokoSim.Engine.Tests.Debugging;

/// <summary>
/// 強制発動 FieldingError（issue #1247 の撮影用）: 打球の物理を通したうえで最初の捕球を失策にする。
/// 打球が前に飛ばなかった打席では効かず次の打席へ持ち越す。
/// </summary>
public sealed class ForcedFieldingErrorTests
{
    private static readonly ScenarioStart Top1 = new() { Inning = 1, IsTop = true, Outs = 0 };

    private static (int Errors, int Pas) PlayUntilError(ulong seed, bool force, int maxPas = 12)
    {
        var prog = new MatchProgression(
            DeterminismCards.Team("A"), DeterminismCards.Team("H"), new GameContext(), seed, Top1);
        if (force) prog.ForceNext(ForcedOutcome.FieldingError);
        for (var pa = 1; pa <= maxPas; pa++)
        {
            if (!prog.Advance()) break;
            var r = prog.BuildResult();
            if (r.AwayErrors + r.HomeErrors > 0) return (r.AwayErrors + r.HomeErrors, pa);
        }
        return (0, maxPas);
    }

    [Fact]
    public void FieldingError_MakesAnErrorOnTheFirstBallsInPlay_ForEverySeed()
    {
        for (ulong seed = 1; seed <= 10; seed++)
        {
            var (errors, _) = PlayUntilError(seed, force: true);
            Assert.True(errors == 1, $"seed {seed}: 失策が出ない（errors={errors}）");
        }
    }

    [Fact]
    public void WithoutForce_ErrorsAreRare_SoTheForceIsWhatMakesThem()
    {
        var withError = 0;
        // 強制ありは最初の打球で失策になる＝見るのは最初の数打席。12打席では失策の帯（1試合 1.8〜3.6）の内側でも
        // 半分近いシードで自然の失策が出る（issue #2131 で 6/10）ので、最初の4打席に絞る。
        for (ulong seed = 1; seed <= 10; seed++)
            if (PlayUntilError(seed, force: false, maxPas: 4).Errors > 0) withError++;
        Assert.True(withError <= 5, $"強制なしでも {withError}/10 で失策＝強制の効きを測れていない");
    }

    [Fact]
    public void FieldingError_LeavesOtherCoefficientsUntouched()
    {
        var c = new KokoSim.Engine.Match.Fielding.FieldingCoefficients();
        Assert.Same(c, ForcedOutcomes.ApplyFielding(c, ForcedOutcome.BuntInPlay));
        var f = ForcedOutcomes.ApplyFielding(c, ForcedOutcome.FieldingError);
        Assert.Equal(1.0, f.ErrorMinProb);
        Assert.Equal(0.0, f.TunnelShareProb);
        Assert.Equal(c.ThrowErrorBaseProb, f.ThrowErrorBaseProb);
    }

    [Fact]
    public void TunnelError_MakesEveryInfieldCatchErrorATunnel_WithoutDroppingFlies()
    {
        var c = new KokoSim.Engine.Match.Fielding.FieldingCoefficients();
        var f = ForcedOutcomes.ApplyFielding(c, ForcedOutcome.TunnelError);
        Assert.Equal(1.0, f.TunnelShareProb);
        Assert.Equal(1.0, f.ErrorMaxProb);
        Assert.True(f.ErrorBaseProb >= 10.0);
        // 下限はフライの落球にも効く＝触らない（触るとフライが全部落ちてトンネルまで届かない）
        Assert.Equal(c.ErrorMinProb, f.ErrorMinProb);
        Assert.Equal(c.FlyErrorBaseProb, f.FlyErrorBaseProb);
    }

    [Fact]
    public void TunnelError_DrawsTheBeatenInfielderOnTheBallLine_ForEverySeed()
    {
        for (ulong seed = 1; seed <= 5; seed++)
        {
            var prog = new MatchProgression(DeterminismCards.Team("A"), DeterminismCards.Team("H"),
                new GameContext { CaptureTimelines = true }, seed, Top1);
            prog.ForceNext(ForcedOutcome.TunnelError);
            PlaybackPlay? tunnel = null;
            for (var pa = 0; pa < 15 && tunnel is null && prog.Advance(); pa++)
                if (prog.Current?.Play is { } play && play.Ball.Any(b => b.MissedBy is not null && b is EndpointBallSegment { Kind: KokoSim.Engine.Match.Timeline.BallSegmentKind.Roll or KokoSim.Engine.Match.Timeline.BallSegmentKind.Bounce }))
                    tunnel = play;
            Assert.True(tunnel is not null, $"seed {seed}: トンネルが出ない");
        }
    }
}
