using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Core;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;
using KokoSim.Engine.Tests.Match.Game;
using Xunit;

namespace KokoSim.Engine.Tests.Analytics;

/// <summary>
/// 分析用の記録（設計書24 §9・issue #1909）。記録から数えた基本成績がボックススコアと全部一致すること、
/// デバッグの試合が空になること、打席側・打席途中の交代・選手のキーが正しく入ること。
/// </summary>
public sealed class GameEventFactoryTests
{
    private static GameEventHeader Header(bool managerIsAway = true) => new()
    {
        Year = 2, Week = 15, Month = 7, Day = 13, Sequence = 8, Kind = TournamentKind.Summer, RoundName = "3回戦",
        IsOfficial = true, OpponentId = 77, OpponentName = "北嶺", OpponentTier = Tier.B, StadiumId = "s",
        ManagerIsAway = managerIsAway,
    };

    /// <summary>代表カード。どれも両校の選手にIDを振る。</summary>
    public static IEnumerable<object[]> Cards() => new[] { "ai", "no-tactics", "dh", "wild", "endrun", "pickoff" }.Select(c => new object[] { c });

    private static GameResult Play(string card, ulong seed)
    {
        var rng = new Xoshiro256Random(seed);
        var ctx = new GameContext { TieBreakEnabled = true };
        ITacticsBrain Ai(SchoolStyle s) => new AiTacticsBrain(new AiProfile(TacticalSense: 85, TierRank: 6, s));
        Team Make(double strength, string name, int first, ITacticsBrain? brain, bool dh = false) => AnalyticsObservationTests.WithIds(
            StrengthTeamFactory.Create(strength, name, rng.Fork((ulong)first), modernRules: dh ? new ModernRules() : null, calendarYear: 2026)
                with { Tactics = brain }, first);
        switch (card)
        {
            case "ai": return AnalyticsObservationTests.Play(seed);
            case "no-tactics": return GameEngine.Play(Make(45, "A", 100, null), Make(70, "B", 200, null), ctx, rng.Fork(9));
            case "dh":
                return GameEngine.Play(Make(58, "A", 100, Ai(SchoolStyle.TotalBaseball), dh: true),
                    Make(60, "B", 200, Ai(SchoolStyle.DefensiveMinded), dh: true), ctx with { Weather = new WeatherCoefficients() }, rng.Fork(9));
            case "wild":   // 暴投・振り逃げ・重盗・失策が多い試合
                return GameEngine.Play(Make(50, "A", 100, Ai(SchoolStyle.SmallBall)), Make(50, "B", 200, Ai(SchoolStyle.SmallBall)), ctx with
                {
                    Baserunning = ctx.Baserunning with { WildPitchProb = 0.2, DropThirdStrikeReachProb = 0.5, DoubleStealThirdBreakProb = 1.0 },
                    Fielding = ctx.Fielding with { ErrorBaseProb = 0.1 },
                }, rng.Fork(9));
            case "pickoff":
                return GameEngine.Play(Make(50, "A", 100, Ai(SchoolStyle.SmallBall)), Make(50, "B", 200, Ai(SchoolStyle.SmallBall)), ctx with
                {
                    Baserunning = ctx.Baserunning with { PickoffBaseProb = 0.4 },
                }, rng.Fork(9));
            case "endrun": // 走者一塁のたびにエンドラン・スクイズを押す（プレイヤーの采配）
                var prog = new MatchProgression(Make(50, "A", 100, null), Make(50, "B", 200, null), ctx with { CapturePitches = true }, seed);
                while (prog.AdvancePitch() != AdvancePitchResult.Finished)
                    foreach (var away in new[] { true, false })
                    {
                        if (prog.LastPitch?.BaseThird == true) prog.SetPitchBattingOverride(away, PitchBattingOverride.Squeeze);
                        else prog.SetOffensiveSign(away, OffensiveSign.HitAndRun);
                    }
                return prog.BuildResult();
            default: throw new ArgumentOutOfRangeException(nameof(card));
        }
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public void CountedFromEvents_MatchesTheBoxScore(string card)
    {
        for (ulong seed = 1; seed <= 25; seed++)
            AssertMatchesBoxScore(Play(card, seed), $"{card}/{seed}");
    }

    private static void AssertMatchesBoxScore(GameResult r, string what)
    {
        var log = GameEventFactory.From(r, Header());
        foreach (var away in new[] { true, false })
        {
            var pas = log.PlateAppearances.Where(p => p.IsTop == away).ToArray();
            foreach (var line in away ? r.AwayBatting : r.HomeBatting)
            {
                var mine = pas.Where(p => p.IsResolved && p.BatterId == line.SourceId).ToArray();
                int Of(PlateAppearanceResult x) => mine.Count(p => p.Result == x);
                var steals = log.BaseRunning.Where(s => s.IsTop == away && s.RunnerId == line.SourceId).ToArray();
                var expected = (line.PlateAppearances, line.AtBats, line.Hits, line.Doubles, line.Triples, line.HomeRuns, line.Walks,
                    line.HitByPitches, line.StrikeOuts, line.SacrificeHits, line.SacrificeFlies, line.Rbi, line.StolenBases, line.CaughtStealing);
                var actual = (mine.Length, mine.Count(p => p.IsAtBat), mine.Count(p => p.Result!.Value.IsHit()),
                    Of(PlateAppearanceResult.Double), Of(PlateAppearanceResult.Triple), Of(PlateAppearanceResult.HomeRun),
                    Of(PlateAppearanceResult.Walk), Of(PlateAppearanceResult.HitByPitch), Of(PlateAppearanceResult.Strikeout),
                    mine.Count(p => p.SacBunt), mine.Count(p => p.SacFly), mine.Sum(p => p.Rbi),
                    steals.Count(s => s.Success), steals.Count(s => !s.Success));
                Assert.True(expected.Equals(actual), $"{what} 打者 {line.Name}: {expected} / {actual}");
            }
            // 記録にだけ居る打者は居ない。
            Assert.Equal((away ? r.AwayBatting : r.HomeBatting).Sum(b => b.PlateAppearances), pas.Count(p => p.IsResolved));

            var faced = log.PlateAppearances.Where(p => p.IsTop != away).ToArray();
            foreach (var line in away ? r.AwayPitching : r.HomePitching)
            {
                var mine = faced.Where(p => p.IsResolved && p.PitcherId == line.SourceId).ToArray();
                int Of(PlateAppearanceResult x) => mine.Count(p => p.Result == x);
                var outs = mine.Sum(p => p.Outs)
                           + log.BaseRunning.Count(s => s.IsTop != away && s.PitcherId == line.SourceId && !s.Success)
                           + log.RunnerOuts.Count(o => o.IsTop != away && o.PitcherId == line.SourceId);
                // 球数はボックススコアと同じ付き方（打席を終えた投手）で数える。
                var pitches = faced.Where(p => p.PitcherId == line.SourceId).Sum(p => p.Pitches.Count);
                var expected = (line.Outs, line.BattersFaced, line.Hits, line.HomeRunsAllowed, line.StrikeOuts, line.Walks, line.HitBatters, line.Pitches);
                var actual = (outs, mine.Length, mine.Count(p => p.Result!.Value.IsHit()), Of(PlateAppearanceResult.HomeRun),
                    Of(PlateAppearanceResult.Strikeout), Of(PlateAppearanceResult.Walk), Of(PlateAppearanceResult.HitByPitch), pitches);
                Assert.True(expected.Equals(actual), $"{what} 投手 {line.Name}: {expected} / {actual}");
            }
            Assert.Equal((away ? r.AwayPitching : r.HomePitching).Sum(p => p.BattersFaced), faced.Count(p => p.IsResolved));

            // ボックススコアの守備の行は選手ごとに1つ（位置は1つしか持たない）ので、選手で照合する。
            foreach (var line in away ? r.AwayFielding : r.HomeFielding)
                Assert.Equal(line.Errors, log.Fielding.Count(f => f.IsTop != away && f.FielderId == line.SourceId));
            Assert.Equal(away ? r.AwayErrors : r.HomeErrors, log.Fielding.Count(f => f.IsTop != away));
        }
        // 走塁の記録は、その球のある打席を指す。
        Assert.All(log.BaseRunning, s =>
        {
            var pa = log.PlateAppearances[s.PaIndex];
            Assert.Equal(s.IsTop, pa.IsTop);
            Assert.Equal(s.Pitchout, pa.Pitches[s.PitchNumber - 1].Pitchout);
        });
        Assert.All(log.Fielding, f => Assert.Equal(f.IsTop, log.PlateAppearances[f.PaIndex].IsTop));
    }

    /// <summary>上の照合が空振りしていない＝各カードに狙ったプレーが実際に入っている。</summary>
    /// <summary>本人の得点・失点・自責点は両軍ともボックススコアと一致し、0だけの行は持たない。</summary>
    [Fact]
    public void Runs_MatchTheBoxScore()
    {
        foreach (var r in Enumerable.Range(1, 10).Select(s => Play("ai", (ulong)s)))
        {
            var runs = GameEventFactory.From(r, Header()).Runs;
            Assert.Equal(runs.Count, runs.Select(x => (x.IsAway, x.PlayerId)).Distinct().Count());
            Assert.DoesNotContain(runs, x => x.Scored == 0 && x.Allowed == 0 && x.EarnedAllowed == 0);
            foreach (var (away, batting, pitching) in new[] { (true, r.AwayBatting, r.AwayPitching), (false, r.HomeBatting, r.HomePitching) })
            {
                var mine = runs.Where(x => x.IsAway == away).ToArray();
                foreach (var b in batting) Assert.Equal(b.Runs, mine.Where(x => x.PlayerId == b.SourceId).Sum(x => x.Scored));
                foreach (var p in pitching)
                    Assert.Equal((p.Runs, p.EarnedRuns), (mine.Where(x => x.PlayerId == p.SourceId).Sum(x => x.Allowed), mine.Where(x => x.PlayerId == p.SourceId).Sum(x => x.EarnedAllowed)));
                Assert.Equal(away ? r.AwayRuns : r.HomeRuns, mine.Sum(x => x.Scored));
                Assert.Equal(away ? r.HomeRuns : r.AwayRuns, mine.Sum(x => x.Allowed));
            }
        }
    }

    [Fact]
    public void Cards_ActuallyContainTheRarePlays()
    {
        GameEventLog[] Logs(string card) => Enumerable.Range(1, 25).Select(s => GameEventFactory.From(Play(card, (ulong)s), Header())).ToArray();
        var ai = Logs("ai");
        Assert.Contains(ai.SelectMany(g => g.BaseRunning), s => !s.Success);
        Assert.Contains(ai.SelectMany(g => g.PlateAppearances), p => p.SacBunt);
        Assert.Contains(ai.SelectMany(g => g.PlateAppearances), p => p.SacFly);
        Assert.Contains(Logs("wild").SelectMany(g => g.Fielding), f => f.Kind is not null);
        Assert.Contains(Logs("pickoff").SelectMany(g => g.RunnerOuts), o => o.Kind == RunnerOutKind.Pickoff);
        var endrun = Logs("endrun");
        Assert.Contains(endrun.SelectMany(g => g.RunnerOuts), o => o.Kind == RunnerOutKind.HitAndRun);
        Assert.Contains(endrun.SelectMany(g => g.RunnerOuts), o => o.Kind == RunnerOutKind.SqueezeRundown);
        Assert.Contains(endrun.SelectMany(g => g.PlateAppearances), p => !p.IsResolved);
        Assert.Contains(endrun.SelectMany(g => g.PlateAppearances).SelectMany(p => p.Pitches), p => p.ForcedSwing);
    }

    /// <summary>1球・打球・打席の中身が、元の記録の値そのもの。</summary>
    [Fact]
    public void Values_AreCopiedFromTheLog()
    {
        for (ulong seed = 1; seed <= 10; seed++)
        {
            var r = Play("ai", seed);
            var pas = GameEventFactory.From(r, Header()).PlateAppearances.Where(p => p.IsResolved).ToArray();
            Assert.Equal(r.Log.Count, pas.Length);
            foreach (var (e, pa) in r.Log.Zip(pas))
            {
                Assert.Equal((e.Inning, e.IsTop, e.BatterOrder, e.OutsBefore, e.OffenseRunsBefore, e.DefenseRunsBefore, e.RunsScored),
                    (pa.Inning, pa.IsTop, pa.BatterOrder, pa.OutsBefore, pa.OffenseRunsBefore, pa.DefenseRunsBefore, pa.RunsScored));
                Assert.Equal((e.BaseFirstBefore, e.BaseSecondBefore, e.BaseThirdBefore, e.BaseFirstAfter, e.BaseSecondAfter, e.BaseThirdAfter),
                    (pa.BaseFirstBefore, pa.BaseSecondBefore, pa.BaseThirdBefore, pa.BaseFirstAfter, pa.BaseSecondAfter, pa.BaseThirdAfter));
                Assert.Equal((e.IntentionalWalk, e.OutsThisPa >= 2), (pa.IntentionalWalk, pa.DoublePlay));
                Assert.Equal(
                    e.PitchLog!.Select(p => (p.Kind, p.BallsAfter, p.StrikesAfter, p.PitchType, p.LocationX, p.LocationY, p.AimX, p.AimY)),
                    pa.Pitches.Select(p => (p.Kind, p.BallsAfter, p.StrikesAfter, p.Type, p.LocationX, p.LocationY, p.AimX, p.AimY)));
                Assert.Equal(
                    e.PitchLog!.Select(p => (p.VelocityKmh, p.VerticalBreakM, p.HorizontalBreakM, p.Sign, p.Pitchout, p.ForcedTake, p.ForcedSwing)),
                    pa.Pitches.Select(p => (p.VelocityKmh, p.VerticalBreakM, p.HorizontalBreakM, p.Sign, p.Pitchout, p.ForcedTake, p.ForcedSwing)));

                // 打球は打席を終わらせたものだけ（バント・スクイズと、途中のファウルは持たない）。
                var last = e.PitchLog!.Count > 0 ? e.PitchLog[^1] : default;
                Assert.Equal(last.Kind == PitchKind.InPlay && last.BattedBall is not null, pa.BattedBall is not null);
                if (pa.BattedBall is not { } b) continue;
                var ball = last.BattedBall!;
                Assert.Equal((ball.ExitVelocityKmh, ball.LaunchAngleDeg, ball.BearingDeg, ball.MaxExitVelocityKmh, ball.ContactQuality),
                    (b.ExitVelocityKmh, b.LaunchAngleDeg, b.BearingDeg, b.MaxExitVelocityKmh, b.ContactQuality));
                Assert.Equal((e.BattedClass, last.LocationX, last.LocationY, e.FieldedBy, e.FieldedBySourceId),
                    (b.Class, b.PitchX, b.PitchY, b.FieldedBy, b.FielderId));
                Assert.Equal((e.LandingX, e.LandingZ, e.RangeM, e.HangTimeSeconds, e.FoulFly, (PlateAppearanceResult?)e.Result),
                    (b.LandingX, b.LandingZ, b.RangeM, b.HangTimeSeconds, b.FoulFly, pa.Result));
            }
        }
    }

    // ===== デバッグ用の試合 =====

    [Fact]
    public void DebugGames_BecomeEmpty()
    {
        var r = Play("ai", 1);
        var spins = new[] { new PitchSpinLine(true, 100, PitchType.Fastball, 2000) };
        foreach (var debug in new[] { r with { ScenarioId = "x" }, r with { HasForcedOutcomes = true } })
        {
            var log = GameEventFactory.From(debug, Header() with { Spins = spins });
            Assert.True(log.IsEmpty);
            Assert.Empty(log.BaseRunning);
            Assert.Empty(log.RunnerOuts);
            Assert.Empty(log.Fielding);
            Assert.Empty(log.Header.Spins);
            var store = new AnalyticsEventStore();
            store.Add(log);
            Assert.Empty(store.Games);
        }
        Assert.False(GameEventFactory.From(r, Header()).IsEmpty);
    }

    // ===== 打席側・打席途中の交代 =====

    [Fact]
    public void SwitchHitter_StandsOppositeToThePitcher()
    {
        for (ulong seed = 1; seed <= 6; seed++)
        {
            var rng = new Xoshiro256Random(seed);
            Team Switch(Team t) => t with { BattingOrder = t.BattingOrder.Select(p => p with { Bats = Handedness.Switch }).ToArray() };
            var r = GameEngine.Play(
                Switch(AnalyticsObservationTests.WithIds(StrengthTeamFactory.Create(55, "A", rng.Fork(1)), 100)),
                Switch(AnalyticsObservationTests.WithIds(StrengthTeamFactory.Create(55, "B", rng.Fork(2)), 200)), new GameContext(), rng.Fork(3));
            foreach (var (e, pa) in r.Log.Zip(GameEventFactory.From(r, Header()).PlateAppearances))
            {
                var expected = e.BatterBats != Handedness.Switch ? e.BatterBats
                    : e.PitcherThrows == Handedness.Left ? Handedness.Right : Handedness.Left;
                Assert.Equal(expected, pa.BatterSide);
                Assert.All(pa.Pitches, p => Assert.Equal((expected, e.PitcherThrows), (p.BatterSide, p.PitcherThrows)));
            }
        }
    }

    /// <summary>
    /// 打席途中で左→右の投手に替わる: 前の球は替わる前の投手のもの・両打ちの打席側も球ごとに変わる。
    /// 打席の結果と球数（ボックススコア）は打席を終えた投手に付く。
    /// </summary>
    [Fact]
    public void MidPlateAppearancePitcherChange_SplitsThePitches()
    {
        var seen = 0;
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var rng = new Xoshiro256Random(seed);
            var away = AnalyticsObservationTests.WithIds(StrengthTeamFactory.Create(55, "A", rng.Fork(1)), 100);
            away = away with { BattingOrder = away.BattingOrder.Select(p => p with { Bats = Handedness.Switch }).ToArray() };
            var home = AnalyticsObservationTests.WithIds(StrengthTeamFactory.Create(55, "B", rng.Fork(2)), 200);
            home = home with
            {
                BattingOrder = home.BattingOrder.Select((p, i) => i == home.PitcherSlot ? p with { Throws = Handedness.Left } : p).ToArray(),
                Reserves = home.Reserves.Select(p => p with { Throws = Handedness.Right }).ToArray(),
            };
            var prog = new MatchProgression(away, home, new GameContext { CapturePitches = true }, seed);
            while (prog.LastPitch is null) prog.AdvancePitch();
            if (prog.ConfirmedPlateAppearances > 0) continue;
            var starter = home.BattingOrder[home.PitcherSlot].SourceId;
            var sub = prog.SubstitutionOptions(teamIsAway: false).Reserves.First(p => p.Position == FieldPosition.Pitcher);
            if (!prog.ChangePitcher(teamIsAway: false, sub)) continue;
            var r = prog.FinishRemaining();
            var log = GameEventFactory.From(r, Header());
            var pa = log.PlateAppearances[0];
            seen++;

            Assert.Equal(new AtBatChangeEvent(2, true, starter, sub.SourceId), Assert.Single(pa.Changes));
            Assert.Equal((starter, Handedness.Left, Handedness.Right), (pa.Pitches[0].PitcherId, pa.Pitches[0].PitcherThrows, pa.Pitches[0].BatterSide));
            Assert.All(pa.Pitches.Skip(1), p => Assert.Equal((sub.SourceId, Handedness.Right, Handedness.Left), (p.PitcherId, p.PitcherThrows, p.BatterSide)));
            Assert.Equal((sub.SourceId, Handedness.Left), (pa.PitcherId, pa.BatterSide));
            AssertMatchesBoxScore(r, $"交代/{seed}");

            var store = new AnalyticsEventStore();
            store.Add(log);
            Assert.Single(store.PitchesThrownBy(new PlayerKey(77, starter!.Value)));   // 相手校＝後攻
            Assert.Empty(store.BattersFacedBy(new PlayerKey(77, starter.Value)));
        }
        Assert.True(seen > 0);
    }

