using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Tests.Match.Fielding;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// 1アウトからのゴロの併殺でチェンジになるとき、残りの走者も走る（issue #3488）。
///
/// <para>3アウト目になる併殺では判定側が残りの走者の進塁を解かない＝移動が1件も積まれないため、絵は
/// <see cref="TimelineBuilder.AppendHeldRunners"/> が足す。走らせるのが「打つ前が2アウト」のときだけだったので、
/// 二塁・三塁の走者がベースに立ったままだった（1.6試合に1回）。</para>
///
/// <para>フォースされている走者は打った瞬間に、フォースの無い走者は判定と同じ「打球を見てから」の遅れで走り出し、
/// 3アウト目が決まった瞬間に止まる（走り切らせない・監督決定 2026-08-13・案B）。表示専用。</para>
/// </summary>
public sealed class InningEndingDoublePlayRunnerTests
{
    private static readonly FieldGeometry Field = new();
    private static readonly BaserunningCoefficients C = new();
    private static readonly Player Runner = new() { Speed = 50, Baserunning = 50 };

    private static FieldingPlay Grounder(double fieldedAt = 1.4)
        => FieldingPlayFixtures.InfieldGrounder(FieldPosition.Shortstop, fieldedX: -8.0, fieldedZ: 38.0, fieldedAtSeconds: fieldedAt,
            throwArriveSeconds: fieldedAt + 1.6, batterToFirstSeconds: fieldedAt + 2.8);

