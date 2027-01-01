using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 一・二塁の重盗（issue #2429）。二塁走者が三塁へ・一塁走者が二塁へ同時に走り、捕手は三塁へ投げる。
/// アウトになりうるのは先頭の走者だけ。場面ジャンプの初球に指示を出し、その1球の結果（塁・アウト・記録・絵）を固定する。
/// </summary>
public sealed class DoubleStealFirstSecondTests
{
    private const int Seeds = 120;
    private static readonly PitchKind[] NotHit = { PitchKind.Ball, PitchKind.CalledStrike, PitchKind.SwingingStrike };

    private sealed record Thrown(ulong Seed, LivePitch Pitch, GameResult Result)
    {
        public int Steals => Result.AwayBatting.Sum(b => b.StolenBases);
        public int Caught => Result.AwayBatting.Sum(b => b.CaughtStealing);
        public (int, int) DoubleSteals => (Result.AwayTactics.DoubleStealAttempts, Result.AwayTactics.DoubleStealSuccesses);
    }

    /// <summary>一・二塁の初球に重盗を指示して1球だけ投げる。<paramref name="caught"/> で三塁の成否を固定する。
    /// 盗塁の指示だけだと打者は見送る（issue #3523）ので、打球・ファウルを見る検査は <paramref name="swing"/> で振らせる。</summary>
    private static IEnumerable<Thrown> Throw(bool caught, int outs = 0, int balls = 0, int strikes = 0, GameContext? ctx = null, int seeds = Seeds, bool swing = false)
    {
        for (ulong seed = 1; seed <= (ulong)seeds; seed++)
        {
            var prog = new MatchProgression(Team("A"), Team("H"), ctx ?? NoMiss(), seed, new ScenarioStart
            {
                Inning = 3, IsTop = true, Outs = outs, Balls = balls, Strikes = strikes, OnFirst = true, OnSecond = true,
            });
            if (prog.AdvancePitch() != AdvancePitchResult.Pitch) continue;
            prog.SetStealAttempt(offenseIsAway: true, StartType.Normal, StealTarget.Third);
            if (swing) prog.SetPitchBattingOverride(offenseIsAway: true, PitchBattingOverride.ForceSwing);
            prog.ForceNext(caught ? ForcedOutcome.StealCaught : ForcedOutcome.StealSuccess);
            prog.AdvancePitch();
            if (prog.LastPitch is { } thrown) yield return new Thrown(seed, thrown, prog.BuildResult());
        }
    }

    private static GameContext Capturing() => new() { CaptureTimelines = true, CapturePitches = true };

    private static GameContext NoMiss()
    {
        var ctx = Capturing();
        return ctx with { Baserunning = ctx.Baserunning with { WildPitchProb = 0.0, PassedBallProb = 0.0, WildPitchControlSlope = 0.0, PassedBallCatchingSlope = 0.0 } };
    }

    [Fact]
    public void Success_MovesBothRunners_AndCreditsTwoSteals()
    {
        var seen = 0;
        foreach (var t in Throw(caught: false).Where(t => NotHit.Contains(t.Pitch.Pitch.Kind)))
        {
            seen++;
            Assert.Equal((false, true, true, 0), (t.Pitch.BaseFirst, t.Pitch.BaseSecond, t.Pitch.BaseThird, t.Pitch.Outs));
            Assert.Equal((2, 0), (t.Steals, t.Caught));
            Assert.Equal((1, 1), t.DoubleSteals);
            Assert.Equal(new[] { StealTarget.Third, StealTarget.Second }, t.Result.StealLog.Select(s => s.Target));
            Assert.All(t.Result.StealLog, s => Assert.True(s.Success && s.PitchNumber == t.Pitch.PitchNumberInPa));
            Assert.Equal(2, t.Result.StealLog.Select(s => s.Runner).Distinct().Count());
            Assert.True(t.Pitch.RunnerStarted(1) && t.Pitch.RunnerStarted(2));
        }
        Assert.True(seen > 20, $"{seen} 件");
    }

