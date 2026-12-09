using System;
using System.Linq;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>自責点の野球規則 9.16（issue #1934）。打席結果を固定して、場面ごとに失点と自責点を突き合わせる。</summary>
public sealed class EarnedRunRuleTests
{
    private static MatchProgression New(GameContext? ctx = null)
        => new(DeterminismCards.Team("A"), DeterminismCards.Team("H"), ctx ?? new GameContext(), 1UL);

    private static void Play(MatchProgression p, params ForcedOutcome[] outcomes)
    {
        foreach (var o in outcomes) { p.ForceNext(o); p.Advance(); }
    }

    private static (int Runs, int Earned) Charged(MatchProgression p)
    {
        var lines = p.BuildResult().HomePitching;
        return (lines.Sum(x => x.Runs), lines.Sum(x => x.EarnedRuns));
    }

    /// <summary>失策が無ければ3アウトだった後の得点は、本塁打でも自責点でない（9.16(a)）。</summary>
    [Fact]
    public void AfterAnErrorThatWouldHaveEndedTheInning_NothingIsEarned()
    {
        var p = New();
        Play(p, ForcedOutcome.Strikeout, ForcedOutcome.Strikeout, ForcedOutcome.ReachedOnError, ForcedOutcome.HomeRun, ForcedOutcome.HomeRun);
        Assert.Equal((3, 0), Charged(p));
    }

    /// <summary>失策を足しても3アウトに届かなければ、自分で出た走者の得点は自責点のまま。</summary>
    [Fact]
    public void BeforeTheWouldBeThirdOut_CleanRunsAreEarned()
    {
        var p = New();
        Play(p, ForcedOutcome.Strikeout, ForcedOutcome.ReachedOnError, ForcedOutcome.HomeRun);
        Assert.Equal((2, 1), Charged(p));
    }

    /// <summary>3アウトのはずの前に入った得点は、後の失策で自責点でなくならない。</summary>
    [Fact]
    public void RunsBeforeTheError_StayEarned()
    {
        var p = New();
        Play(p, ForcedOutcome.HomeRun, ForcedOutcome.Strikeout, ForcedOutcome.Strikeout, ForcedOutcome.ReachedOnError, ForcedOutcome.HomeRun);
        Assert.Equal((3, 1), Charged(p));
    }

    /// <summary>代走は、代わった走者の「失策で出た」を引き継ぐ。</summary>
    [Fact]
    public void PinchRunner_InheritsTheErrorOfTheRunner()
    {
        var p = New();
        Play(p, ForcedOutcome.ReachedOnError);
        var o = p.SubstitutionOptions(teamIsAway: true);
        Assert.True(p.PinchRun(teamIsAway: true, o.Runners[0].BaseIndex, o.Reserves.First(x => x.Name == "APR")));
        Play(p, ForcedOutcome.HomeRun);
        Assert.Equal((2, 1), Charged(p));
    }

    /// <summary>一巡した打者の2度目の出塁は、1度目が失策でも自責点になる。</summary>
    [Fact]
    public void BattingAround_TheSecondReachIsJudgedOnItsOwn()
    {
        var p = New();
        Play(p, new[] { ForcedOutcome.ReachedOnError }.Concat(Enumerable.Repeat(ForcedOutcome.HomeRun, 8))
            .Concat(new[] { ForcedOutcome.Single, ForcedOutcome.HomeRun }).ToArray());
        Assert.Equal((11, 10), Charged(p));
    }

    /// <summary>タイブレークで置かれた走者の得点は失点になるが自責点にならない。</summary>
    [Fact]
    public void TieBreakRunners_AreUnearned()
    {
        var p = New(new GameContext { TieBreakEnabled = true, TieBreakStartInning = 1 });
        Play(p, ForcedOutcome.HomeRun);
        Assert.Equal((3, 1), Charged(p));
    }

    private static Player Relieve(MatchProgression p)
    {
        var reliever = p.SubstitutionOptions(teamIsAway: false).PitcherCandidates.First(x => x.Name == "HR1");
        Assert.True(p.ChangePitcher(teamIsAway: false, reliever));
        return reliever;
    }

    private static (int Starter, int Reliever) RunsByPitcher(MatchProgression p)
    {
        var lines = p.BuildResult().HomePitching;
        return (lines.Single(x => x.Name == "HP").Runs, lines.Single(x => x.Name == "HR1").Runs);
    }

