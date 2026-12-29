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
/// フェンスの跳ね返りの撮影場面（issue #2395）。先頭打者の打球がフェンスに当たり、狙った外野手が処理する。
/// 係数の変更で崩れたら、data/debug/scenarios.yaml の seed を選び直す。
/// </summary>
public sealed class CaromScenarioTests
{
    [Theory]
    [InlineData("of-carom-left-lab", FieldPosition.LeftField)]
    [InlineData("of-carom-center-lab", FieldPosition.CenterField)]
    [InlineData("of-carom-right-lab", FieldPosition.RightField)]
    [InlineData("of-carom-short-lab", FieldPosition.CenterField)]   // 跳ね返りが0.5m未満
    public void FirstBatter_HitsTheFence(string id, FieldPosition fielder)
    {
        Assert.True(DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet(id, out var def));
        var b = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true }, 1UL);
        var prog = new MatchProgression(b.Away, b.Home, b.Ctx, b.Seed, b.Start);
        for (var k = 0; k < 40 && prog.PlayLog.Count == 0; k++) prog.Advance();

        var first = prog.PlayLog[0];
        var hit = first.Timeline!.Captions.FirstOrDefault(c => c.Text == "フェンス直撃！");
        Assert.True(hit is not null, $"フェンスに当たっていない（{first.Result}）＝seed を選び直す");
        Assert.Equal(fielder, first.FieldedBy);

        // 球は当たった点から捕る時刻まで転がり、外野手はその時刻に手の届く所に居る（届かないまま投げない）。
        // 球がフェンス際にあるときは体が柵の0.6m手前までしか行けないので、1.5m まで許す
        var rebound = Assert.Single(first.Timeline!.Ball, s => s.Kind == BallSegmentKind.Roll && Math.Abs(s.T0 - hit!.T) < 1e-6);
        var at = PlaybackEvaluator.FielderAt(PlayTimelineAdapter.ToPlaybackPlay(first.Timeline!), fielder, rebound.T1).Pos;
        var gap = Math.Sqrt(Math.Pow(at.X - rebound.To.X, 2) + Math.Pow(at.Y - rebound.To.Z, 2));
        Assert.True(gap <= 1.5, $"球まで {gap:F1}m 届いていない");
    }

    /// <summary>フェンス際で拾ってすぐ投げる場面（issue #2451）。体の中心がフェンスの 0.75m 以内まで行き、着いて1.5秒以内に投げる。</summary>
    [Theory]
    [InlineData("of-wall-left-lab", FieldPosition.LeftField)]
    [InlineData("of-wall-center-lab", FieldPosition.CenterField)]
    [InlineData("of-wall-right-lab", FieldPosition.RightField)]
    public void FirstBatter_IsPickedUpAtTheWallAndThrownBack(string id, FieldPosition fielder)
    {
        var (play, field, result) = FirstPlay(id);
        Assert.NotEqual(PlateAppearanceResult.HomeRun, result);
        var arrive = ArrivalAtFence(play, field, fielder, 0.75);
        Assert.True(arrive is not null, $"フェンス際まで行っていない（{result}）＝seed を選び直す");
        var release = play.Ball.First(s => s.FromRole == fielder && s.T0 >= arrive).T0;
        Assert.InRange(release - arrive!.Value, 0.0, 1.5);
    }

    /// <summary>本塁打を見送る場面（issue #2451）。狙った外野手がフェンスの 1.0m 手前まで追う。</summary>
    [Theory]
    [InlineData("hr-watch-left-lab", FieldPosition.LeftField)]
    [InlineData("hr-watch-center-lab", FieldPosition.CenterField)]
    [InlineData("hr-watch-right-lab", FieldPosition.RightField)]
    public void FirstBatter_HomeRunIsWatchedAtTheFence(string id, FieldPosition fielder)
    {
        var (play, field, result) = FirstPlay(id);
        Assert.True(result == PlateAppearanceResult.HomeRun, $"本塁打でない（{result}）＝seed を選び直す");
        Assert.NotNull(ArrivalAtFence(play, field, fielder, 1.05));
    }

    /// <summary>「打った瞬間」の本塁打を投手が振り返る場面（issue #3471）。左・中・右へ打ち分けている。</summary>
    [Theory]
    [InlineData("hr-nodoubt-left-lab", -45, -15)]
    [InlineData("hr-nodoubt-center-lab", -10, 10)]
    [InlineData("hr-nodoubt-right-lab", 15, 45)]
    public void FirstBatter_HitsANoDoubtHomeRun(string id, double fromDeg, double toDeg)
    {
        var (play, _, result) = FirstPlay(id);
        Assert.True(result == PlateAppearanceResult.HomeRun && play.HomeRun == HomeRunStyle.NoDoubt, $"打った瞬間の本塁打でない（{result}・{play.HomeRun}）＝seed を選び直す");
        var end = play.Ball.Select(s => s.At(s.T1 - s.T0)).MaxBy(b => b.X * b.X + b.Y * b.Y);   // いちばん遠くへ行った所
        Assert.InRange(Math.Atan2(end.X, end.Y) * 180 / Math.PI, fromDeg, toDeg);
    }

    private static (PlaybackPlay Play, FieldGeometry Field, PlateAppearanceResult Result) FirstPlay(string id)
    {
        Assert.True(DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet(id, out var def));
        var b = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true }, 1UL);
        var prog = new MatchProgression(b.Away, b.Home, b.Ctx, b.Seed, b.Start);
        for (var k = 0; k < 40 && prog.PlayLog.Count == 0; k++) prog.Advance();
        var first = prog.PlayLog[0];
        return (PlayTimelineAdapter.ToPlaybackPlay(first.Timeline!), b.Ctx.Field, first.Result);
    }

    private static double? ArrivalAtFence(PlaybackPlay play, FieldGeometry field, FieldPosition fielder, double withinM)
        => play.Moves.TryGetValue(fielder, out var moves)
            ? moves.Where(m => field.FenceDistance(Math.Atan2(m.To.X, m.To.Y)) - Math.Sqrt(m.To.X * m.To.X + m.To.Y * m.To.Y) <= withinM)
                .Select(m => (double?)m.T1).FirstOrDefault()
            : null;
}
