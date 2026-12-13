using System.Linq;
using KokoSim.Config;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using Xunit;

namespace KokoSim.Engine.Tests.Debugging;

/// <summary>
/// 本塁・三塁への悪送球の絵（issue #2327 B）。撮影用の強制発動（WildThrowHome／WildThrowThird）で最初の打席が悪送球になり、
/// 絵では受け手が捕り損ねて球が後ろへ抜け、「エラー」の判定が立つ（撮影ハーネスが頼る）。シードを振って、出た打席だけを見る。
/// </summary>
public sealed class WildThrowAtBaseScenarioTests
{
    private static (PlayLogEntry? Entry, int Tried) FirstWild(string scenarioId, ForcedOutcome force, int seeds)
    {
        Assert.True(DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet(scenarioId, out var def), scenarioId + " が無い");
        for (ulong seed = 1; seed <= (ulong)seeds; seed++)
        {
            var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true }, seed);
            var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
            prog.ForceNext(force);
            AdvancePitchResult r;
            do { r = prog.AdvancePitch(); } while (r == AdvancePitchResult.Pitch);
            var e = prog.PlayLog.FirstOrDefault();
            if (e is { ThrowErrors.Count: > 0 }) return (e, (int)seed);
        }
        return (null, seeds);
    }

    [Theory]
    [InlineData("of-home-throw-single-2329", ForcedOutcome.WildThrowHome, "home", FieldPosition.Catcher)]
    [InlineData("steal-sign-lab", ForcedOutcome.WildThrowThird, "third", FieldPosition.ThirdBase)]
    [InlineData("of-grounder-runner-lf-lab", ForcedOutcome.WildPivotDoublePlay, "first", FieldPosition.FirstBase)]
    public void ForcedWildThrow_IsDrawnAsAMiss_WithAnErrorCall(string scenario, ForcedOutcome force, string baseName, FieldPosition receiver)
    {
        var (e, tried) = FirstWild(scenario, force, 30);
        Assert.True(e is not null, $"{tried} シードで悪送球が出ない");
        var tl = e!.Timeline;
        Assert.NotNull(tl);
        // 受け手が捕り損ねる送球が1本あり、その後ろに転がる球がある
        var miss = Assert.Single(tl!.Ball, s => s.MissedBy == receiver);
        Assert.NotNull(miss.WildThrow);
        Assert.Contains(tl.Ball, s => s.Kind == BallSegmentKind.Roll && s.T0 >= miss.T0);
        Assert.Contains(tl.Judgements, j => j.Kind == JudgementKind.Error);
        // 失策は送球者に付き、打者の記録は変えない（外野の送球は安打のまま・併殺の転送は凡打＝野選のまま）
        Assert.Equal(force == ForcedOutcome.WildPivotDoublePlay
            ? KokoSim.Engine.Match.AtBat.PlateAppearanceResult.InPlayOut
            : KokoSim.Engine.Match.AtBat.PlateAppearanceResult.Single, e.Result);
        Assert.NotEmpty(e.ThrowErrors);
        _ = baseName;
    }
}
