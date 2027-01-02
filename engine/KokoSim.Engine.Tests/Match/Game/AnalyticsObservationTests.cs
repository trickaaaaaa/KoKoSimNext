using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Tests.Debugging;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 分析用に写した値（設計書24 §9・issue #1908）が、元の値・ボックススコアと一致すること。
/// 試合結果を変えないことは決定論ゲートと再生の版のテスト（#1907）が見る。
/// </summary>
public sealed class AnalyticsObservationTests
{
    /// <summary>盗塁・エンドラン・スクイズ・待てを使う采配AI同士の試合（天候あり）。</summary>
    internal static GameResult Play(ulong seed, Func<GameContext, GameContext>? tweak = null)
    {
        var rng = new Xoshiro256Random(seed);
        var brain = new AiTacticsBrain(new AiProfile(TacticalSense: 85, TierRank: 6, SchoolStyle.SmallBall));
        var ctx = new GameContext { Weather = new WeatherCoefficients(), TieBreakEnabled = true };
        return GameEngine.Play(
            WithIds(StrengthTeamFactory.Create(58.0, "A", rng.Fork(1)), 100) with { Tactics = brain },
            WithIds(StrengthTeamFactory.Create(62.0, "B", rng.Fork(2)), 200) with { Tactics = brain },
            tweak is null ? ctx : tweak(ctx), rng.Fork(3));
    }

    /// <summary>全選手に選手IDを振る（生成チームは持たない）。同じ選手には同じIDを付ける。</summary>
    internal static Team WithIds(Team t, int first)
    {
        var map = new Dictionary<Player, Player>(ReferenceEqualityComparer.Instance);
        Player Id(Player p) => map.TryGetValue(p, out var q) ? q : map[p] = p with { SourceId = first + map.Count };
        return t with
        {
            BattingOrder = t.BattingOrder.Select(Id).ToArray(),
            Reserves = t.Reserves.Select(Id).ToArray(),
            StartingPitcher = t.StartingPitcher is { } sp ? Id(sp) : null,
            Captain = t.Captain is { } c ? Id(c) : null,
        };
    }

    private static readonly GameResult[] Games = Enumerable.Range(1, 60).Select(i => Play((ulong)i)).ToArray();

    // ===== 1球 =====

    [Fact]
    public void PitchBreak_MatchesTheFeaturesUsedForTheJudgement()
    {
        var sink = new RecordingTraceSink();
        var r = Play(1, c => c with { CaptureTrace = true, TraceSink = sink });

        // トレースは投げた順。打席ログと未決着の打席を、起きた順に並べて突き合わせる。
        var pitches = Sides(r).OrderBy(x => x.Order).SelectMany(x => x.Pitches).ToArray();
        Assert.Equal(sink.Pitches.Count, pitches.Length);
        Assert.Equal(sink.Pitches.Select(t => t.InducedVerticalBreakM), pitches.Select(p => p.VerticalBreakM));
        Assert.Equal(sink.Pitches.Select(t => t.InducedHorizontalBreakM), pitches.Select(p => p.HorizontalBreakM));
        Assert.Contains(pitches, p => p.VerticalBreakM != 0.0 && p.HorizontalBreakM != 0.0);
    }

