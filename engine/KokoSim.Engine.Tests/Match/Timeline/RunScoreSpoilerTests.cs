using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// 得点の表示が、プレーの結果を先にばらさないこと（オーナー指示 2026-12-31「ネタバレにならんように頼むよ」・issue #3589）。
/// 実際の試合の打球で、点を出す時刻が「その点が入るとわかる瞬間」より早くないかを見る。
/// </summary>
public sealed class RunScoreSpoilerTests
{
    private readonly ITestOutputHelper _out;
    public RunScoreSpoilerTests(ITestOutputHelper o) => _out = o;

    private static bool Runs(PlaybackRun x) => Math.Abs(x.To.X - x.From.X) + Math.Abs(x.To.Y - x.From.Y) > 5.0;

    /// <summary>最初の点を出す時刻が早すぎる理由。無ければ null。</summary>
    private static string? Spoils(PlaybackPlay play, int runs, int outsBefore, bool forceAtSecond)
    {
        var first = PlaybackDisplaySync.RunScoreTimes(play, runs, 0.5, outsBefore)[0];
        var fly = play.Ball.OfType<EndpointBallSegment>().FirstOrDefault(b => b.Kind == BallSegmentKind.Flight);
        if (fly is not null && first < fly.T1 - 1e-6) return $"打球が落ちる・捕られる（{fly.T1:F2}秒）前";
        foreach (var j in play.Judgements)
            if (j.Kind == JudgementKind.Fair && first < PlaybackEvaluator.DisplayTime(j) - 1e-6) return $"フェアの判定（{PlaybackEvaluator.DisplayTime(j):F2}秒）の前";
        var infield = play.Ball.OfType<EndpointBallSegment>().FirstOrDefault(b => b.Kind is BallSegmentKind.Throw or BallSegmentKind.Carry)
            ?.FromRole is { } f && f is not (FieldPosition.LeftField or FieldPosition.CenterField or FieldPosition.RightField);
        var batter = play.Runners.FirstOrDefault(r => r.Label == "打")?.Segs.FirstOrDefault(Runs);
        if (batter is { OutAtEnd: false } && play.HomeRun is null && (outsBefore >= 2 || (outsBefore == 1 && forceAtSecond && infield)) && first < batter.T1 - 1e-6)
            return $"打者が一塁に生きる（{batter.T1:F2}秒）前";
        return null;
    }

    [Fact]
    public void FullGames_NeverShowARunBeforeThePlayIsDecided()
    {
        var bad = new List<string>(); int plays = 0, flies = 0;
        for (var i = 0; i < 120; i++)
        {
            var rng = new Xoshiro256Random(0xC200UL + (ulong)i * 7919UL);
            var prog = new MatchProgression(StrengthTeamFactory.Create(45, "A", rng.Fork(1)), StrengthTeamFactory.Create(55, "B", rng.Fork(2)),
                new GameContext { CaptureTimelines = true }, (ulong)i + 1);
            while (prog.Advance())
            {
                // 打席の得点（暴投など、打つ前に入った点は含まない打席だけを見る）
                if (prog.Current is not { Play: { } play } pa || pa.RunsScored <= 0) continue;
                if (play.Runners.Count(r => r.Segs.Any(x => Runs(x) && !x.OutAtEnd && Math.Abs(x.To.X) + Math.Abs(x.To.Y) < 0.5)) != pa.RunsScored) continue;
                plays++; if (play.Ball.OfType<EndpointBallSegment>().Any(b => b.Kind == BallSegmentKind.Flight && b.T1 - b.T0 > 2.5)) flies++;
                if (Spoils(play, pa.RunsScored, pa.OutsBefore, false) is { } why) bad.Add($"試合{i} {pa.OutsBefore}死 {play.Result}: {why}");
            }
        }
        _out.WriteLine($"点の入った打球 {plays}（うち高い飛球 {flies}）");
        Assert.True(plays > 500 && flies > 100, $"打球 {plays}・高い飛球 {flies}");
        Assert.Empty(bad);
    }

    /// <summary>1アウト一・三塁の内野ゴロ。併殺になれば無得点なので、くずれたとわかるまで点を出さない。</summary>
    [Fact]
    public void OneOutRunnersOnTheCorners_WaitsUntilTheDoublePlayFails()
    {
        var bad = new List<string>(); var scored = 0;
        for (var i = 0; i < 1500; i++)
        {
            var rng = new Xoshiro256Random(0xD900UL + (ulong)i * 7919UL);
            var prog = new MatchProgression(StrengthTeamFactory.Create(50, "A", rng.Fork(1)), StrengthTeamFactory.Create(50, "B", rng.Fork(2)),
                new GameContext { CaptureTimelines = true }, (ulong)i + 1, new ScenarioStart { Inning = 3, Outs = 1, OnFirst = true, OnThird = true });
            for (var k = 0; k < 40 && prog.PlayLog.Count == 0; k++) prog.AdvancePitch();
            if (prog.PlayLog.Count == 0 || prog.PlayLog[0] is not { OutsBefore: 1, BaseFirstBefore: true, BaseThirdBefore: true, Timeline: { } tl }) continue;
            var play = PlayTimelineAdapter.ToPlaybackPlay(tl); var runs = prog.Snapshot().AwayLine.Runs; if (runs <= 0) continue;
            scored++; if (Spoils(play, runs, 1, true) is { } why) bad.Add($"種{i} {play.Result}: {why}");
        }
        Assert.True(scored > 200, $"点の入った打球 {scored}");
        Assert.Empty(bad);
    }
}
