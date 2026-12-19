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
}