    [Fact]
    public void ForcedMarks_FollowTheOrders()
    {
        var ctx = new GameContext();
        PitchResolution Throw(AtBatSession s, PitchBattingOverride? o, ulong seed)
            => s.ThrowNextPitch(new Xoshiro256Random(seed), o);
        AtBatSession Session(bool takeFirst = false) => AtBatSession.Begin(
            BatterAttributes.LeagueAverage, PitcherAttributes.LeagueAverage,
            ctx.ToAtBatContext(ctx.Field.StandardAlignment(new FielderAttributes()), takeFirstPitch: takeFirst), batterPlayer: new Player());

        for (ulong seed = 1; seed <= 40; seed++)
        {
            var take = Session();
            Throw(take, PitchBattingOverride.ForceTake, seed);
            var swing = Session();
            Throw(swing, PitchBattingOverride.ForceSwing, seed);
            var sign = Session(takeFirst: true);
            Throw(sign, null, seed);
            Throw(sign, null, seed + 1000);
            var free = Session();
            Throw(free, null, seed);

            Assert.All(new[] { take, sign }, s => Assert.True(Marks(s.PitchLog[0]) == (true, false) || Hbp(s.PitchLog[0])));
            Assert.True(Marks(swing.PitchLog[0]) == (false, true) || Hbp(swing.PitchLog[0]));
            if (sign.PitchLog.Count > 1) Assert.Equal((false, false), Marks(sign.PitchLog[1]));
            Assert.Equal((false, false), Marks(free.PitchLog[0]));
        }

        // 印は1球ごと: 強制した球の次の球がピッチアウト・バントなら（打者判断を通らない）印は付かない。
        for (ulong seed = 1; seed <= 40; seed++)
        foreach (var next in new PitchBattingOverride?[] { null, PitchBattingOverride.Bunt })
        {
            var s = Session();
            if (Throw(s, PitchBattingOverride.ForceTake, seed).EndsPlateAppearance) continue;
            s.ThrowNextPitch(new Xoshiro256Random(seed + 1000), next, pitchout: next is null);
            Assert.Equal((false, false), Marks(s.PitchLog[1]));
        }

        static (bool, bool) Marks(PitchRecord p) => (p.ForcedTake, p.ForcedSwing);
        static bool Hbp(PitchRecord p) => p.Kind == PitchKind.HitByPitch;
    }

    // ===== 打球 =====

    [Fact]
    public void MaxExitVelocityAndQuality_AreTheValuesBehindTheExitVelocity()
    {
        var coeff = new BattingCoefficients { PopupShare = 0.0 };   // ポップフライは初速を別の式で上書きする
        var batter = BatterAttributes.LeagueAverage;
        var features = new PitchTrajectoryFeatures(0.3, 0.1, 0.45);
        var plan = new PitchPlan { Type = PitchType.Fastball, AimX = 0.0, AimY = 0.5, VelocityKmh = 135.0, Stuff = 0.0 };
        var rng = new Xoshiro256Random(7);
        var seen = 0;
        for (var i = 0; i < 500; i++)
        {
            if (ContactModel.Resolve(batter, plan, features, true, coeff, rng).Ball is not { } ball) continue;
            seen++;
            Assert.Equal(ContactModel.MaxExitVelocityKmh(batter.Power, coeff), ball.MaxExitVelocityKmh!.Value, 9);
            Assert.Equal(ball.ExitVelocityKmh,
                ball.MaxExitVelocityKmh.Value * ContactModel.VeloFactor(ball.ContactQuality!.Value, coeff), 9);
        }
        Assert.True(seen > 100);
    }

    /// <summary>
    /// 「当たったがファウル」から作る打ち上げ（FoulFlyBall）は満初速も打球の質も持たない。通常の打球が
    /// ファウルグラウンドで捕られたときは両方持つ＝片方だけ入ることは無い。
    /// </summary>
    [Fact]
    public void FoulFlyBall_HasNoMaxExitVelocityOrQuality()
    {
        var ball = FieldingResolver.FoulFlyBall(new FieldingCoefficients { FoulFlyShare = 1.0 }, new Xoshiro256Random(1))!;
        Assert.Null(ball.MaxExitVelocityKmh);
        Assert.Null(ball.ContactQuality);

        var balls = Games.SelectMany(r => r.Log).SelectMany(e => e.PitchLog!)
            .Where(p => p.BattedBall is not null).Select(p => p.BattedBall!).ToArray();
        Assert.Contains(balls, b => b.MaxExitVelocityKmh is null);
        Assert.Contains(balls, b => b.MaxExitVelocityKmh is not null);
        Assert.All(balls, b => Assert.Equal(b.MaxExitVelocityKmh is null, b.ContactQuality is null));
    }

