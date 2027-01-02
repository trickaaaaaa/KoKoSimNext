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
        => PlayUntilError(seed, force ? ForcedOutcome.FieldingError : (ForcedOutcome?)null, maxPas);

    private static (int Errors, int Pas) PlayUntilError(ulong seed, ForcedOutcome? force, int maxPas)
    {
        var prog = new MatchProgression(
            DeterminismCards.Team("A"), DeterminismCards.Team("H"), new GameContext(), seed, Top1);
        if (force is { } f) prog.ForceNext(f);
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

    /// <summary>外野手のファンブルの撮影用（issue #2393）: 最初の打席で中堅へ抜けるゴロの安打になり、外野手が弾く。</summary>
    [Theory]
    [InlineData(ForcedOutcome.OutfieldFumble, ForcedOutcomes.OutfieldFumbleSeconds)]
    [InlineData(ForcedOutcome.LongOutfieldFumble, ForcedOutcomes.LongOutfieldFumbleSeconds)]
    public void OutfieldFumble_MakesTheOutfielderFumbleTheFirstHit_ForEverySeed(ForcedOutcome force, double delay)
    {
        for (ulong seed = 1; seed <= 10; seed++)
        {
            var prog = new MatchProgression(DeterminismCards.Team("A"), DeterminismCards.Team("H"),
                new GameContext { CaptureTimelines = true }, seed, Top1);
            prog.ForceNext(force);
            Assert.True(prog.Advance());
            // 初球が死球になった打席は、強制が次の打席へ持ち越される（issue #3434 で死球が増え、このシード群にも出る）。
            for (var i = 0; i < 3 && prog.PlayLog[^1].Result == KokoSim.Engine.Match.AtBat.PlateAppearanceResult.HitByPitch; i++) Assert.True(prog.Advance());
            var e = prog.BuildResult().Log.Last();
            var play = prog.Current!.Play!;
            Assert.True(play.Fumbled, $"seed {seed}");
            // 走者なしで打者が一塁に止まれば、弾いても失策ではない（issue #3527）。記録と「エラー」の表示は必ずそろう
            var alone = !e.BaseFirstBefore && !e.BaseSecondBefore && !e.BaseThirdBefore;
            if (alone && e.BaseFirstAfter) Assert.Null(e.ErrorKind);
            Assert.Equal(e.ErrorKind == KokoSim.Engine.Match.Fielding.FieldingErrorKind.Fumble, play.Judgements.Any(j => j.Kind == KokoSim.Engine.Match.Timeline.JudgementKind.Error));
            var err = play.OutfieldFumbleAt!.Value;
            var throwAt = play.Ball.First(b => b is EndpointBallSegment { Kind: KokoSim.Engine.Match.Timeline.BallSegmentKind.Throw }).T0;
            Assert.True(throwAt >= err + delay - 1e-6, $"seed {seed}: 弾いてから {throwAt - err:F2}s で投げた（遅れ {delay}）");
            Assert.Equal(force == ForcedOutcome.LongOutfieldFumble,
                play.Ball.Any(b => b is EndpointBallSegment { Kind: KokoSim.Engine.Match.Timeline.BallSegmentKind.Carry }));
        }
    }

    [Fact]
    public void TunnelError_DrawsTheBeatenInfielderOnTheBallLine_ForMostSeeds()
    {
        // 抜かれた所のすぐ先で止まる弱いゴロは、抜かれる区間を分けられず絵に出ない（実測 400回で約8%・issue #3651 で確認）
        const int seeds = 20;
        var drawn = 0;
        for (ulong seed = 1; seed <= seeds; seed++)
        {
            var prog = new MatchProgression(DeterminismCards.Team("A"), DeterminismCards.Team("H"),
                new GameContext { CaptureTimelines = true }, seed, Top1);
            prog.ForceNext(ForcedOutcome.TunnelError);
            for (var pa = 0; pa < 15 && prog.Advance(); pa++)
            {
                if (prog.Current?.Play is not { } play || !play.Ball.Any(b => b.MissedBy is not null && b is EndpointBallSegment { Kind: KokoSim.Engine.Match.Timeline.BallSegmentKind.Roll or KokoSim.Engine.Match.Timeline.BallSegmentKind.Bounce })) continue;
                drawn++;
                break;
            }
        }
        Assert.True(drawn >= seeds * 0.8, $"トンネルが絵に出たのは {drawn}/{seeds}");
    }

    // ── 内野手の弾き（issue #2594 の撮影用）＝強制発動で必ず起きる ──

    [Fact]
    public void FirstBaseReceiveError_MakesAReceiveErrorOnTheFirstGroundBallToFirst_ForEverySeed()
    {
        for (ulong seed = 1; seed <= 12; seed++)
        {
            // ふつうの失策に紛れないよう、最初の失策が一塁で受けそこなった失策であることまで見る（強制中は捕球・送球の失策を切ってある）。
            var prog = new MatchProgression(DeterminismCards.Team("A"), DeterminismCards.Team("H"), new GameContext(), seed, Top1);
            prog.ForceNext(ForcedOutcome.FirstBaseReceiveError);
            while (prog.PlayLog.Count < 80 && prog.PlayLog.All(e => e.ErrorKind is null) && prog.Advance()) { }
            Assert.Equal(KokoSim.Engine.Match.Fielding.FieldingErrorKind.Receive, prog.PlayLog.FirstOrDefault(e => e.ErrorKind is not null)?.ErrorKind);
        }
    }

    [Fact]
    public void InfieldFumbleForces_OnlyChangeTheirOwnFieldingCoefficients()
    {
        var c = new KokoSim.Engine.Match.Fielding.FieldingCoefficients();
        var r = ForcedOutcomes.ApplyFielding(c, ForcedOutcome.FirstBaseReceiveError);
        Assert.Equal(1.0, r.ReceiveErrorBaseProb);
        Assert.Equal(0.0, r.ErrorBaseProb);
        var f = ForcedOutcomes.ApplyFielding(c, ForcedOutcome.InfieldFumbleRecoveredOut);
        Assert.Equal(1.0, f.ErrorMinProb);
        Assert.Equal(0.3, f.CatchFumbleScatterSigmaM);
    }
}
