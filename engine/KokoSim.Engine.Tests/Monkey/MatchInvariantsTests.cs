using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Monkey;

/// <summary>
/// 不変条件の検査（設計書26 §3）。健全な試合は赤にならず、わざと壊した結果は名前付きで赤になる＝検査が見張りとして働く。
/// </summary>
public sealed class MatchInvariantsTests
{
    private static readonly GameContext Ctx = new();

    private static GameResult Healthy(ulong seed = 7)
        => GameEngine.Play(MonkeyTestTeams.Make("A") with { Tactics = new StandardTacticsBrain() },
            MonkeyTestTeams.Make("H") with { Tactics = new StandardTacticsBrain() }, Ctx, new Xoshiro256Random(seed));

    private static void AssertBroken(GameResult broken, string name)
        => Assert.Contains(MatchInvariants.Check(broken, Ctx), v => v.Name == name);

    [Theory]
    [InlineData(1UL)]
    [InlineData(7UL)]
    [InlineData(42UL)]
    public void HealthyGame_HasNoViolations(ulong seed)
        => Assert.Empty(MatchInvariants.Check(Healthy(seed), Ctx));

    [Fact]
    public void LineScoreMismatch_IsDetected()
    {
        var r = Healthy();
        AssertBroken(r with { AwayRuns = r.AwayRuns + 1 }, "lineScore-vs-runs");
    }

    [Fact]
    public void LogRunsMismatch_IsDetected()
    {
        var r = Healthy();
        var log = r.Log.Select(e => e).ToList();
        var i = log.FindLastIndex(e => e.IsTop);
        log[i] = log[i] with { RunsScored = log[i].RunsScored + 1 };
        AssertBroken(r with { Log = log }, "log-runs-vs-runs");
    }

    [Fact]
    public void BoxScoreRunsMismatch_IsDetected()
    {
        var r = Healthy();
        var batting = r.AwayBatting.ToList();
        batting[0] = batting[0] with { Runs = batting[0].Runs + 1 };
        AssertBroken(r with { AwayBatting = batting }, "boxscore-runs");
    }

    [Fact]
    public void BoxScoreHitsMismatch_IsDetected()
    {
        var r = Healthy();
        AssertBroken(r with { HomeHits = r.HomeHits + 1 }, "boxscore-hits");
    }

    [Fact]
    public void PitchCountMismatch_IsDetected()
    {
        var r = Healthy();
        AssertBroken(r with { TotalPitches = r.TotalPitches + 5 }, "pitch-count");
    }

    [Fact]
    public void PitchingRunsMismatch_IsDetected()
    {
        var r = Healthy();
        var pitching = r.HomePitching.ToList();
        pitching[0] = pitching[0] with { Runs = pitching[0].Runs + 1 };
        AssertBroken(r with { HomePitching = pitching }, "pitching-runs");
    }

    [Fact]
    public void PitchingOutsMismatch_IsDetected()
    {
        var r = Healthy();
        var pitching = r.AwayPitching.ToList();
        pitching[0] = pitching[0] with { Outs = pitching[0].Outs + 1 };
        AssertBroken(r with { AwayPitching = pitching }, r.WalkoffWin || r.MercyEnded ? "pitching-outs-over" : "pitching-outs-mismatch");
    }

    [Fact]
    public void PitchingOutsOverCap_IsDetectedEvenWhenEndedEarly()
    {
        // 途中終了（サヨナラ・コールド）でも上限（相手の攻撃半回数×3）は超えられない（issue #2557）。
        var r = Healthy();
        var pitching = r.AwayPitching.ToList();
        pitching[0] = pitching[0] with { Outs = pitching[0].Outs + 1 };
        AssertBroken(r with { MercyEnded = true, AwayPitching = pitching }, "pitching-outs-over");
    }

    [Fact]
    public void FourthOut_IsDetected()
    {
        var r = Healthy();
        var log = r.Log.ToList();
        log[0] = log[0] with { OutsBefore = 2, OutsThisPa = 2 };
        AssertBroken(r with { Log = log }, "outs-over-three");
    }

    [Fact]
    public void OutsBeforeOutOfRange_IsDetected()
    {
        var r = Healthy();
        var log = r.Log.ToList();
        log[0] = log[0] with { OutsBefore = 3 };
        AssertBroken(r with { Log = log }, "outs-range");
    }