    /// <summary>着地点・飛距離・滞空時間・ファウルフライは守備解決の値の写し（同じ打球を解き直した値と一致する）。</summary>
    [Fact]
    public void Landing_MatchesTheFieldingPlay()
    {
        // 天候なし＝弾道は打球だけで決まる。空中で捕るライナーは守備位置と乱数に依るので、フライと本塁打だけを見る。
        // 飛球も、内野手が落ちてくる途中で迎えて捕れば（issue #1904）その点で切れる＝守備位置に依るので外す。
        // 比べる相手は誰も届かない守備で解いた自然な弾道（守備位置に依らない）。
        var ctx = new GameContext();
        var nobody = new[] { new KokoSim.Engine.Match.Field.Fielder(KokoSim.Engine.Match.Field.FieldPosition.CenterField, new Vector3D(0, 0, 10_000), new FielderAttributes()) };
        var compared = 0;
        for (ulong seed = 1; seed <= 10; seed++)
        {
            var r = Play(seed, _ => ctx);
            foreach (var e in r.Log.Where(e => !e.FoulFly
                         && (e.BattedClass == BattedBallClass.Fly || e.Result == PlateAppearanceResult.HomeRun)))
            {
                if (e.PitchLog?[^1].BattedBall is not { } ball || e.RangeM is null) continue;
                var play = FieldingResolver.ResolveDetailed(ball, ctx.Field, ctx.Aerodynamics,
                    BatterAttributes.LeagueAverage, nobody, ctx.Fielding, new Xoshiro256Random(1));
                if (e.HangTimeSeconds!.Value < play.HangTimeSeconds - 1e-9) continue;   // 経路の途中で捕った
                compared++;
                Assert.Equal(play.LandingX, e.LandingX!.Value, 9);
                Assert.Equal(play.LandingZ, e.LandingZ!.Value, 9);
                Assert.Equal(play.RangeM, e.RangeM.Value, 9);
                Assert.Equal(play.HangTimeSeconds, e.HangTimeSeconds!.Value, 9);
            }
        }
        Assert.True(compared > 50, $"突き合わせた打球が少ない（{compared}）");
    }

    [Fact]
    public void Landing_IsAbsentWithoutAFieldingPlay()
    {
        var none = Games.SelectMany(r => r.Log)
            .Where(e => e.Result is PlateAppearanceResult.Strikeout or PlateAppearanceResult.Walk or PlateAppearanceResult.HitByPitch
                        || e.IsSacBunt).ToArray();

        Assert.Contains(none, e => e.IsSacBunt);
        Assert.All(none, e => Assert.True(
            e.LandingX is null && e.LandingZ is null && e.RangeM is null && e.HangTimeSeconds is null
            && !e.FoulFly
            // バントの封殺の送球がそれて生きた打席（issue #2327）は、送球した野手の失策として野手が付く
            && (e.FieldedBySourceId is null || (e.IsSacBunt && e.Result == PlateAppearanceResult.ReachedOnError))));
        // ファウルフライはファウルグラウンドに落ちる。
        Assert.All(Games.SelectMany(r => r.Log).Where(e => e.FoulFly),
            e => Assert.True(Math.Abs(e.LandingX!.Value) > e.LandingZ!.Value));
    }

    /// <summary>処理した野手のIDは、その守備位置に就いた選手のもの。</summary>
    [Fact]
    public void FieldedBySourceId_IsThePlayerAtThatPosition()
    {
        var seen = 0;
        foreach (var r in Games)
        foreach (var e in r.Log.Where(e => e.FieldedBy is not null))
        {
            var pos = e.FieldedBy!.Value;
            var id = e.FieldedBySourceId;
            Assert.NotNull(id);
            seen++;
            if (pos == KokoSim.Engine.Match.Field.FieldPosition.Pitcher)
            {
                Assert.Equal(e.PitcherSourceId, id);
                continue;
            }
            // その位置に就いたことのある選手（守備交代・投野交代を含む）の誰か。
            // 打席に立たなかった選手は打撃の行が無いので、守備アウトの記録も見る。
            var lines = e.IsTop ? r.HomeBatting : r.AwayBatting;
            var outs = e.IsTop ? r.HomeFieldingOuts : r.AwayFieldingOuts;
            Assert.True(lines.Any(l => l.SourceId == id && l.Positions.Contains(pos))
                        || outs.Any(o => o.PlayerId == id && o.Position == pos), $"{pos} id{id}");
        }
        Assert.True(seen > 1000);
    }

    // ===== 打席 =====