    /// <summary>三塁で刺されたら1アウト増えて走者二塁。盗塁死は先頭の走者だけで、もう1人に盗塁は付けない。</summary>
    [Fact]
    public void Caught_OutsTheLeadRunner_AndGivesNoStealToTheOther()
    {
        var seen = 0;
        foreach (var t in Throw(caught: true, outs: 1).Where(t => NotHit.Contains(t.Pitch.Pitch.Kind)))
        {
            seen++;
            Assert.Equal((false, true, false, 2), (t.Pitch.BaseFirst, t.Pitch.BaseSecond, t.Pitch.BaseThird, t.Pitch.Outs));
            Assert.Equal((0, 1), (t.Steals, t.Caught));
            Assert.Equal((1, 0), t.DoubleSteals);
            var log = Assert.Single(t.Result.StealLog);
            Assert.Equal((StealTarget.Third, false), (log.Target, log.Success));
        }
        Assert.True(seen > 20, $"{seen} 件");
    }

    /// <summary>刺されて3アウト目なら、その球を投げて回が終わる（打席は未決着）。</summary>
    [Fact]
    public void Caught_AsTheThirdOut_EndsTheHalf()
    {
        var seen = 0;
        foreach (var t in Throw(caught: true, outs: 2).Where(t => NotHit.Contains(t.Pitch.Pitch.Kind)))
        {
            seen++;
            Assert.Equal(3, t.Pitch.Outs);
            Assert.False(t.Pitch.EndsPlateAppearance);
            Assert.NotNull(t.Pitch.StealPlay);
            Assert.Equal((0, 1), (t.Steals, t.Caught));
        }
        Assert.True(seen > 20, $"{seen} 件");
    }

    /// <summary>ファウルは2人とも元の塁へ戻り、企図は1つも残らない。走り出した事実だけは残る。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Foul_ReturnsBothRunners(bool caught)
    {
        var seen = 0;
        foreach (var t in Throw(caught, outs: 2, swing: true).Where(t => t.Pitch.Pitch.Kind == PitchKind.Foul))
        {
            seen++;
            Assert.Equal((true, true, false, 2), (t.Pitch.BaseFirst, t.Pitch.BaseSecond, t.Pitch.BaseThird, t.Pitch.Outs));
            AssertNoStealRecorded(t);
            Assert.Null(t.Pitch.StealPlay);
            Assert.True(t.Pitch.RunnerStarted(1) && t.Pitch.RunnerStarted(2));
        }
        Assert.True(seen > 3, $"{seen} 件");
    }

    /// <summary>打球になったら盗塁は無かったことになり、走者は打球で進む。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InPlay_LeavesNoStealRecord(bool caught)
    {
        var seen = 0;
        foreach (var t in Throw(caught, swing: true).Where(t => t.Pitch.Pitch.Kind == PitchKind.InPlay))
        {
            seen++;
            AssertNoStealRecorded(t);
            Assert.Null(t.Pitch.StealPlay);
        }
        Assert.True(seen > 3, $"{seen} 件");
    }

