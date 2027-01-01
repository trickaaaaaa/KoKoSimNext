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
/// 捕手の送球が横へそれた二盗の撮影シナリオ（issue #3617・steal-offline-*-lab と steal-ontarget-out-lab）が狙いどおりの場面になり、
/// 受け手が「動いて捕る→戻ってタッチ」の絵になっていること。係数が動いて崩れたら、シードを選び直す。
/// </summary>
public sealed class StealOffLineScenarioTests
{
    /// <param name="minX">球が二塁に着く所の横の位置[m]（＋が一塁側）の範囲。</param>
    [Theory]
    [InlineData("steal-offline-out-lab", true, -2.5, -1.6)]
    [InlineData("steal-offline-out-runner-lab", true, 1.2, 2.2)]
    [InlineData("steal-offline-safe-lab", false, -2.6, -1.6)]
    [InlineData("steal-offline-safe-runner-lab", false, 1.2, 2.2)]
    [InlineData("steal-ontarget-out-lab", true, -0.6, 0.6)]
    public void FirstPitchSteal_ThrowGoesWhereTheSceneSays(string id, bool caught, double minX, double maxX)
    {
        Assert.True(DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet(id, out var def), id + " が無い");
        var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true, CapturePitches = true }, 1UL);
        var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
        for (var i = 0; i < 2 && prog.LastPitch is null; i++) prog.AdvancePitch();
        var play = prog.LastPitch?.StealPlay; Assert.True(play is not null, id + ": 初球で盗塁していない");

        var thrown = Assert.Single(play!.Ball.OfType<EndpointBallSegment>(), b => b.TagSeconds is not null);
        var end = thrown.At(thrown.T1 - thrown.T0);
        Assert.InRange(end.X, minX, maxX);
        Assert.Equal("second", thrown.ToBase); Assert.True(thrown.ToRole is FieldPosition.SecondBase or FieldPosition.Shortstop);   // 打者の左右で決まる（issue #3628）
        var run = play.Runners.Single(r => r.Label == "走").Segs[^1];
        Assert.Equal(caught, run.OutAtEnd); Assert.True(run.Slide);
        var tagAt = thrown.T1 + thrown.TagSeconds!.Value;
        Assert.Equal(caught, tagAt < run.T1);

        double Gap(double t, double x, double y) { var at = PlaybackEvaluator.FielderAt(play, thrown.ToRole!.Value, t).Pos; return Math.Sqrt(Math.Pow(at.X - x, 2) + Math.Pow(at.Y - y, 2)); }
        Assert.InRange(Gap(thrown.T1, end.X, end.Y), 0.0, 0.8);           // 捕る瞬間、球の所に居る
        Assert.InRange(Gap(tagAt, run.To.X, run.To.Y), 0.0, 0.8);         // タッチし終える時、塁に居る
        Assert.Equal(Math.Abs(end.X) > 1.0, play.Ball[^1] is EndpointBallSegment { Kind: BallSegmentKind.Carry, ToBase: "second" });   // 横で捕ったときだけ、塁へ運ぶ
    }
}