    /// <summary>同じ打席で投手が2度・打者が1度替わっても、球ごとの本人が正しい。</summary>
    [Fact]
    public void SeveralChangesInOnePlateAppearance_ResolveEachPitch()
    {
        SubstitutionPlayer P(int id) => new(id, 0, "");
        var pitch = new PitchRecord(PitchKind.Ball, 0, 0, PitchType.Fastball, 0, 0.5, 130, 0, 0.5);
        var entry = new PlayLogEntry(1, true, "打者", PlateAppearanceResult.Walk, 0,
            BatterSourceId: 2, BatterBats: Handedness.Right, PitcherSourceId: 13, PitcherThrows: Handedness.Right,
            PitchLog: Enumerable.Repeat(pitch, 6).ToArray())
        {
            Changes = new[]
            {
                new MidPlateAppearanceChange(2, true, P(11), P(12), Handedness.Right),
                new MidPlateAppearanceChange(4, false, P(1), P(2), Handedness.Switch),
                new MidPlateAppearanceChange(5, true, P(12), P(13), Handedness.Left),
            },
        };
        var r = Play("no-tactics", 1) with { Log = new[] { entry } };

        var pitches = GameEventFactory.From(r with
        {
            StealLog = Array.Empty<StealAttemptEvent>(), RunnerOutLog = Array.Empty<RunnerOutEvent>(),
            UnresolvedPlateAppearances = Array.Empty<UnresolvedPlateAppearance>(),
        }, Header()).PlateAppearances[0].Pitches;

        Assert.Equal(new int?[] { 11, 12, 12, 12, 13, 13 }, pitches.Select(p => p.PitcherId));
        Assert.Equal(new int?[] { 1, 1, 1, 2, 2, 2 }, pitches.Select(p => p.BatterId));
        Assert.Equal(new[] { Handedness.Left, Handedness.Right, Handedness.Right, Handedness.Right, Handedness.Right, Handedness.Right },
            pitches.Select(p => p.BatterSide));
    }