    [Fact]
    public void LogGoingBackwards_IsDetected()
    {
        var r = Healthy();
        var log = r.Log.ToList();
        log[^1] = log[^1] with { Inning = 1, IsTop = true };
        AssertBroken(r with { Log = log }, "log-order");
    }

    [Fact]
    public void TieBeforeMaxInnings_IsDetected()
    {
        var r = Healthy();
        AssertBroken(r with { HomeRuns = r.AwayRuns, HomeLineScore = new[] { r.AwayRuns }, InningsPlayed = 5 }, "tie-before-max");
    }

    [Fact]
    public void Reentry_IsDetected()
    {
        var r = Healthy();
        var starter = new SubstitutionPlayer(null, 4, "A04");
        var sub = new SubstitutionPlayer(null, 21, "A21");
        SubstitutionEvent Ev(int inning, SubstitutionPlayer @in, SubstitutionPlayer @out) => new(inning, true, true, new[]
        {
            new SubstitutionEntry(SubstitutionEntryKind.DefensiveSub, 4, @in, @out, FieldPosition.ThirdBase),
        });
        var log = new[] { Ev(5, sub, starter), Ev(7, starter, sub) };
        AssertBroken(r with { SubstitutionLog = log }, "reentry");
    }

    /// <summary>DHの選手を登板させ、旧投手が守備に残る形（Backfill が本人）は再出場ではない（#3002-4）。</summary>
    [Fact]
    public void DhToMound_OldPitcherStaysInTheField_IsNotReentry()
    {
        var change = new PitchingChangeOutcome(PitchingChangeKind.DhToMound, "AP", 1, null, "AR", 2, null, FieldPosition.LeftField, "AP", 1, null);
        var r = Healthy() with { PitchingChangeLog = new[] { new PitchingChangeEvent(5, false, true, change) } };
        Assert.DoesNotContain(MatchInvariants.Check(r, Ctx), v => v.Name == "reentry");
    }

    /// <summary>旧投手が退場する形（Backfill が別人）のあとに戻ったら再出場。</summary>
    [Fact]
    public void DhToMound_OldPitcherRetired_ThenBack_IsReentry()
    {
        var first = new PitchingChangeOutcome(PitchingChangeKind.DhToMound, "AP", 1, null, "AR", 2, null, FieldPosition.LeftField, "AB", 9, null);
        var back = new PitchingChangeOutcome(PitchingChangeKind.ReserveRelief, "AR", 2, null, "AP", 1, null, null, null, 0, null);
        var log = new[] { new PitchingChangeEvent(4, false, true, first), new PitchingChangeEvent(6, false, true, back) };
        AssertBroken(Healthy() with { PitchingChangeLog = log }, "reentry");
    }

    [Fact]
    public void PitcherReentry_IsDetected()
    {
        var r = Healthy();
        var outcome = new PitchingChangeOutcome(PitchingChangeKind.ReserveRelief, "AP", 1, null, "AR", 2, null, null, null, 0, null);
        var back = new PitchingChangeOutcome(PitchingChangeKind.ReserveRelief, "AR", 2, null, "AP", 1, null, null, null, 0, null);
        var log = new[] { new PitchingChangeEvent(4, false, true, outcome), new PitchingChangeEvent(6, false, true, back) };
        AssertBroken(r with { PitchingChangeLog = log }, "reentry");
    }

    // 代打（交代ログ）で退いた投手 AP が、その後の投野交代・コンバートで守備へ回って戻る（issue #2477）。
    // 守備へ回った旧投手は継投ログの Backfill にだけ現れる。
    private static GameResult PinchHitThenBackfill(PitchingChangeKind kind, int substitutionsBefore)
    {
        var pinchHit = new SubstitutionEvent(5, true, true, new[]
        {
            new SubstitutionEntry(SubstitutionEntryKind.PinchHit, 9, new SubstitutionPlayer(null, 21, "A21"),
                new SubstitutionPlayer(null, 1, "AP"), FieldPosition.Pitcher),
        });
        var change = new PitchingChangeOutcome(kind, "AP", 1, null, "AR", 2, null, FieldPosition.CenterField, "AP", 1, null);
        return Healthy() with
        {
            SubstitutionLog = new[] { pinchHit },
            PitchingChangeLog = new[] { new PitchingChangeEvent(5, false, true, change) { SubstitutionsBefore = substitutionsBefore } },
        };
    }