    /// <summary>2人とも投球と同時に走っていたことが、打球の走塁に入る（同じ打球で、指示なしより併殺が減る）。</summary>
    [Fact]
    public void InPlay_RunnersWereAlreadyRunning()
    {
        static (int Grounders, int DoublePlays) Count(bool steal)
        {
            int grounders = 0, doublePlays = 0;
            // 4000 では内野ゴロが約100本ずつで、併殺率の差が揺れに埋もれた（issue #2453 の後に 59/100 対 60/98）。
            for (ulong seed = 1; seed <= 12000; seed++)
            {
                var prog = new MatchProgression(Team("A"), Team("H"), NoMiss(), seed,
                    new ScenarioStart { Inning = 3, IsTop = true, OnFirst = true, OnSecond = true });
                if (prog.AdvancePitch() != AdvancePitchResult.Pitch) continue;
                prog.ForceNext(ForcedOutcome.StealSuccess);
                if (steal) prog.SetStealAttempt(offenseIsAway: true, StartType.Normal, StealTarget.Third);
                else prog.ForceNext(ForcedOutcome.None);
                prog.SetPitchBattingOverride(offenseIsAway: true, PitchBattingOverride.ForceSwing);   // どちらも同じように振らせて比べる
                prog.AdvancePitch();
                if (prog.LastPitch is not { EndsPlateAppearance: true, Pitch.Kind: PitchKind.InPlay }) continue;
                prog.AdvancePitch();
                var log = prog.BuildResult().Log;
                if (log.Count == 0 || log[0].Result is not PlateAppearanceResult.InPlayOut || log[0].BattedIsFly) continue;
                grounders++;
                if (log[0].OutsThisPa >= 2) doublePlays++;
            }
            return (grounders, doublePlays);
        }
        var (g0, dp0) = Count(steal: false);
        var (g1, dp1) = Count(steal: true);
        Assert.True(g0 > 40 && g1 > 40, $"内野ゴロが少ない {g0}/{g1}");
        Assert.True((double)dp1 / g1 < (double)dp0 / g0, $"指示なし {dp0}/{g0}・重盗 {dp1}/{g1}");
    }

    /// <summary>四球は一・二塁の走者とも安全進塁権を得る＝三塁で刺されない。満塁になるだけ。</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(2)]   // 盗塁死なら3アウト目になる場面でも同じ
    public void BallFour_CancelsTheCaughtStealing(int outs)
    {
        var seen = 0;
        for (ulong seed = 1; seed <= Seeds; seed++)
        {
            var prog = new MatchProgression(Team("A"), Team("H"), NoMiss(), seed, new ScenarioStart
                { Inning = 3, IsTop = true, Outs = outs, Balls = 3, OnFirst = true, OnSecond = true });
            if (prog.AdvancePitch() != AdvancePitchResult.Pitch) continue;
            prog.SetStealAttempt(offenseIsAway: true, StartType.Normal, StealTarget.Third);
            prog.ForceNext(ForcedOutcome.StealCaught);
            prog.AdvancePitch();
            if (prog.LastPitch is not { EndsPlateAppearance: true, Pitch.Kind: PitchKind.Ball } pitch) continue;
            seen++;
            Assert.Null(pitch.StealPlay);
            while (prog.ConfirmedPlateAppearances < 1 && prog.AdvancePitch() != AdvancePitchResult.Finished) { }
            var r = prog.BuildResult();
            Assert.Equal(PlateAppearanceResult.Walk, r.Log[0].Result);
            Assert.Equal((true, true, true, 0), (r.Log[0].BaseFirstAfter, r.Log[0].BaseSecondAfter, r.Log[0].BaseThirdAfter, r.Log[0].OutsThisPa));
            Assert.Empty(r.StealLog);
            Assert.Equal(0, r.AwayBatting.Sum(b => b.CaughtStealing));
        }
        Assert.True(seen > 5, $"{seen} 件");
    }