    // ===== 選手のキー・台帳・見出し =====

    /// <summary>両校に同じ選手IDが居ても混ざらない。学校のキーの付け替えは見出しだけで済む。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Store_FindsPlayersBySchoolAndId(bool managerIsAway)
    {
        var rng = new Xoshiro256Random(3);
        var r = GameEngine.Play(
            AnalyticsObservationTests.WithIds(StrengthTeamFactory.Create(55, "A", rng.Fork(1)), 1),
            AnalyticsObservationTests.WithIds(StrengthTeamFactory.Create(55, "B", rng.Fork(2)), 1), new GameContext(), rng.Fork(3));
        var log = GameEventFactory.From(r, Header(managerIsAway));
        var store = new AnalyticsEventStore();
        store.Add(log);
        store.Add(log with { Header = log.Header with { SchoolId = 900 } });

        foreach (var (own, school) in new[] { (true, MatchRecordBook.ManagerKey), (true, 900), (false, 77) })
        {
            var away = own == managerIsAway;
            var games = own ? 1 : 2;
            foreach (var line in away ? r.AwayBatting : r.HomeBatting)
                Assert.Equal(line.PlateAppearances * games, store.PlateAppearancesOf(new PlayerKey(school, line.SourceId!.Value)).Count());
            foreach (var line in away ? r.AwayPitching : r.HomePitching)
            {
                var key = new PlayerKey(school, line.SourceId!.Value);
                Assert.Equal(line.BattersFaced * games, store.BattersFacedBy(key).Count());
                Assert.Equal(line.Pitches * games, store.PitchesThrownBy(key).Count());
            }
        }
        var batter = r.AwayBatting[0].SourceId!.Value;
        var seenPitches = r.Log.Where(e => e.IsTop && e.BatterSourceId == batter).Sum(e => e.PitchLog!.Count);
        Assert.Equal(seenPitches * (managerIsAway ? 1 : 2),
            store.PitchesSeenBy(new PlayerKey(managerIsAway ? MatchRecordBook.ManagerKey : 77, batter)).Count());
    }