    [Theory]
    [InlineData(PitchingChangeKind.TwoWaySwap)]
    [InlineData(PitchingChangeKind.PitcherConvertedRelief)]
    public void RetiredPitcherBackInTheField_IsDetected(PitchingChangeKind kind)
        => AssertBroken(PinchHitThenBackfill(kind, substitutionsBefore: 1), "reentry");

    /// <summary>同じ回でも、守備へ回ってから代打で退いたのなら再出場ではない（2本のログを起きた順に並べて見る）。</summary>
    [Theory]
    [InlineData(PitchingChangeKind.TwoWaySwap)]
    [InlineData(PitchingChangeKind.PitcherConvertedRelief)]
    public void PitcherMovedToTheFieldThenPinchHit_IsNotReentry(PitchingChangeKind kind)
        => Assert.DoesNotContain(MatchInvariants.Check(PinchHitThenBackfill(kind, substitutionsBefore: 0), Ctx), v => v.Name == "reentry");

    [Fact]
    public void BoxScoreNegativeAndImpossible_AreDetected()
    {
        var r = Healthy();
        var batting = r.AwayBatting.ToList();
        batting[0] = batting[0] with { Hits = batting[0].AtBats + 1 };
        AssertBroken(r with { AwayBatting = batting }, "boxscore-hits-over-ab");
    }

    // ---- 進行中の編成 ----

    private static Player At(FieldPosition pos, string name) => new() { Name = name, Position = pos };

    private static List<Player> Nine() => new()
    {
        At(FieldPosition.Catcher, "c"), At(FieldPosition.FirstBase, "1"), At(FieldPosition.SecondBase, "2"),
        At(FieldPosition.ThirdBase, "3"), At(FieldPosition.Shortstop, "s"), At(FieldPosition.LeftField, "l"),
        At(FieldPosition.CenterField, "m"), At(FieldPosition.RightField, "r"), At(FieldPosition.Pitcher, "p"),
    };

    [Fact]
    public void Lineup_Healthy_IsClean()
    {
        var nine = Nine();
        Assert.Empty(MatchInvariants.CheckLineup("先攻", nine, usesDh: false, nine[8]));
    }

    [Fact]
    public void Lineup_WrongSize_IsDetected()
    {
        var nine = Nine();
        nine.RemoveAt(0);
        Assert.Contains(MatchInvariants.CheckLineup("先攻", nine, false, nine[7]), v => v.Name == "lineup-size");
    }

    [Fact]
    public void Lineup_SamePlayerTwice_IsDetected()
    {
        var nine = Nine();
        nine[1] = nine[0];
        Assert.Contains(MatchInvariants.CheckLineup("先攻", nine, false, nine[8]), v => v.Name == "lineup-duplicate");
    }

    [Fact]
    public void Lineup_TwoPlayersAtOnePosition_IsDetected()
    {
        var nine = Nine();
        nine[1] = nine[1] with { Position = FieldPosition.Catcher };
        Assert.Contains(MatchInvariants.CheckLineup("先攻", nine, false, nine[8]), v => v.Name == "defense-not-nine");
    }

    [Fact]
    public void Lineup_Dh_Healthy_AndBroken()
    {
        var nine = Nine();
        var pitcher = nine[8];
        nine[8] = At(FieldPosition.DesignatedHitter, "dh");
        Assert.Empty(MatchInvariants.CheckLineup("後攻", nine, true, pitcher));

        nine[8] = pitcher;   // DH制なのに投手が打順に居る
        Assert.NotEmpty(MatchInvariants.CheckLineup("後攻", nine, true, pitcher));
    }

    [Fact]
    public void Lineup_TwoWayDh_AllowsThePitcherInTheDhSlot()
    {
        var nine = Nine();
        var ace = nine[8];                                // 投手兼DH＝DH の枠に先発投手その人（守備位置は投手のまま）
        Assert.Empty(MatchInvariants.CheckLineup("後攻", nine, true, ace, twoWay: true));
        var reliever = At(FieldPosition.Pitcher, "二番手");   // 降板後も DH の枠は先発のまま
        Assert.Empty(MatchInvariants.CheckLineup("後攻", nine, true, reliever, twoWay: true));

        nine[0] = At(FieldPosition.Pitcher, "別の投手");      // 投手の枠が2つは不正
        Assert.NotEmpty(MatchInvariants.CheckLineup("後攻", nine, true, ace, twoWay: true));
    }