    /// <summary>暴投・捕逸と重なったら刺せない＝2人とも盗塁成功のうえ、もう1つずつ進む。絵は1本にまとまる。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissedPitch_AdvancesBothRunnersTwice(bool caught)
    {
        var ctx = Capturing();
        ctx = ctx with { Baserunning = ctx.Baserunning with { WildPitchProb = 1.0, WildPitchControlSlope = 0.0, PassedBallProb = 0.0, BatteryMissLowY = 99.0 } };
        var seen = 0;
        foreach (var t in Throw(caught, outs: 2, ctx: ctx).Where(t => t.Pitch is { BatteryMissPlay: not null, EndsPlateAppearance: false }))
        {
            seen++;
            Assert.Null(t.Pitch.StealPlay);
            Assert.Equal((false, false, true, 2, 1), (t.Pitch.BaseFirst, t.Pitch.BaseSecond, t.Pitch.BaseThird, t.Pitch.Outs, t.Pitch.AwayScore));
            Assert.Equal((2, 0), (t.Steals, t.Caught));
            Assert.Equal((1, 1), t.DoubleSteals);
            Assert.Equal(new[] { StealTarget.Third, StealTarget.Second }, t.Result.StealLog.Select(s => s.Target));
            Assert.All(t.Result.StealLog, s => Assert.True(s.Success && s.PitchNumber == t.Pitch.PitchNumberInPa));
            Assert.Equal(2, t.Result.StealLog.Select(s => s.Runner).Distinct().Count());

            var play = t.Pitch.BatteryMissPlay!;
            Assert.Equal(2, play.Runners.Count);
            Assert.All(play.Runners, r =>
            {
                Assert.Equal(2, r.Segs.Count);                      // 狙った塁で止まらず、次の塁まで
                Assert.Equal(0.0, r.Segs[0].T0, 6);                 // 投球と同時に走り出す
                Assert.Equal(r.Segs[0].T1, r.Segs[1].T0, 6);
            });
            Assert.True(CameraPlanBuilder.WideStartTime(play) > play.Runners.Max(r => r.Segs.Max(s => s.T1)), "走り着く前に場面が閉じる");
        }
        Assert.True(seen > 5, $"{seen} 件");
    }

    /// <summary>盗塁で空いた一塁へ、打者は振り逃げできない（投球の時点で埋まっていた・2アウト前）。</summary>
    [Fact]
    public void StrikeoutOnTheSamePitch_DoesNotOpenFirstForTheBatter()
    {
        var ctx = NoMiss();
        ctx = ctx with { Baserunning = ctx.Baserunning with { DropThirdStrikeReachProb = 1.0, DropThirdStrikeCatchingSlope = 0.0, BatteryMissLowY = 99.0 } };
        var seen = 0;
        foreach (var t in Throw(caught: false, strikes: 2, ctx: ctx, seeds: 300)
                     .Where(t => t.Pitch is { EndsPlateAppearance: true, Pitch.Kind: PitchKind.CalledStrike or PitchKind.SwingingStrike }))
        {
            seen++;
            Assert.Null(t.Pitch.DropThirdStrikePlay);
            Assert.Equal((2, 0), (t.Steals, t.Caught));
        }
        Assert.True(seen > 5, $"{seen} 件");
    }

    /// <summary>絵: 1本の映像で2人が同時に走り、捕手は三塁へ投げる。判定は先頭の走者の1つだけ。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Picture_TwoRunnersGoTogether_AndTheThrowGoesToThird(bool caught)
    {
        var play = Throw(caught).Select(t => t.Pitch.StealPlay).First(p => p is not null)!;
        Assert.Equal(2, play.Runners.Count);
        Assert.All(play.Runners, r => Assert.Equal(0.0, r.Segs[0].T0, 6));
        var lead = play.Runners[0].Segs[0];
        var trail = play.Runners[1].Segs[0];
        Assert.Equal(caught, lead.OutAtEnd);
        Assert.False(trail.OutAtEnd);
        Assert.Equal((lead.From.X, lead.From.Y), (trail.To.X, trail.To.Y));   // 先頭の走者が居た二塁へ入る

        var ball = play.Ball.Cast<EndpointBallSegment>().ToList();
        var toThird = Assert.Single(ball, b => b.Kind == BallSegmentKind.Throw);
        // 三塁手はベースの少し向こうで捕る（滑り込む走者と体が重ならないように・issue #3608）
        Assert.Equal("third", toThird.ToBase);
        var end = toThird.At(toThird.T1 - toThird.T0);
        Assert.Equal(TimelineBuilder.StealReceiverPastBagM, Math.Sqrt(Math.Pow(end.X - lead.To.X, 2) + Math.Pow(end.Y - lead.To.Y, 2)), 6);
        Assert.Single(play.Judgements);

        var lastArrival = Math.Max(lead.T1, trail.T1);
        Assert.True(ball.Max(b => b.T1) >= trail.T1 - 1e-6 && CameraPlanBuilder.WideStartTime(play) > lastArrival, "走り着く前に場面が閉じる");
    }