    /// <summary>未決着の打席は、打席にも対戦打者にも数えない。球だけは両方から引ける。</summary>
    [Fact]
    public void Store_CountsUnresolvedPlateAppearancesOnlyAsPitches()
    {
        var log = Enumerable.Range(1, 25).Select(s => GameEventFactory.From(Play("endrun", (ulong)s), Header()))
            .First(g => g.PlateAppearances.Any(p => !p.IsResolved));
        var u = log.PlateAppearances.First(p => !p.IsResolved);
        var store = new AnalyticsEventStore();
        store.Add(log with { PlateAppearances = new[] { u } });
        var (batter, pitcher) = (log.BatterKey(u)!.Value, log.PitcherKey(u)!.Value);

        Assert.Empty(store.PlateAppearancesOf(batter));
        Assert.Empty(store.BattersFacedBy(pitcher));
        Assert.Equal(u.Pitches.Count, store.PitchesSeenBy(batter).Count());
        Assert.Equal(u.Pitches.Count, store.PitchesThrownBy(pitcher).Count());
    }

    [Fact]
    public void Store_FindsStealsAndErrors()
    {
        var store = new AnalyticsEventStore();
        var results = Enumerable.Range(1, 10).Select(s => Play("wild", (ulong)s)).ToArray();
        foreach (var r in results) store.Add(GameEventFactory.From(r, Header()));
        var runners = results.SelectMany(r => r.AwayBatting).Where(b => b.StolenBases + b.CaughtStealing > 0).GroupBy(b => b.SourceId!.Value).ToArray();
        Assert.NotEmpty(runners);
        Assert.All(runners, g => Assert.Equal(g.Sum(b => b.StolenBases + b.CaughtStealing),
            store.StealAttemptsBy(new PlayerKey(MatchRecordBook.ManagerKey, g.Key)).Count()));
        var fielders = results.SelectMany(r => r.HomeFielding).GroupBy(f => f.SourceId!.Value).ToArray();
        Assert.NotEmpty(fielders);
        Assert.All(fielders, g => Assert.Equal(g.Sum(f => f.Errors), store.ErrorsBy(new PlayerKey(77, g.Key)).Count()));
    }