    /// <summary>6-4-3 の併殺の時間表に、残りの走者を足したもの。</summary>
    private static PlayTimeline DoublePlay(bool second, bool third, bool endsInning, int outsBefore = 1, double fieldedAt = 1.4)
    {
        var play = Grounder(fieldedAt);
        var moves = new List<RunnerMove> { new(Runner, 1, 2, Out: true) { Force = true } };
        var tl = TimelineBuilder.BuildBattedBall(play, Field.StandardAlignment(), Field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        tl = TimelineBuilder.AppendRunnerLegs(tl, moves, Field, C, new FieldingCoefficients());
        tl = TimelineBuilder.AppendDoublePlayThrows(tl, play, Field, tl.Runners.First(r => r.Label == "打").T1, C);
        return TimelineBuilder.AppendHeldRunners(tl, first: true, second, third, Runner, second ? Runner : null, third ? Runner : null,
            moves, Field, outsBefore, play, C, endsInning);
    }

    private static double LastOut(PlayTimeline tl) => tl.Judgements.Where(j => j.Kind == JudgementKind.Out).Max(j => j.T);

    private static double Length(RunnerLeg l) => Math.Sqrt(Math.Pow(l.To.X - l.From.X, 2) + Math.Pow(l.To.Z - l.From.Z, 2));

    /// <summary>走者が塁間を走る区間（リードを取る短い区間は除く）。</summary>
    private static RunnerLeg Dash(PlayTimeline tl, string label) => Assert.Single(tl.Runners, r => r.Label == label && Length(r) > C.HomeLeadDistanceM + 0.5);

    private static void AssertRunsToward(RunnerLeg dash, Vector3D next, PlayTimeline tl, string label)
    {
        double Gap(TimelinePoint p) => Math.Sqrt(Math.Pow(next.X - p.X, 2) + Math.Pow(next.Z - p.Z, 2));
        Assert.True(Gap(dash.To) < Gap(dash.From) - 5.0, $"{label}: 次の塁へ走っていない");
        AssertStopsAtTheThirdOut(tl, dash, label);
        Assert.False(dash.OutAtEnd);
    }

    /// <summary>3アウト目の瞬間に止まる。先に次の塁へ着いた走者は、そこで走り終える（アウトの時刻まで引き延ばして遅く走らない）。</summary>
    private static void AssertStopsAtTheThirdOut(PlayTimeline tl, RunnerLeg dash, string at)
    {
        var bases = new[] { Field.SecondBase, Field.ThirdBase, Vector3D.Zero };
        var onBase = bases.Any(b => Math.Sqrt(Math.Pow(b.X - dash.To.X, 2) + Math.Pow(b.Z - dash.To.Z, 2)) < 1e-6);
        if (onBase) Assert.True(dash.T1 <= LastOut(tl) + 1e-6, $"{at}: 3アウト目の後まで走っている");
        else Assert.True(Math.Abs(dash.T1 - LastOut(tl)) < 1e-6, $"{at}: 3アウト目の瞬間に止まっていない（{dash.T1:F2} と {LastOut(tl):F2}）");
    }

    [Fact]
    public void ForcedRunners_RunOnContact_AndStopAtTheThirdOut()
    {
        var tl = DoublePlay(second: true, third: true, endsInning: true);
        var fromSecond = Dash(tl, "走二");
        var fromThird = Dash(tl, "走三");
        AssertRunsToward(fromSecond, Field.ThirdBase, tl, "走二");
        AssertRunsToward(fromThird, Vector3D.Zero, tl, "走三");
        // 打った瞬間のスタートは、二塁へ封殺される一塁走者と同じ（満塁は全員フォース）
        var r1Start = tl.Runners.First(r => r.Label == "走1" && Length(r) > C.HomeLeadDistanceM + 0.5).T0;
        Assert.InRange(fromSecond.T0, r1Start - 0.5, r1Start + 1e-6);
        Assert.InRange(fromThird.T0, r1Start - 0.5, r1Start + 1e-6);
    }

    [Fact]
    public void UnforcedRunnerOnThird_ReadsTheGrounderFirst()
    {
        // 一三塁: 三塁走者はフォースが無い＝判定の本塁突入と同じ遅れ（打球を見てから）で本塁へ向かう。
        var unforced = DoublePlay(second: false, third: true, endsInning: true);
        var forced = DoublePlay(second: true, third: true, endsInning: true);
        var dash = Dash(unforced, "走三");
        AssertRunsToward(dash, Vector3D.Zero, unforced, "走三");
        Assert.Equal(C.HomeGrounderDelayFor(KokoSim.Engine.Match.Tactics.DefenseDepth.Normal), dash.T0 - Dash(forced, "走三").T0, 6);
    }

    [Fact]
    public void RunnerWhoReachesTheNextBaseFirst_RunsAtHisOwnSpeed()
    {
        // 当たりが弱く、3アウト目が遅い併殺。二塁走者は先に三塁へ着く＝着くまでの秒は走者の時計どおりで、アウトの時刻まで引き延ばさない。
        var tl = DoublePlay(second: true, third: false, endsInning: true, fieldedAt: 2.6);
        var dash = Dash(tl, "走二");
        Assert.Equal(Field.ThirdBase.X, dash.To.X, 6);
        Assert.True(dash.T1 < LastOut(tl) - 0.2, $"前提: 三塁へ着く（{dash.T1:F2}）のが3アウト目（{LastOut(tl):F2}）より早い");
        var ctx = HomePlayResolver.RunnerContextOf(Runner, C);
        var clock = RunnerClock.SegmentSeconds(Runner.ToFielder(C.AbilityEffect).SprintSpeedMps, 2, 3, ctx, Field) - ctx.StartDelaySeconds;
        Assert.Equal(clock, dash.T1 - dash.T0, 6);
    }

    [Theory]
    [InlineData(0)]   // 無死からの併殺＝まだ2アウト。残りの走者の動きは判定が積む
    [InlineData(1)]
    public void WhenTheInningGoesOn_HeldRunnersStay(int outsBefore)
    {
        var tl = DoublePlay(second: true, third: true, endsInning: false, outsBefore);
        foreach (var label in new[] { "走二", "走三" })
            Assert.Equal(0.0, Length(Assert.Single(tl.Runners, r => r.Label == label)), 6);
    }

    /// <summary>実試合を回して、ゴロでチェンジになった打球に、塁に立ったままの走者がいないこと・3アウト目の瞬間に止まることを確かめる。</summary>
    [Fact]
    public void InGame_NoRunnerStandsStill_WhenAGrounderEndsTheInning()
    {
        int doublePlays = 0, tags = 0;
        for (ulong seed = 1; seed <= 60 || tags < 1 && seed <= 240; seed++)   // 3-6 のタッチはまれ＝出るまで延ばす
        {
            var rng = new Xoshiro256Random(seed);
            var game = GameEngine.Play(StrengthTeamFactory.Create(50, "A", rng), StrengthTeamFactory.Create(50, "H", rng),
                new GameContext { CaptureTimelines = true }, rng);
            foreach (var e in game.Log)
            {
                if (e.Timeline is not { } tl || e.FieldedBy is null || e.BattedIsFly || e.OutsBefore + e.OutsThisPa < 3) continue;
                foreach (var held in tl.Runners.Where(r => r.Label is "走一" or "走二" or "走三").GroupBy(r => r.Label))
                {
                    var at = $"seed={seed} {e.OutsBefore}アウト {held.Key}";
                    Assert.True(held.Sum(Length) > C.HomeLeadDistanceM + 0.5, $"{at}: 塁に立ったまま");
                    AssertStopsAtTheThirdOut(tl, held.MaxBy(Length)!, at);
                    if (e.OutsBefore < 2) { if (tl.Judgements.Where(j => j.Kind == JudgementKind.Out).MaxBy(j => j.T)!.Label == "打") doublePlays++; else tags++; }
                }
            }
        }
        Assert.True(doublePlays >= 15, $"1アウトからの併殺が {doublePlays} 件しかない");
        Assert.True(tags >= 1, "打者が先にアウトになってチェンジになる打球が無い（3-6 のタッチなど）");
    }
}