    /// <summary>引き継いだ走者を封殺して残った打者の得点は、走者を出した投手が負う（9.16(g)）。</summary>
    [Fact]
    public void BatterLeftOnByAForceOfAnInheritedRunner_BelongsToThePreviousPitcher()
    {
        // issue #2122: 走者一塁で併殺態勢（二塁手・遊撃手が二塁寄り＋前）が付き、二塁封殺の物理レースが
        // 速くなった分「野選（打者生存・一塁走者アウト）」の形がこの範囲では出なくなった（1〜60に0件、
        // 2000件走査で42件・最小seed=63）。範囲を広げて選び直す。
        var seen = 0;
        for (ulong seed = 1; seed <= 300; seed++)
        {
            var p = new MatchProgression(DeterminismCards.Team("A"), DeterminismCards.Team("H"), new GameContext(), seed);
            Play(p, ForcedOutcome.Walk);
            Relieve(p);
            Play(p, ForcedOutcome.FieldersChoice);
            var log = p.BuildResult().Log;
            var e = log[log.Count - 1];
            // 本当に封殺されて打者が残った打席だけ（三振で走者が残っただけの打席を除く）。
            if (e.Result != KokoSim.Engine.Match.AtBat.PlateAppearanceResult.InPlayOut || e.OutsThisPa != 1
                || !e.BaseFirstAfter || e.BaseSecondAfter || e.BaseThirdAfter || p.BuildResult().FieldersChoiceCount == 0) continue;
            seen++;
            Play(p, ForcedOutcome.HomeRun);
            Assert.Equal((1, 1), RunsByPitcher(p));
        }
        Assert.True(seen > 0);
    }

    /// <summary>自責点は0以上・失点以下で、得点・失点の合計は動かない。暴投と捕逸の比は別の乱数で分ける。</summary>
    [Theory]
    [InlineData("avg")]
    [InlineData("tactics")]
    [InlineData("modern")]
    public void EarnedRuns_AreBetweenZeroAndRuns(string card)
    {
        foreach (var r in Enumerable.Range(1, 15).Select(s => DeterminismCards.RunShared(card, (ulong)s)))
        {
            Assert.All(r.AwayPitching.Concat(r.HomePitching), x => Assert.InRange(x.EarnedRuns, 0, x.Runs));
            Assert.Equal((r.HomeRuns, r.AwayRuns), (r.AwayPitching.Sum(x => x.Runs), r.HomePitching.Sum(x => x.Runs)));
        }
    }

    /// <summary>
    /// 打席途中の継投の四球（9.16(h)）: 交代したときが打者有利（2-0・2-1・3-0・3-1・3-2）なら、四球の走者は前の投手が負う。
    /// それ以外のカウントなら救援。
    /// </summary>
    [Fact]
    public void WalkAfterAMidAtBatChange_IsChargedByTheCountAtTheChange()
    {
        var seen = new System.Collections.Generic.HashSet<(int, int)>();
        for (ulong seed = 1; seed <= 400; seed++)
        {
            var p = new MatchProgression(DeterminismCards.Team("A"), DeterminismCards.Team("H"), new GameContext { CapturePitches = true }, seed);
            p.AdvancePitch();
            for (ulong i = 0; i < 1 + seed % 5 && p.BuildResult().Log.Count == 0; i++) p.AdvancePitch();
            if (p.BuildResult().Log.Count > 0 || p.CurrentAtBat is not { } ab || ab.Balls + ab.Strikes == 0) continue;
            var (balls, strikes) = (ab.Balls, ab.Strikes);
            Relieve(p);
            p.Advance();
            var log = p.BuildResult().Log;
            if (log.Count != 1 || log[0].Result != KokoSim.Engine.Match.AtBat.PlateAppearanceResult.Walk) continue;
            Play(p, ForcedOutcome.HomeRun);
            var lines = p.BuildResult().HomePitching;
            var starter = lines.Where(x => x.Name == "HP").Sum(x => x.Runs);
            var hitters = balls >= 2 && balls > strikes;
            Assert.True(starter == (hitters ? 1 : 0), $"seed{seed} {balls}-{strikes}: 先発の失点 {starter}");
            seen.Add((balls, strikes));
        }
        Assert.Contains(seen, c => c.Item1 >= 2 && c.Item1 > c.Item2);
        Assert.Contains(seen, c => !(c.Item1 >= 2 && c.Item1 > c.Item2));
    }

    /// <summary>暴投だけの世界と捕逸だけの世界は、試合が1球も違わず、捕逸のほうが自責点が少ない（分ける乱数は本流を進めない）。</summary>
    [Fact]
    public void WildPitchAndPassedBall_DifferOnlyInEarnedRuns()
    {
        int wildEarned = 0, passedEarned = 0;
        for (ulong seed = 1; seed <= 20; seed++)
        {
            GameResult With(double wild, double passed) => GameEngine.Play(DeterminismCards.Team("A"), DeterminismCards.Team("H"), new GameContext
            {
                Baserunning = new BaserunningCoefficients
                {
                    WildPitchProb = wild, PassedBallProb = passed, WildPitchControlSlope = 0, PassedBallCatchingSlope = 0,
                },
            }, new KokoSim.Engine.Core.Xoshiro256Random(seed));
            var (w, b) = (With(0.4, 0), With(0, 0.4));
            Assert.Equal(GameResultDigest.Sha256Of(w), GameResultDigest.Sha256Of(b));
            wildEarned += w.AwayPitching.Concat(w.HomePitching).Sum(x => x.EarnedRuns);
            passedEarned += b.AwayPitching.Concat(b.HomePitching).Sum(x => x.EarnedRuns);
        }
        Assert.True(passedEarned < wildEarned, $"暴投 {wildEarned} / 捕逸 {passedEarned}");
    }