    [Fact]
    public void Rbi_SumsToTheBoxScore()
    {
        foreach (var r in Games)
        foreach (var top in new[] { true, false })
        {
            var expected = (top ? r.AwayBatting : r.HomeBatting).Where(b => b.PlateAppearances > 0)
                .ToDictionary(b => b.SourceId!.Value, b => b.Rbi);
            var actual = r.Log.Where(e => e.IsTop == top).GroupBy(e => e.BatterSourceId!.Value)
                .ToDictionary(g => g.Key, g => g.Sum(e => e.Rbi));
            Assert.Equal(expected.OrderBy(x => x.Key), actual.OrderBy(x => x.Key));
        }
        // 併殺打・振り逃げなど「得点はあるが打点でない」打席も混ざっている（RunsScored の写しではない）。
        Assert.Contains(Games.SelectMany(r => r.Log), e => e.Rbi != e.RunsScored);
    }

    /// <summary>打席の外で点が入らない試合では、直前の得点はそれまでの打席の得点の合計そのもの。</summary>
    [Fact]
    public void RunsBefore_IsTheScoreJustBeforeTheDecisivePitch()
    {
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var r = Play(seed, c => c with
            {
                Baserunning = c.Baserunning with { WildPitchProb = 0.0, PassedBallProb = 0.0, DoubleStealThirdBreakProb = 0.0 },
            });
            int away = 0, home = 0;
            foreach (var e in r.Log)
            {
                Assert.Equal(e.IsTop ? (away, home) : (home, away), (e.OffenseRunsBefore, e.DefenseRunsBefore));
                if (e.IsTop) away += e.RunsScored; else home += e.RunsScored;
            }
            Assert.Equal((r.AwayRuns, r.HomeRuns), (away, home));
        }
    }

    // ===== 盗塁 =====

    [Fact]
    public void StealLog_MatchesTheIndividualStealStats()
    {
        foreach (var r in Games)
        foreach (var top in new[] { true, false })
        {
            var lines = top ? r.AwayBatting : r.HomeBatting;
            var log = r.StealLog.Where(s => s.IsTop == top).ToArray();
            foreach (var b in lines)
            {
                Assert.Equal(b.StolenBases, log.Count(s => s.Runner.SourceId == b.SourceId && s.Success));
                Assert.Equal(b.CaughtStealing, log.Count(s => s.Runner.SourceId == b.SourceId && !s.Success));
            }
            Assert.Equal(lines.Sum(b => b.StolenBases + b.CaughtStealing), log.Length);

            // 内訳（三盗・成否）と、企図した球の行き先。
            var tally = top ? r.AwayTactics : r.HomeTactics;
            Assert.Equal(tally.StealThirdAttempts, log.Count(s => s.Target == StealTarget.Third));
            Assert.Equal(tally.StealThirdSuccesses, log.Count(s => s.Target == StealTarget.Third && s.Success));
            foreach (var s in log)
            {
                var pitch = Pitches(r, s.IsTop, s.LogIndex, s.Inning)[s.PitchNumber - 1];
                Assert.Equal(s.Pitchout, pitch.Pitchout);
                // ファウル・打球・死球の球の企図は取り消されている。
                Assert.DoesNotContain(pitch.Kind, new[] { PitchKind.Foul, PitchKind.InPlay, PitchKind.HitByPitch });
                Assert.NotNull(s.Pitcher.SourceId);
                Assert.Contains(top ? r.HomeBatting : r.AwayBatting, b => b.SourceId == s.Catcher.SourceId
                    && b.Positions.Contains(KokoSim.Engine.Match.Field.FieldPosition.Catcher));
            }
        }
        var all = Games.SelectMany(r => r.StealLog).ToArray();
        Assert.Contains(all, s => s.Success);
        Assert.Contains(all, s => !s.Success);
    }

    // ===== 球数 =====

    [Fact]
    public void LoggedAndUnresolvedPitches_SumToThePitchersPitchCounts()
    {
        foreach (var r in Games) AssertPitchCounts(r);
    }

    private static void AssertPitchCounts(GameResult r)
    {
        foreach (var top in new[] { true, false })
        {
            var expected = (top ? r.HomePitching : r.AwayPitching).Where(p => p.Pitches > 0)
                .ToDictionary(p => p.SourceId!.Value, p => p.Pitches);
            var actual = r.Log.Where(e => e.IsTop == top).Select(e => (Id: e.PitcherSourceId!.Value, N: e.PitchLog?.Count ?? 0))
                .Concat(r.UnresolvedPlateAppearances.Where(u => u.IsTop == top).Select(u => (Id: u.PitcherSourceId!.Value, N: u.PitchLog.Count)))
                .GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.Sum(x => x.N)).Where(x => x.Value > 0);
            Assert.Equal(expected.OrderBy(x => x.Key), actual.OrderBy(x => x.Key));
        }
    }

    internal static MatchProgression Scenario(ulong seed, ScenarioStart start, GameContext? ctx = null)
    {
        var rng = new Xoshiro256Random(seed);
        return new MatchProgression(
            WithIds(StrengthTeamFactory.Create(58.0, "A", rng.Fork(1)), 100),
            WithIds(StrengthTeamFactory.Create(60.0, "B", rng.Fork(2)), 200),
            (ctx ?? new GameContext()) with { CapturePitches = true }, seed, start);
    }

    /// <summary>
    /// 3アウト目の盗塁死: 投げた球が未決着の打席に残り、打席ログには載らない。同じ打者が次の攻撃の先頭に立つ。
    /// ファウル・打球で取り消された企図は盗塁の記録にも残らない。
    /// </summary>
    [Fact]
    public void Unresolved_CaughtStealingForTheThirdOut()
    {
        int caught = 0, undone = 0;
        for (ulong seed = 1; seed <= 60; seed++)
        {
            var prog = Scenario(seed, new ScenarioStart { Inning = 1, IsTop = true, Outs = 2, OnFirst = true, Strikes = 1 });
            prog.AdvancePitch();   // 打席の頭の窓まで（半回の頭で予約が掃除されるので、その後に押す）
            prog.SetStealAttempt(offenseIsAway: true, StartType.Normal);
            // 盗塁の指示だけだと見送る（issue #3523）。取り消される企図も要るので、半分は「積極的に」を重ねる
            if (seed % 2 == 0) prog.SetPitchBattingOverride(offenseIsAway: true, PitchBattingOverride.ForceSwing);
            var r = prog.FinishRemaining();
            AssertPitchCounts(r);
            Assert.Equal(
                r.AwayBatting.Concat(r.HomeBatting).Sum(b => b.StolenBases + b.CaughtStealing), r.StealLog.Count);
            var first = r.StealLog.FirstOrDefault(s => s is { Inning: 1, IsTop: true, LogIndex: 0, PitchNumber: 1 });
            if (first is null) undone++;
            if (first is not { Success: false }) continue;

            caught++;
            var u = r.UnresolvedPlateAppearances[0];
            Assert.Equal((1, true, 0, 1), (u.Inning, u.IsTop, u.LogIndex, u.PitchLog.Count));
            Assert.Equal((2, true, false, false, 0, 0),
                (u.OutsBefore, u.BaseFirstBefore, u.BaseSecondBefore, u.BaseThirdBefore, u.OffenseRunsBefore, u.DefenseRunsBefore));
            Assert.False(r.Log[0].IsTop);
            var next = r.Log.First(e => e.IsTop);
            Assert.Equal((u.BatterOrder, u.BatterSourceId), (next.BatterOrder, next.BatterSourceId));
            Assert.Equal(u.PitcherSourceId, first.Pitcher.SourceId);
            Assert.Equal(2, next.Inning);
        }
        Assert.True(caught >= 5 && undone >= 5, $"盗塁死 {caught}・取り消し {undone}");
    }

    /// <summary>3アウト目のスクイズ挟殺（打席は未決着）。</summary>
    [Fact]
    public void Unresolved_SqueezeRundownForTheThirdOut()
    {
        var seen = 0;
        for (ulong seed = 1; seed <= 60; seed++)
        {
            var prog = Scenario(seed, new ScenarioStart { Inning = 1, IsTop = true, Outs = 2, OnThird = true });
            prog.AdvancePitch();   // 打席の頭の窓まで（半回の頭で予約が掃除されるので、その後に押す）
            prog.SetPitchBattingOverride(offenseIsAway: true, PitchBattingOverride.Squeeze);
            var r = prog.FinishRemaining();
            AssertPitchCounts(r);
            if (r.UnresolvedPlateAppearances.FirstOrDefault() is not { Inning: 1, IsTop: true, LogIndex: 0 } u) continue;
            seen++;
            Assert.Equal(PitchBattingOverride.Squeeze, u.PitchLog[0].Sign);
            Assert.True(u.BaseThirdBefore && u.OutsBefore == 2);
        }
        Assert.True(seen > 0);
    }

    /// <summary>打席途中のサヨナラ（暴投で三塁走者が生還）。</summary>
    [Fact]
    public void Unresolved_WalkoffInTheMiddleOfThePlateAppearance()
    {
        var ctx = new GameContext();
        ctx = ctx with { Baserunning = ctx.Baserunning with { WildPitchProb = 1.0 } };
        var seen = 0;
        for (ulong seed = 1; seed <= 60; seed++)
        {
            var r = Scenario(seed, new ScenarioStart { Inning = 9, IsTop = false, Outs = 0, OnThird = true, AwayScore = 2, HomeScore = 2 }, ctx)
                .FinishRemaining();
            AssertPitchCounts(r);
            if (r.UnresolvedPlateAppearances.Count == 0) continue;
            var u = r.UnresolvedPlateAppearances[^1];
            if (u.IsTop || u.LogIndex != r.Log.Count) continue;
            seen++;
            // 9回で決まらず延長に入ったシードもある（同点の裏で三塁走者が還ってサヨナラ＝1点差）。
            Assert.Equal(u.DefenseRunsBefore, u.OffenseRunsBefore);
            Assert.Equal(u.OffenseRunsBefore + 1, r.HomeRuns);
            Assert.True(u.BaseThirdBefore);
        }
        Assert.True(seen > 0);
    }

    // ===== 打席途中の交代 =====

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MidPlateAppearanceChange_RecordsThePitchAndThePlayers(bool pitcher)
    {
        var rng = new Xoshiro256Random(5);
        var found = false;
        for (ulong seed = 1; seed <= 10 && !found; seed++)
        {
            var prog = new MatchProgression(
                WithIds(StrengthTeamFactory.Create(58.0, "A", rng.Fork(1)), 100), WithIds(StrengthTeamFactory.Create(60.0, "B", rng.Fork(2)), 200),
                new GameContext { CapturePitches = true }, seed);
            // 1球投げて打席が続いているところ（表＝B の守り・A の攻め）で替える。
            while (prog.LastPitch is null) prog.AdvancePitch();
            if (prog.ConfirmedPlateAppearances > 0) continue;
            var thrown = prog.LastPitch!.PitchNumberInPa;
            var sub = prog.SubstitutionOptions(teamIsAway: !pitcher).Reserves
                .First(p => !pitcher || p.Position == KokoSim.Engine.Match.Field.FieldPosition.Pitcher);
            var ok = pitcher ? prog.ChangePitcher(teamIsAway: false, sub) : prog.PinchHit(teamIsAway: true, sub);
            if (!ok) continue;
            while (prog.ConfirmedPlateAppearances == 0) prog.AdvancePitch();
            var log = prog.BuildResult().Log;
            var change = Assert.Single(log[0].Changes);
            found = true;

            Assert.Equal(pitcher, change.IsPitcher);
            Assert.Equal(thrown + 1, change.PitchNumber);
            Assert.Equal(sub.SourceId, change.In.SourceId);
            Assert.NotEqual(change.In, change.Out);
            Assert.Equal(pitcher ? log[0].PitcherSourceId : log[0].BatterSourceId, change.In.SourceId);
            if (log.Count > 1) Assert.Empty(log[1].Changes);
        }
        Assert.True(found, "打席途中の交代を起こせなかった");
        Assert.All(Games.SelectMany(r => r.Log), e => Assert.Empty(e.Changes));   // AI は打席の境目でしか替えない
    }

    // ===== 道具 =====

    private static IEnumerable<((int, int) Order, IReadOnlyList<PitchRecord> Pitches)> Sides(GameResult r)
        => r.Log.Select((e, i) => ((i, 1), e.PitchLog ?? Array.Empty<PitchRecord>()))
            .Concat(r.UnresolvedPlateAppearances.Select(u => ((u.LogIndex, 0), u.PitchLog)));

    /// <summary>その企図が起きた打席の球（決着した打席か、3アウトで終わった未決着の打席）。</summary>
    private static IReadOnlyList<PitchRecord> Pitches(GameResult r, bool isTop, int logIndex, int inning)
        => r.UnresolvedPlateAppearances.FirstOrDefault(u => u.LogIndex == logIndex && u.IsTop == isTop && u.Inning == inning)?.PitchLog
           ?? r.Log[logIndex].PitchLog!;
}