    [Fact]
    public void Canonical_SameSeedSame_DifferentSeedDifferent()
    {
        Assert.Equal(MatchInvariants.Canonical(Healthy(7)), MatchInvariants.Canonical(Healthy(7)));
        Assert.NotEqual(MatchInvariants.Canonical(Healthy(7)), MatchInvariants.Canonical(Healthy(8)));
    }

    /// <summary>成績の付け方だけが違う試合でも文字列が変わる（issue #3068）。スコアと球の列が同じでも見逃さない。</summary>
    [Fact]
    public void Canonical_ChangesWhenOnlyStatsDiffer()
    {
        var r = Healthy(7);
        var baseText = MatchInvariants.Canonical(r);
        var mutations = new Dictionary<string, GameResult>
        {
            ["自責点"] = r with { AwayPitching = r.AwayPitching.Select((p, i) => i == 0 ? p with { EarnedRuns = p.EarnedRuns + 1 } : p).ToList() },
            ["与死球"] = r with { HomePitching = r.HomePitching.Select((p, i) => i == 0 ? p with { HitBatters = p.HitBatters + 1 } : p).ToList() },
            ["被本塁打"] = r with { AwayPitching = r.AwayPitching.Select((p, i) => i == 0 ? p with { HomeRunsAllowed = p.HomeRunsAllowed + 1 } : p).ToList() },
            ["盗塁"] = r with { AwayBatting = r.AwayBatting.Select((b, i) => i == 0 ? b with { StolenBases = b.StolenBases + 1 } : b).ToList() },
            ["盗塁死"] = r with { AwayBatting = r.AwayBatting.Select((b, i) => i == 0 ? b with { CaughtStealing = b.CaughtStealing + 1 } : b).ToList() },
            ["二塁打"] = r with { HomeBatting = r.HomeBatting.Select((b, i) => i == 0 ? b with { Doubles = b.Doubles + 1 } : b).ToList() },
            ["死球"] = r with { HomeBatting = r.HomeBatting.Select((b, i) => i == 0 ? b with { HitByPitches = b.HitByPitches + 1 } : b).ToList() },
            ["犠打"] = r with { HomeBatting = r.HomeBatting.Select((b, i) => i == 0 ? b with { SacrificeHits = b.SacrificeHits + 1 } : b).ToList() },
            ["個人の失策（選手）"] = r with { AwayFielding = new[] { new FieldingLine(1, FieldPosition.Pitcher, "遊", 1) } },
            ["個人の失策（別の選手）"] = r with { AwayFielding = new[] { new FieldingLine(2, FieldPosition.Pitcher, "遊", 1) } },
            ["盗塁の企図"] = r with { StealLog = new[] { new StealAttemptEvent(1, true, 0, 1, StealTarget.Second, true, false, Who, Who, Who) } },
            ["継投"] = r with { PitchingChangeLog = new[] { new PitchingChangeEvent(5, true, false, default) } },
        };
        // 同じ「個人の失策」でも選手が違えば変わる
        Assert.NotEqual(MatchInvariants.Canonical(mutations["個人の失策（選手）"]), MatchInvariants.Canonical(mutations["個人の失策（別の選手）"]));
        foreach (var (name, m) in mutations)
            Assert.True(baseText != MatchInvariants.Canonical(m), $"{name} だけ違う結果で文字列が変わらない");
        Assert.True(r.Log.Count > 0);
        var logs = r.Log.ToList();
        logs[0] = logs[0] with { Rbi = logs[0].Rbi + 1 };
        Assert.NotEqual(baseText, MatchInvariants.Canonical(r with { Log = logs }));
        logs[0] = r.Log[0] with { ErrorKind = KokoSim.Engine.Match.Fielding.FieldingErrorKind.Fumble };
        Assert.NotEqual(baseText, MatchInvariants.Canonical(r with { Log = logs }));
    }

    private static readonly SubstitutionPlayer Who = new(1, 1, "誰か");
}
