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
/// 一塁手の「止まって捕る・投げる」（issue #1853）の絵を撮るシナリオ（data/debug/scenarios.yaml の dp-363-lab /
/// dp-36-tag-lab / first-grounder-3u-lab）が、最初の打席で宣言どおりの場面になること。強制発動は使わず自然な解決をシードで固定している。
/// 係数変更で結果が動いたら、このテストが赤くなる→シードを選び直す。
/// </summary>
public sealed class FirstBasemanScenarioTests
{
    private static PlayTimeline FirstAtBat(string id)
    {
        Assert.True(DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet(id, out var def), id + " が無い");
        Assert.Null(def.Force);
        var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true, CapturePitches = true }, 1UL);
        var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
        Assert.True(prog.Advance(), "最初の打席が確定しない");
        var tl = prog.PlayLog[^1].Timeline;
        Assert.NotNull(tl);
        return tl!;
    }

    [Fact]
    public void Dp363_FirstBasemanThrowsToSecondWithoutMoving_ThenReturnsToReceiveTheRelay()
    {
        var tl = FirstAtBat("dp-363-lab");
        var toSecond = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Throw && b.ToBase == "second");
        Assert.Equal(FieldPosition.FirstBase, toSecond.FromRole);
        var relay = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Throw && b.ToBase == "first");
        Assert.Equal(2, tl.Judgements.Count(j => j.Kind == JudgementKind.Out));

        // 捕ってから投げるまで一塁手の体は動かない（走りながら投げない）
        var play = PlayTimelineAdapter.ToPlaybackPlay(tl);
        var catchAt = play.Ball.OfType<EndpointBallSegment>().First(b => b.Kind == BallSegmentKind.Roll).T1;
        var atCatch = PlaybackEvaluator.FielderAt(play, FieldPosition.FirstBase, catchAt).Pos;
        for (var f = 0.25; f <= 1.0; f += 0.25)
        {
            var t = catchAt + (toSecond.T0 - catchAt) * f;
            var p = PlaybackEvaluator.FielderAt(play, FieldPosition.FirstBase, t).Pos;
            Assert.True(System.Math.Abs(p.X - atCatch.X) + System.Math.Abs(p.Y - atCatch.Y) < 1e-6, $"投げる前（t={t:F2}）に一塁手が動いている");
        }

        // 転送の到達では受け手が一塁に居る（一塁手が戻る or 投手がカバー。受け手と動きが食い違わない）
        Assert.NotNull(relay.ToRole);
        var field = new FieldGeometry();
        var at = PlaybackEvaluator.FielderAt(play, relay.ToRole!.Value, relay.T1).Pos;
        var dx = at.X - field.FirstBase.X;
        var dz = at.Y - field.FirstBase.Z;
        Assert.True(System.Math.Sqrt(dx * dx + dz * dz) < 4.5, $"転送の到達で受け手（{relay.ToRole}）が一塁に居ない");
    }

    [Fact]
    public void Dp36Tag_StepsOnFirstThenTagsRunnerAtSecond()
    {
        // 3-6 のタッチ併殺（issue #2618）: 一塁手が自分で一塁を踏み、そのあと二塁へ1本だけ投げて一塁走者にタッチする。
        var tl = FirstAtBat("dp-36-tag-lab");
        var carry = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Carry && b.ToBase == "first");
        Assert.Equal(FieldPosition.FirstBase, carry.FromRole);
        var toSecond = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Throw);
        Assert.Equal(("second", FieldPosition.FirstBase), (toSecond.ToBase, toSecond.FromRole!.Value));
        Assert.True(toSecond.T0 >= carry.T1 - 1e-9, "一塁を踏む前に投げている");

        var batter = tl.Runners.First(r => r.Label == "打");   // 次のレッグは一塁を駆け抜けたあとの動き
        var runner = Assert.Single(tl.Runners, r => r.Label != "打" && r.OutAtEnd);
        Assert.True(batter.OutAtEnd && batter.T1 >= carry.T1 - 1e-9, "打者が、一塁を踏まれるより先に着いている");
        Assert.True(runner.T1 >= toSecond.T1 - 1e-9, "走者が、タッチより先に二塁へ着いている");
        Assert.Equal(2, tl.Judgements.Count(j => j.Kind == JudgementKind.Out));
    }

    [Fact]
    public void FirstGrounder3U_GathersTheBallBeforeCarryingItToTheBase()
    {
        var tl = FirstAtBat("first-grounder-3u-lab");
        var carry = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Carry && b.ToBase == "first");
        Assert.Equal(FieldPosition.FirstBase, carry.FromRole);
        var roll = tl.Ball.Last(b => b.Kind == BallSegmentKind.Roll || b.Kind == BallSegmentKind.Bounce);
        // 捕球のあと、運びが始まるまでに間がある
        Assert.True(carry.T0 > roll.T1 + 0.05, $"捕る間が無い（捕球 {roll.T1:F3}s → 運び {carry.T0:F3}s）");
        var leg = Assert.Single(tl.Moves, m => m.Role == FieldPosition.FirstBase && m.Task == FielderTask.CoverBase);
        Assert.Equal(carry.T0, leg.T0, 6);
        Assert.Equal(carry.T1, leg.T1, 6);
    }
}
