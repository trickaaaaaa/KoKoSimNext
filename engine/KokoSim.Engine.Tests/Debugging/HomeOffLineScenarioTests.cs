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
/// 横へそれた本塁への送球の撮影シナリオ（issue #3550・home-offline-*-lab）が狙いどおりの場面になり、
/// 捕手が「動いて捕る→戻ってタッチ」の絵になっていること。係数が動いて崩れたら、シードを選び直す。
/// </summary>
public sealed class HomeOffLineScenarioTests
{
    [Theory]
    [InlineData("home-offline-out-lab", true, 2.0, 3.5)]
    [InlineData("home-offline-out-third-lab", true, -2.0, -1.0)]
    [InlineData("home-offline-safe-lab", false, 3.0, 4.5)]
    public void CatcherMovesToTheBall_AndComesBackToTag(string id, bool outAtHome, double minX, double maxX)
    {
        Assert.True(DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet(id, out var def), id + " が無い");
        var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true }, 1UL);
        var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
        while (prog.PlayLog.Count == 0 && prog.AdvancePitch() == AdvancePitchResult.Pitch) { }
        var tl = prog.PlayLog[0].Timeline!;

        var throwHome = Assert.Single(tl.Ball, b => b.TagSeconds is not null);
        Assert.InRange(throwHome.To.X, minX, maxX);
        var tagAt = throwHome.T1 + throwHome.TagSeconds!.Value;
        var carry = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Carry && b.ToBase == "home");
        Assert.Equal(tagAt, carry.T1, 6);

        var play = PlayTimelineAdapter.ToPlaybackPlay(tl);
        double Gap(double t, double x, double z)
        {
            var at = PlaybackEvaluator.FielderAt(play, FieldPosition.Catcher, t).Pos;
            return Math.Sqrt(Math.Pow(at.X - x, 2) + Math.Pow(at.Y - z, 2));
        }
        Assert.InRange(Gap(throwHome.T1, throwHome.To.X, throwHome.To.Z), 0.0, 0.7);   // 捕る瞬間、球の所に居る
        Assert.InRange(Gap(tagAt, 0, 0), 0.0, 0.8);                                    // タッチし終える時、本塁に居る
        Assert.All(tl.Moves.Where(m => m.Role == FieldPosition.Catcher).Zip(tl.Moves.Where(m => m.Role == FieldPosition.Catcher).Skip(1)),
            p => Assert.True(p.Second.T0 >= p.First.T1 - 1e-9, "捕手の動きが重なっている"));

        // カメラは終わりまで本塁に据える（打者走者が一塁へ戻る動きへ流れない）
        var framing = new CameraFraming(12.0, 2.0, 2.4, ThrowFollowsBall: true, HeldBallFollowsRunner: true,
            LooseBallFollowsChaser: true, ThrowBoxGrowsWithBall: true, KeepSubjectFramed: true, ReturnsToWide: false);
        var end = CameraPlanBuilder.Build(play, framing)[^1];
        Assert.InRange(Math.Sqrt(end.Cx * end.Cx + end.Cy * end.Cy), 0.0, 6.0);

        var runner = tl.Runners.Where(r => Math.Abs(r.To.X) + Math.Abs(r.To.Z) < 0.5).OrderByDescending(r => r.OutAtEnd).First();
        Assert.Equal(outAtHome, runner.OutAtEnd);
        if (outAtHome) Assert.True(runner.T1 >= tagAt - 1e-6, "タッチが間に合わないのにアウト");
        else Assert.InRange(runner.T1, throwHome.T1, tagAt);
    }
}
