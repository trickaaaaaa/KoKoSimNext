using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using KokoSim.Engine.Tests.Match.Fielding;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// 塁を回って次へ進む走者のレッグは、手前でふくらむ弧で描く（issue #1928・表示専用）。
/// 塁への到達時刻（判定の時計）・端点は変えず、経路だけを弧にする。
/// </summary>
public sealed class RunnerRoundingArcTests
{
    private static readonly FieldGeometry Field = new();
    private static readonly BaserunningCoefficients Baserunning = new();
    private static readonly FieldingCoefficients Fielding = new();
    private static readonly TimelinePoint Home = new(0, 0);

    private static TimelinePoint Pt(KokoSim.Engine.Core.Vector3D p) => new(p.X, p.Z);

    private static PlayTimeline Build(IReadOnlyList<RunnerMove> moves)
    {
        var play = FieldingPlayFixtures.OutfieldHit(
            FieldPosition.CenterField, landingX: 0, landingZ: 78.0, fieldedAtSeconds: 3.4);
        var tl = TimelineBuilder.BuildBattedBall(
            play, Field.StandardAlignment(), Field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        return TimelineBuilder.AppendRunnerLegs(tl, moves, Field, Baserunning, Fielding);
    }

    private static Player Runner(int speed = 50) => new() { Name = "走者", Speed = speed, Baserunning = 50 };

    private static PlaybackVec V(TimelinePoint p) => new(p.X, p.Z);

    private static double Len(PlaybackVec a, PlaybackVec b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    [Fact]
    public void SecondToHome_BendsBeforeThird_AndTheLastLegIsStraight()
    {
        var r = Runner();
        var tl = Build(new List<RunnerMove> { new(r, 2, 4, Out: false) });
        var legs = tl.Runners.Where(l => l.Label == "走1" && l.T1 > l.T0 && l.From != l.To).OrderBy(l => l.T0).ToList();
        var toThird = Assert.Single(legs, l => l.To == Pt(Field.ThirdBase));
        var toHome = Assert.Single(legs, l => l.To == Home);
        Assert.NotNull(toThird.Curve);
        Assert.Null(toHome.Curve);
    }

    [Fact]
    public void ArrivalTimesAndEndpoints_StayOnTheVerdictClock()
    {
        foreach (var (from, to) in new[] { (2, 4), (1, 3), (1, 4) })
        {
            var r = Runner(60);
            var tl = Build(new List<RunnerMove> { new(r, from, to, Out: false) });
            var last = tl.Runners.Where(l => l.Label == "走1" && l.T1 > l.T0).Max(l => l.T1);
            var expected = TimelineBuilder.ContactAt + HomePlayResolver.RunnerTimeSeconds(r, from, to, Field, Baserunning);
            Assert.Equal(expected, last);
        }
    }

    [Fact]
    public void Arc_IsOutsideTheDiamond_StaysCloseToTheChord_AndKeepsAnEvenSpeed()
    {
        var r = Runner();
        var tl = Build(new List<RunnerMove> { new(r, 2, 4, Out: false) });
        var leg = tl.Runners.Single(l => l.Label == "走1" && l.To == Pt(Field.ThirdBase));
        var curve = leg.Curve!.Value;
        var from = V(leg.From);
        var to = V(leg.To);
        var c = new PlaybackCurve(V(curve.C1), V(curve.C2));

        var chord = Len(from, to);
        double arc = 0, maxOffset = 0, minStep = double.MaxValue, maxStep = 0;
        var prev = from;
        const int n = 40;
        for (var i = 1; i <= n; i++)
        {
            var p = PlaybackEvaluator.CurvePoint(from, c, to, i / (double)n);
            var step = Len(prev, p);
            arc += step; minStep = Math.Min(minStep, step); maxStep = Math.Max(maxStep, step);
            // 塁間の直線からの距離（外側＝ホームから遠い側が正）
            var nx = (to.Y - from.Y) / chord; var ny = -(to.X - from.X) / chord;
            var off = (p.X - from.X) * nx + (p.Y - from.Y) * ny;
            maxOffset = Math.Max(maxOffset, Math.Abs(off));
            prev = p;
        }
        Assert.True(maxOffset > 1.5, $"ふくらみが小さすぎる: {maxOffset:F2}m");
        Assert.True(maxOffset < 5.0, $"ふくらみが大きすぎる: {maxOffset:F2}m");
        Assert.True(arc / chord < 1.08, $"弧が長すぎて速さが跳ねる: {arc / chord:F3}");
        Assert.True(maxStep / minStep < 1.1, $"弧の上で速さが一定でない: {maxStep / minStep:F3}");
        Assert.Equal(to, PlaybackEvaluator.CurvePoint(from, c, to, 1.0));
    }

    [Fact]
    public void Arc_ArrivesAtTheBaseHeadingForTheNextBase()
    {
        var r = Runner();
        var tl = Build(new List<RunnerMove> { new(r, 2, 4, Out: false) });
        var leg = tl.Runners.Single(l => l.Label == "走1" && l.To == Pt(Field.ThirdBase));
        var c = new PlaybackCurve(V(leg.Curve!.Value.C1), V(leg.Curve!.Value.C2));
        var to = V(leg.To);
        var before = PlaybackEvaluator.CurvePoint(V(leg.From), c, to, 0.97);
        var inDir = (X: to.X - before.X, Y: to.Y - before.Y);
        var outDir = (X: 0 - to.X, Y: 0 - to.Y);   // 三塁→本塁
        var cos = (inDir.X * outDir.X + inDir.Y * outDir.Y) / (Math.Sqrt(inDir.X * inDir.X + inDir.Y * inDir.Y) * Math.Sqrt(outDir.X * outDir.X + outDir.Y * outDir.Y));
        Assert.True(cos > 0.9, $"塁を踏む手前でもう次の塁を向いていない: cos={cos:F3}");
    }

    [Fact]
    public void FirstToThird_BendsAtSecond()
    {
        var r = Runner();
        var tl = Build(new List<RunnerMove> { new(r, 1, 3, Out: false) });
        var toSecond = tl.Runners.Single(l => l.Label == "走1" && l.To == Pt(Field.SecondBase));
        var toThird = tl.Runners.Single(l => l.Label == "走1" && l.To == Pt(Field.ThirdBase));
        Assert.NotNull(toSecond.Curve);
        Assert.Null(toThird.Curve);
    }

    [Fact]
    public void BatterDouble_BendsAroundFirst_ButASingleStaysStraight()
    {
        var batter = Runner();
        var dbl = Build(new List<RunnerMove> { new(batter, 0, 2, Out: false) });
        var toFirst = dbl.Runners.First(l => l.Label == "打" && l.To == Pt(Field.FirstBase) && l.From == Home);
        Assert.NotNull(toFirst.Curve);
        Assert.Null(dbl.Runners.Single(l => l.Label == "打" && l.To == Pt(Field.SecondBase)).Curve);

        var single = Build(new List<RunnerMove> { new(batter, 0, 1, Out: false) });
        Assert.All(single.Runners, l => Assert.Null(l.Curve));
    }

    [Fact]
    public void NoBendWhenTheRunnerStopsAtTheBase()
    {
        var r = Runner();
        var tl = Build(new List<RunnerMove> { new(r, 2, 3, Out: false), });
        Assert.All(tl.Runners, l => Assert.Null(l.Curve));
        var home = Build(new List<RunnerMove> { new(Runner(), 3, 4, Out: false) });
        Assert.All(home.Runners, l => Assert.Null(l.Curve));
    }

    [Fact]
    public void RunnerAt_FollowsTheArc_AndHitsTheBaseAtTheLegEnd()
    {
        var r = Runner();
        var tl = Build(new List<RunnerMove> { new(r, 2, 4, Out: false) });
        var play = PlayTimelineAdapter.ToPlaybackPlay(tl);
        var runner = play.Runners.Single(x => x.Label == "走1");
        var seg = runner.Segs.Single(s => Math.Abs(s.To.X - Field.ThirdBase.X) < 1e-6 && Math.Abs(s.To.Y - Field.ThirdBase.Z) < 1e-6);
        var mid = PlaybackEvaluator.RunnerAt(runner, (seg.T0 + seg.T1) / 2)!.Value;
        var straightMid = new PlaybackVec((seg.From.X + seg.To.X) / 2, (seg.From.Y + seg.To.Y) / 2);
        Assert.True(Len(mid, straightMid) > 0.3, "中間で直線上に居る＝弧になっていない");
        var end = PlaybackEvaluator.RunnerAt(runner, seg.T1)!.Value;
        Assert.True(Len(end, seg.To) < 1e-6);
    }
}