    [Fact]
    public void KeyOf_IsNullWithoutAnIdOrAnOpponent()
    {
        var h = Header();
        Assert.Equal(new PlayerKey(MatchRecordBook.ManagerKey, 5), h.KeyOf(isAway: true, 5));
        Assert.Equal(new PlayerKey(77, 5), h.KeyOf(isAway: false, 5));
        Assert.Null(h.KeyOf(isAway: true, null));
        // 相手校が分からなくても、自校（−1）の選手とは混ざらない。
        Assert.Null((h with { OpponentId = new GameEventHeader().OpponentId }).KeyOf(isAway: false, 5));
        Assert.NotEqual(MatchRecordBook.ManagerKey, GameEventHeader.UnknownOpponent);
    }

    [Fact]
    public void Header_IsKeptAsGiven()
    {
        var h = Header() with { OwnGrades = new Dictionary<int, int> { [100] = 3 } };
        var kept = GameEventFactory.From(Play("ai", 1), h).Header;
        Assert.Equal(h with { Spins = kept.Spins, Releases = kept.Releases }, kept);
        Assert.Null(new GameEventHeader().Kind);   // 練習試合は大会種別なし
    }

    [Fact]
    public void Spins_AreTheModelValues_AndOnlyForThrownPitches()
    {
        var ctx = new GameContext();
        var rng = new Xoshiro256Random(4);
        var away = AnalyticsObservationTests.WithIds(StrengthTeamFactory.Create(55, "A", rng.Fork(1)), 100);
        var home = AnalyticsObservationTests.WithIds(StrengthTeamFactory.Create(55, "B", rng.Fork(2)), 200);
        var all = PitchSpinLines.Of(away, true, ctx.Pitching, ctx.Batting.AbilityEffect)
            .Concat(PitchSpinLines.Of(home, false, ctx.Pitching, ctx.Batting.AbilityEffect)).ToArray();

        // 既知の値: 球威が物差しの中央（今の物差しで50）のストレートは基準回転数。
        var average = away.BattingOrder[0] with
        {
            SourceId = 1, Pitching = new PitcherAttributes { Repertoire = new[] { PitchSlot.FastballOf(50 - AbilityScale.Delta) } },
        };
        var line = PitchSpinLines.Of(away with { BattingOrder = away.BattingOrder.Select((p, i) => i == 0 ? average : p).ToArray() },
            true, ctx.Pitching, ctx.Batting.AbilityEffect).Single(s => s.PlayerId == 1);
        Assert.Equal(ctx.Pitching.SpinRpmBase * ctx.Pitching.AxisFor(PitchType.Fastball).RpmScale, line.Rpm, 6);

        var r = GameEngine.Play(away, home, ctx, rng.Fork(3));
        var log = GameEventFactory.From(r, Header() with { Spins = all });
        var thrown = log.PlateAppearances.SelectMany(pa => pa.Pitches.Select(p => (Away: !pa.IsTop, p.PitcherId!.Value, p.Type)))
            .Distinct().OrderBy(x => x).ToArray();
        Assert.Equal(thrown, log.Header.Spins.Select(s => (s.IsAway, s.PlayerId, s.Type)).OrderBy(x => x));
        Assert.True(log.Header.Spins.Count < all.Length);
        Assert.All(log.Header.Spins, s => Assert.Contains(s, all));
    }
}