    /// <summary>強制なしでも、足の速い2人なら成功・遅い2人なら三塁で刺される球が出る（三盗と同じ時間の勝負）。</summary>
    [Fact]
    public void Verdict_ComesFromTheLeadRunnersRace()
    {
        static double SafeRate(int speed)
        {
            int safe = 0, all = 0;
            for (ulong seed = 1; seed <= 300; seed++)
            {
                var prog = new MatchProgression(Team("A", speed), Team("H"), NoMiss(), seed,
                    new ScenarioStart { Inning = 3, IsTop = true, OnFirst = true, OnSecond = true });
                if (prog.AdvancePitch() != AdvancePitchResult.Pitch) continue;
                prog.SetStealAttempt(offenseIsAway: true, StartType.Normal, StealTarget.Third);
                prog.AdvancePitch();
                if (prog.BuildResult().StealLog is not { Count: > 0 } log) continue;
                all++;
                Assert.Equal(log[0].Success ? 2 : 1, log.Count);
                if (log[0].Success) safe++;
            }
            Assert.True(all > 50, $"{all} 件");
            return (double)safe / all;
        }
        Assert.True(SafeRate(95) > SafeRate(20) + 0.15);
    }

    /// <summary>重盗の指示も、記録した決定列から同じ試合に解き直せる。</summary>
    [Fact]
    public void Replay_ReproducesTheDoubleSteal()
    {
        var checkedGames = 0;
        for (ulong seed = 1; seed <= 12; seed++)
        {
            var start = new ScenarioStart { Inning = 3, IsTop = true, OnFirst = true, OnSecond = true };
            var prog = new MatchProgression(Team("A"), Team("H"), NoMiss(), seed, start);
            prog.AdvancePitch();
            prog.SetStealAttempt(offenseIsAway: true, StartType.Gamble, StealTarget.Third);
            while (prog.AdvancePitch() != AdvancePitchResult.Finished) { }
            var r = prog.BuildResult();
            if (r.StealLog.Count == 0 || r.StealLog[0].Target != StealTarget.Third) continue;
            checkedGames++;

            var save = prog.Save();
            Assert.Contains(save.Decisions, d => d is { Kind: GameDecisionKind.StealAttempt, Start: StartType.Gamble, StealTarget: StealTarget.Third });
            var again = GameReplay.Restore(Team("A"), Team("H"), NoMiss(), save, start);
            while (again.Steps.MoveNext()) { }
            Assert.Equal(GameResultDigest.Sha256Of(r), GameResultDigest.Sha256Of(GameEngine.BuildResult(again.Progress)));
        }
        Assert.True(checkedGames > 2, $"{checkedGames} 試合");
    }

    private static void AssertNoStealRecorded(Thrown t)
    {
        Assert.Equal((0, 0), (t.Steals, t.Caught));
        Assert.Empty(t.Result.StealLog);
        Assert.Equal((0, 0), t.DoubleSteals);
        Assert.Equal((0, 0), (t.Result.AwayTactics.StealAttempts, t.Result.AwayTactics.StealThirdAttempts));
    }

    private static Team Team(string name, int speed = 60)
    {
        var n = 0;
        Player Pos(FieldPosition pos) => new()
        {
            Name = $"{name}{++n}", Position = pos, Contact = 50, Power = 50, LaunchTendency = 50, Discipline = 50,
            Speed = speed, Steal = speed, ArmStrength = 50, Fielding = 50, Catching = 50,
        };
        var order = new List<Player>
        {
            Pos(FieldPosition.Catcher), Pos(FieldPosition.FirstBase), Pos(FieldPosition.SecondBase),
            Pos(FieldPosition.ThirdBase), Pos(FieldPosition.Shortstop), Pos(FieldPosition.LeftField),
            Pos(FieldPosition.CenterField), Pos(FieldPosition.RightField),
            Pos(FieldPosition.Pitcher) with { Name = name + "P", Pitching = PitcherAttributes.LeagueAverage },
        };
        return new Team { Name = name, BattingOrder = order, PitcherSlot = 8 };
    }
}
