using System;
using System.Linq;
using KokoSim.Config;
using KokoSim.Engine.Core;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using Xunit;

namespace KokoSim.Engine.Tests.Debugging;

/// <summary>
/// 判定で余裕のあったセーフを、余裕のあるセーフに見せる（オーナー決定 2026-12-31「絵を判定に合わせる」・設計書12 §3.7.3）。
/// 以前は、早く着きすぎる返球を「タッチが0.2秒だけ間に合わない」時刻へそろえていて、余裕の生還まで全部が際どく見えた。
/// </summary>
public sealed class HomeEasySafeTests
{
    private static readonly CameraFraming FieldView = new(12.0, 2.0, 2.4, ThrowFollowsBall: true, HeldBallFollowsRunner: true,
        LooseBallFollowsChaser: true, ThrowBoxGrowsWithBall: true, KeepSubjectFramed: true, ReturnsToWide: false);

    private static PlayTimeline FirstPlay(string id)
    {
        Assert.True(DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet(id, out var def), id + " が無い");
        var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true }, 1UL);
        var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
        while (prog.PlayLog.Count == 0 && prog.AdvancePitch() == AdvancePitchResult.Pitch) { }
        return prog.PlayLog[0].Timeline!;
    }

    private static double Dist(PlaybackVec a, double x, double z) => Math.Sqrt(Math.Pow(a.X - x, 2) + Math.Pow(a.Y - z, 2));
    private static bool AtHome(TimelinePoint p) => Math.Abs(p.X) < 0.5 && Math.Abs(p.Z) < 0.5;

    private static RunnerLeg? LastHome(PlayTimeline tl)
        => tl.Runners.Where(r => AtHome(r.To) && !AtHome(r.From) && !r.OutAtEnd).OrderBy(r => r.T1).LastOrDefault();

    /// <summary>二塁か三塁へ、手前の塁から進むレッグか（一塁を回って歩いて戻る打者走者・塁で待つ走者は数えない）。</summary>
    private static bool TakesNextBase(RunnerLeg r)
    {
        static double D(TimelinePoint a, double x, double z) => Math.Sqrt(Math.Pow(a.X - x, 2) + Math.Pow(a.Z - z, 2));
        return (D(r.To, 0, 38.79) < 1.0 || D(r.To, -19.4, 19.4) < 1.0) && D(r.From, r.To.X, r.To.Z) > 10.0;
    }

    /// <summary>捕手は、還ってくる走者の通り道（三塁線を本塁の先へ延ばした線）から離れて立つ。</summary>
    private static void AssertCatcherClearsTheLane(PlaybackPlay play, double t)
    {
        var at = PlaybackEvaluator.FielderAt(play, FieldPosition.Catcher, t).Pos;
        Assert.True(Math.Abs(at.X + at.Y) / Math.Sqrt(2.0) > 1.0, $"捕手が走者の通り道に立っている（{at.X:F1}, {at.Y:F1}）");
        Assert.InRange(Dist(at, 0, 0), 0.0, 2.0);
    }

    [Fact]
    public void VeryEasyRun_CutoffManHoldsTheBall_AndTheCameraShowsTheRunnerScore()
    {
        var tl = FirstPlay("home-easy-cut-lab");
        var cutAt = Assert.NotNull(tl.HomeThrowCutAt); var home = LastHome(tl)!;
        var only = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Throw);
        Assert.Null(only.ToBase);
        Assert.Equal(cutAt, only.T1, 6);
        Assert.True(cutAt < home.T1 - 1.0, "止めるのは、走者がまだ三塁と本塁のあいだに居るとき");

        var play = PlayTimelineAdapter.ToPlaybackPlay(tl);
        Assert.InRange(Dist(PlaybackEvaluator.FielderAt(play, only.ToRole!.Value, cutAt).Pos, only.To.X, only.To.Z), 0.0, 0.7);
        AssertCatcherClearsTheLane(play, home.T1);

        // 走者が還る瞬間から終わりまで、本塁が枠の中にある（打者走者や、球を持って立つ内野手へ流れない）
        var plan = CameraPlanBuilder.Build(play, FieldView);
        for (var t = home.T1 - 0.3; t <= play.Dur; t += 0.1)
        {
            var v = CameraEvaluator.ViewportAt(plan, t);
            Assert.True(Math.Sqrt(v.Cx * v.Cx + v.Cy * v.Cy) < 6.0, $"{t:F1}秒に、カメラが本塁から離れている（{v.Cx:F1}, {v.Cy:F1}）");
        }
    }

    [Fact]
    public void EasyRun_ThrowComesHomeAfterTheRunner()
    {
        var tl = FirstPlay("home-easy-late-lab");
        Assert.True(tl.HomeEasySafe);
        Assert.Null(tl.HomeThrowCutAt);
        var home = LastHome(tl)!; var last = tl.Ball.Last(b => b.Kind == BallSegmentKind.Throw);
        Assert.Equal("home", last.ToBase);
        Assert.True(last.T1 > home.T1, $"球 {last.T1:F2} が走者 {home.T1:F2} より先に着いている");
        var play = PlayTimelineAdapter.ToPlaybackPlay(tl);
        AssertCatcherClearsTheLane(play, last.T1);
        Assert.InRange(Dist(PlaybackEvaluator.FielderAt(play, FieldPosition.Catcher, last.T1).Pos, last.To.X, last.To.Z), 0.3, 0.9);
    }

    /// <summary>普通の試合を通しで回し、余裕のセーフの絵で球が走者より先に本塁へ着かないことと、3つの絵がどれも出ることを見る。</summary>
    [Fact]
    public void FullGames_EasyRunsNeverLookClose()
    {
        int cut = 0, late = 0, close = 0;
        for (var i = 0; i < 60; i++)
        {
            var rng = new Xoshiro256Random(0xC200UL + (ulong)i * 7919UL);
            var prog = new MatchProgression(StrengthTeamFactory.Create(50, "A", rng.Fork(1)), StrengthTeamFactory.Create(50, "B", rng.Fork(2)),
                new GameContext { CaptureTimelines = true }, (ulong)i + 1);
            while (prog.Advance()) { }
            foreach (var e in prog.PlayLog)
            {
                if (e.Timeline is not { } tl || LastHome(tl) is not { } home) continue;
                var last = tl.Ball.LastOrDefault(b => b.Kind == BallSegmentKind.Throw);
                if (tl.HomeThrowCutAt is { } at)
                {
                    cut++;
                    Assert.True(tl.HomeEasySafe);
                    Assert.True(at < home.T1 && last!.ToBase is null);
                    // 止めたあとに、ほかの走者が先の塁へ進む絵にしない（球を持った内野手の目の前で走ることになる）
                    Assert.True(!tl.Runners.Any(r => !r.OutAtEnd && r.T1 > at && TakesNextBase(r)), $"試合{i}: 球を止めたあとに、走者が先の塁へ進んでいる");
                }
                else if (tl.HomeEasySafe)
                {
                    late++;
                    Assert.True(last!.T1 >= home.T1 - 1e-6, $"試合{i}: 余裕のセーフなのに、球が {home.T1 - last.T1:F2} 秒先に着いた");
                }
                else if (last is { ToBase: "home", TagSeconds: { } tag } && last.T1 < home.T1 && last.T1 + tag > home.T1) close++;
            }
        }
        Assert.True(cut >= 20 && late >= 60 && close >= 3, $"止める {cut}・投げるが後 {late}・際どい {close}");
        Assert.True(close * 2 < cut + late, $"際どいセーフ {close} が、余裕のセーフ {cut + late} の半分より多い");
    }
}