    /// <summary>自分で出た走者の代走が還れば自責点。</summary>
    [Fact]
    public void PinchRunnerForACleanRunner_IsEarned()
    {
        var p = New();
        Play(p, ForcedOutcome.Walk);
        var o = p.SubstitutionOptions(teamIsAway: true);
        Assert.True(p.PinchRun(teamIsAway: true, o.Runners[0].BaseIndex, o.Reserves.First(x => x.Name == "APR")));
        Play(p, ForcedOutcome.HomeRun);
        Assert.Equal((2, 2), Charged(p));
    }

    /// <summary>
    /// 失策も捕逸も置かれた走者も無い試合では、自責点は失点と必ず一致する（盗塁・バント・スクイズ・代走・野選・継投を含む。
    /// 台帳へ渡し忘れた塁の動きがあれば、走者を見失って合わなくなる）。
    /// </summary>
    [Fact]
    public void WithoutErrors_EarnedRunsEqualRuns()
    {
        var noPassedBall = new BaserunningCoefficients { PassedBallProb = 0, PassedBallCatchingSlope = 0 };
        GameResult Standard(ulong seed) => GameEngine.Play(
            DeterminismCards.Team("A") with { Tactics = new StandardTacticsBrain() },
            DeterminismCards.Team("H") with { Tactics = new StandardTacticsBrain() },
            new GameContext { Baserunning = noPassedBall }, new KokoSim.Engine.Core.Xoshiro256Random(seed));
        // 盗塁・重盗・暴投・振り逃げ・スクイズの多い試合。
        GameResult Running(ulong seed)
        {
            var rng = new KokoSim.Engine.Core.Xoshiro256Random(seed);
            Team Make(string name, ulong id) => KokoSim.Engine.Nation.StrengthTeamFactory.Create(50, name, rng.Fork(id)) with
                { Tactics = new AiTacticsBrain(new AiProfile(TacticalSense: 85, TierRank: 6, SchoolStyle.SmallBall)) };
            return GameEngine.Play(Make("A", 1), Make("B", 2), new GameContext
            {
                Baserunning = noPassedBall with
                    { WildPitchProb = 0.2, DropThirdStrikeReachProb = 0.5, DoubleStealThirdBreakProb = 1.0, PickoffBaseProb = 0.05 },
            }, rng.Fork(9));
        }
        int games = 0, steals = 0, bunts = 0, wild = 0, dropped = 0;
        foreach (var r in Enumerable.Range(1, 120).AsParallel().AsOrdered().SelectMany(s => new[] { Standard((ulong)s), Running((ulong)s) }))
        {
            if (r.AwayErrors + r.HomeErrors > 0 || r.InningsPlayed > 9) continue;
            games++;
            steals += r.StealLog.Count(x => x.Success);
            bunts += r.Log.Count(e => e.IsSacBunt);
            wild += r.WildPitchCount;
            dropped += r.DroppedThirdStrikeCount;
            foreach (var p in r.AwayPitching.Concat(r.HomePitching))
                Assert.True(p.Runs == p.EarnedRuns, $"{p.Name}: 失点 {p.Runs} 自責点 {p.EarnedRuns}");
        }
        Assert.True(games >= 10 && steals > 0 && bunts > 0 && wild > 0 && dropped > 0,
            $"試合 {games} 盗塁 {steals} 犠打 {bunts} 暴投 {wild} 振り逃げ {dropped}");
    }

    [Theory]
    [InlineData(KokoSim.Engine.Match.AtBat.PlateAppearanceResult.Single, KokoSim.Engine.Match.Fielding.FieldingErrorKind.Fumble, false, false, EarnedRunEvent.FumbledHit)]
    [InlineData(KokoSim.Engine.Match.AtBat.PlateAppearanceResult.Single, null, false, false, EarnedRunEvent.Hit)]
    [InlineData(KokoSim.Engine.Match.AtBat.PlateAppearanceResult.Strikeout, null, true, true, EarnedRunEvent.PassedBall)]
    [InlineData(KokoSim.Engine.Match.AtBat.PlateAppearanceResult.Strikeout, null, false, true, EarnedRunEvent.Running)]
    [InlineData(KokoSim.Engine.Match.AtBat.PlateAppearanceResult.Strikeout, null, false, false, EarnedRunEvent.Out)]
    [InlineData(KokoSim.Engine.Match.AtBat.PlateAppearanceResult.HitByPitch, null, false, false, EarnedRunEvent.Walk)]
    [InlineData(KokoSim.Engine.Match.AtBat.PlateAppearanceResult.ReachedOnError, null, false, false, EarnedRunEvent.Error)]
    public void EventOf_MapsThePlay(KokoSim.Engine.Match.AtBat.PlateAppearanceResult r,
        KokoSim.Engine.Match.Fielding.FieldingErrorKind? error, bool passedBall, bool dropped, EarnedRunEvent expected)
        => Assert.Equal(expected, GameEngine.EventOf(r, error, passedBall, dropped));
}
