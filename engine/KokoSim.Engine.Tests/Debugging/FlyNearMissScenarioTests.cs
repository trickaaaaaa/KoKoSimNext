using System;
using System.Linq;
using KokoSim.Config;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using Xunit;

namespace KokoSim.Engine.Tests.Debugging;

/// <summary>
/// 「外野手があと一歩届かない」場面のシナリオ（issue #1075 追記3・#1084・data/debug/scenarios.yaml の
/// fly-near-miss-*-lab）が、<b>最初の1打席でその打球を出す</b>こと。
/// 3Dの「届かない」芝居は追う向き（前・背走・横・その場）で収録を選ぶ（DuelStageRig.MissApproachAt と同じ分類を
/// ここでも計算する）。自然な試合では向きを狙って出せない＝撮影はこのシナリオで場面を作る。
/// 係数変更で打球が動いたら、このテストが赤くなる→シードを選び直す。
/// </summary>
public sealed class FlyNearMissScenarioTests
{
    [Theory]
    [InlineData("fly-near-miss-back-lab", "Back", false)]
    [InlineData("fly-near-miss-front-lab", "Forward", false)]
    [InlineData("fly-near-miss-left-lab", "Left", false)]
    [InlineData("fly-near-miss-right-lab", "Right", false)]
    [InlineData("fly-near-miss-fence-lab", "Back", true)]
    public void FirstPlateAppearance_IsAFlyThatJustClearsTheOutfielder(string id, string approach, bool nearFence)
    {
        Assert.True(DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet(id, out var def), $"{id} が無い");
        Assert.Null(def.Force);   // 強制発動は打球の軌道を作らない

        var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true, CapturePitches = true }, 1UL);
        var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
        Assert.True(prog.Advance(), "最初の打席が確定しない");

        var tl = prog.PlayLog[^1].Timeline;
        Assert.NotNull(tl);
        // 3D の「届かない」芝居が出る幅（DuelStageRig.MissMarginSeconds = 0.50）の内側で、捕れていない
        Assert.True(tl!.CatchMarginSeconds is { } m && m < 0 && m > -0.50,
            $"捕球余裕が「あと一歩届かない」幅に無い（{tl.CatchMarginSeconds}）");

        var play = PlayTimelineAdapter.ToPlaybackPlay(tl);
        var seg = play.Ball.First(b => b is EndpointBallSegment eb && eb.Kind == BallSegmentKind.Flight);
        double tEnd = seg.T1 - seg.T0;
        var end = seg.At(tEnd);

        // 落下点に一番近い外野手が追う
        var who = new[] { FieldPosition.LeftField, FieldPosition.CenterField, FieldPosition.RightField }
            .OrderBy(p => Dist2(PlaybackEvaluator.FielderAt(play, p, seg.T1).Pos, end)).First();
        Assert.True(Math.Sqrt(Dist2(PlaybackEvaluator.FielderAt(play, who, seg.T1).Pos, end)) <= 4.0,
            "着地の瞬間に落下点のそばに外野手が居ない（芝居の持ち主が決まらない）");

        Assert.Equal(approach, MissApproach(play, who, seg.T1 - 0.4, seg, tEnd));

        double bearing = Math.Atan2(end.X, end.Y);
        double toFence = built.Ctx.Field.FenceDistance(bearing) - Math.Sqrt(end.X * end.X + end.Y * end.Y);
        Assert.Equal(nearFence, toFence < 4.0);
    }

    /// <summary>外野手が取りに行く絵の撮影用の場面（issue #3651）: フェンスの前で跳ぶ／下がりながら捕る（球が左手側・右手側）。</summary>
    [Theory]
    [InlineData("wall-leap-center-lab", 0)]
    [InlineData("fly-back-run-catch-right-lab", -1)]
    [InlineData("fly-back-run-catch-left-lab", 1)]
    public void EffortScenes_ShowTheirPictureOnTheFirstPlateAppearance(string id, int side)
    {
        Assert.True(DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet(id, out var def), $"{id} が無い");
        var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true, CapturePitches = true }, 1UL);
        var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
        Assert.True(prog.Advance());
        var tl = prog.PlayLog[^1].Timeline!;
        if (side == 0) { Assert.Equal(FieldPosition.CenterField, tl.WallLeapBy); return; }

        Assert.Equal(PlateAppearanceResult.InPlayOut, prog.PlayLog[^1].Result);
        var play = PlayTimelineAdapter.ToPlaybackPlay(tl);
        var seg = play.Ball.First(b => b is EndpointBallSegment eb && eb.Kind == BallSegmentKind.Flight);
        var carry = tl.Moves.Single(m => m.Profile == MoveProfile.RunOut);
        Assert.Equal(seg.T1, carry.T0, 2);
        Assert.Equal(side, Math.Sign(SignedBallSide(play, carry.Role, seg.T1 - 0.3, seg, seg.T1 - seg.T0)));
    }

    /// <summary>打った直後から走り出す（issue #3651）の撮影用の場面: 20m以上走って、弾んだ球を走りながら掬う。</summary>
    [Fact]
    public void RunAtContact_StartsRightAway()
    {
        Assert.True(DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet("of-run-at-contact-lab", out var def));
        var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true, CapturePitches = true }, 1UL);
        var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
        Assert.True(prog.Advance());
        var tl = prog.PlayLog[^1].Timeline!;
        var fly = tl.Ball.First(b => b.Kind == BallSegmentKind.Flight);
        Assert.Contains(tl.Ball, b => b.Kind == BallSegmentKind.Bounce && Math.Abs(b.T0 - fly.T1) < 1e-3);
        var run = tl.Moves.Where(m => m.Role == FieldPosition.CenterField).OrderBy(m => m.T0).First();
        Assert.True(run.T0 - fly.T0 < 0.5, $"出足 {run.T0 - fly.T0:F2}s");
    }

    /// <summary>二塁を狙う判断（issue #3651）の撮影用の場面: 打者が二塁へ行き、送球と競って滑り込む。</summary>
    [Fact]
    public void SecondBaseHustle_SlidesInJustAheadOfTheTag()
    {
        Assert.True(DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet("second-base-hustle-lab", out var def));
        var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true, CapturePitches = true }, 1UL);
        var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
        Assert.True(prog.Advance());
        Assert.Equal(PlateAppearanceResult.Double, prog.PlayLog[^1].Result);
        Assert.Contains(ContestedSlides.Apply(prog.PlayLog[^1].Timeline!).Runners, r => r.Label == "打" && r.Slide);
    }

    /// <summary>走る向きから見た球の来る側[度]（正＝左手側）。</summary>
    private static double SignedBallSide(PlaybackPlay play, FieldPosition who, double t, PlaybackBallSegment seg, double tEnd)
    {
        var pa = PlaybackEvaluator.FielderAt(play, who, t - 1.0 / 60).Pos;
        var pb = PlaybackEvaluator.FielderAt(play, who, t + 1.0 / 60).Pos;
        var end = seg.At(tEnd);
        var back = seg.At(Math.Max(0, tEnd - 0.1));
        var ang = (Math.Atan2(back.Y - end.Y, back.X - end.X) - Math.Atan2(pb.Y - pa.Y, pb.X - pa.X)) * 180 / Math.PI;
        while (ang > 180) ang -= 360;
        while (ang < -180) ang += 360;
        return ang;
    }

    private static double Dist2(PlaybackVec p, PlaybackBall b) => (p.X - b.X) * (p.X - b.X) + (p.Y - b.Y) * (p.Y - b.Y);

    /// <summary>DuelStageRig.MissApproachAt の写し（走る向き vs 球が飛んでくる向き）。</summary>
    private static string MissApproach(PlaybackPlay play, FieldPosition who, double t, PlaybackBallSegment seg, double tEnd)
    {
        const double dt = 1.0 / 60;   // DuelStageRig.LocoSampleDt
        double ta = Math.Max(0, t - dt), tb = t + dt;
        var pa = PlaybackEvaluator.FielderAt(play, who, ta).Pos;
        var pb = PlaybackEvaluator.FielderAt(play, who, tb).Pos;
        double vx = (pb.X - pa.X) / (tb - ta), vy = (pb.Y - pa.Y) / (tb - ta);
        if (Math.Sqrt(vx * vx + vy * vy) < 1.2) return "Still";
        var end = seg.At(tEnd);
        var back = seg.At(Math.Max(0, tEnd - 0.1));
        double ang = (Math.Atan2(back.Y - end.Y, back.X - end.X) - Math.Atan2(vy, vx)) * 180 / Math.PI;
        while (ang > 180) ang -= 360;
        while (ang < -180) ang += 360;
        return Math.Abs(ang) < 45 ? "Forward" : Math.Abs(ang) > 135 ? "Back" : ang > 0 ? "Left" : "Right";
    }
}
