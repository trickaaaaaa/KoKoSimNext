using System;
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
        // 場面に宣言したシードは引数のシードより優先される（ScenarioBuilder.Build）＝外さないとシードを振っても毎回同じ試合になる（issue #2360）
        var unseeded = def! with { Seed = null };
        for (ulong seed = 1; seed <= (ulong)seeds; seed++)
        {
            var built = ScenarioBuilder.Build(unseeded, new GameContext { CaptureTimelines = true }, seed);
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
        // 悪送球で還った走者（押し上げで還った走者も）は打点にしない（issue #2360・規則 9.04(b)(1)）
        Assert.Equal(0, e.Rbi);
        // 失策は絵で投げた野手に付く（中継なら中継に入った野手。issue #2359）
        Assert.Equal(miss.FromRole, Assert.Single(e.ThrowErrors).Role);
        // 捕り損ねる区間は送球が向かった塁の近くで終わる（逸れても数メートル以内）
        var field = new FieldGeometry();
        var target = baseName switch { "home" => new KokoSim.Engine.Core.Vector3D(0, 0, 0), "third" => field.ThirdBase, "second" => field.SecondBase, _ => field.FirstBase };
        Assert.True(Math.Sqrt(Math.Pow(miss.To.X - target.X, 2) + Math.Pow(miss.To.Z - target.Z, 2)) < 6.0,
            $"捕り損ねた点 {miss.To} が {baseName} から遠い");
    }

    /// <summary>
    /// 本物のプレーで、「！」の時刻が投げた瞬間になる（内野手だけ・issue #3582）。投げた瞬間＝エラーの時刻（塁に着くはずだった時刻）より前で、
    /// その時の球は投げた野手の手元にある。外野からの返球は今までどおり（null）。
    /// </summary>
    [Theory]
    [InlineData("of-grounder-runner-lf-lab", ForcedOutcome.WildPivotDoublePlay, true)]
    [InlineData("of-home-throw-single-2329", ForcedOutcome.WildThrowHome, false)]
    [InlineData("steal-sign-lab", ForcedOutcome.WildThrowThird, false)]
    public void TheMarkTime_IsTheRelease_OnlyForInfielders(string scenario, ForcedOutcome force, bool infield)
    {
        var (e, tried) = FirstWild(scenario, force, 30);
        Assert.True(e is not null, $"{tried} シードで悪送球が出ない");
        var play = PlayTimelineAdapter.ToPlaybackPlay(e!.Timeline!);
        var error = play.Judgements.Last(j => j.Kind == JudgementKind.Error);
        var release = PlaybackEvaluator.InfieldWildThrowReleaseTime(play, error.T);
        Assert.Equal(infield, release is not null);
        if (release is not { } at) return;
        Assert.InRange(error.T - at, 0.2, 2.0);
        var who = PlaybackEvaluator.ErrorFielderFromBall(play, error.T)!.Value;
        var ball = PlaybackEvaluator.BallAt(play, at)!.Value;
        var man = PlaybackEvaluator.FielderAt(play, who, at).Pos;
        Assert.InRange(Math.Sqrt(Math.Pow(ball.X - man.X, 2) + Math.Pow(ball.Y - man.Y, 2)), 0, 2.5);
    }

    [Theory]
    [InlineData("steal-sign-lab", 1)]          // 二盗の企図中の一塁走者（A2）
    [InlineData("steal-third-safe-lab", 2)]    // 三盗の企図中の二塁走者（A3）
    public void ForcedWildReturnThrow_RunnerGoesToTheNextBase_WithAnError(string scenario, int fromBase)
    {
        // 走者が走っている間に内野手がライナーを捕り、飛び出した走者への戻し送球が抜ける（issue #2359・撮影レシピ wild-return-throw-2359）
        var (e, tried) = FirstWild(scenario, ForcedOutcome.WildReturnThrow, 30);
        Assert.True(e is not null, $"{tried} シードで戻し送球の悪送球が出ない");
        var tl = e!.Timeline;
        Assert.NotNull(tl);
        Assert.Equal(KokoSim.Engine.Match.AtBat.PlateAppearanceResult.InPlayOut, e.Result);
        var miss = Assert.Single(tl!.Ball, s => s.MissedBy is not null);
        Assert.True(miss.T1 > miss.T0);
        Assert.Equal(miss.FromRole, Assert.Single(e.ThrowErrors).Role);
        Assert.Contains(tl.Judgements, j => j.Kind == JudgementKind.Error);
        // 走者は次の塁まで進んでいる（最後のレッグの終点が次の塁）
        var field = new FieldGeometry();
        var next = fromBase == 1 ? field.SecondBase : field.ThirdBase;
        Assert.Contains(tl.Runners, l => !l.OutAtEnd && Math.Abs(l.To.X - next.X) < 0.5 && Math.Abs(l.To.Z - next.Z) < 0.5);
        Assert.NotEmpty(e.ThrowErrors);
    }
}
