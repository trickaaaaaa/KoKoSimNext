using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Replay;
using KokoSim.Engine.Tests.Match.Game;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>
/// 他校同士の試合（裏試合）のコールドゲーム（issue #3433・設計書05 §1.3）。自校の試合と同じ判定（<see cref="TournamentMercyRule"/>）で、
/// 決勝と甲子園・センバツの本大会だけ9回まで戦う。先読み・リーグ戦・成績の打ち直しも同じ規則になる。
/// </summary>
public sealed class BackgroundMercyRuleTests
{
    private static readonly NationCoefficients Coeff = new();
    private static readonly TournamentSchedule Schedule = new();

    /// <summary>強さの差が大きい出場校（コールドが必ず何試合も出る）。</summary>
    private static List<School> Field(int count) => Enumerable.Range(0, count).Select(i => new School
    {
        Id = 7000 + i, Name = $"差{i}", PrefectureId = 13, Strength = 25 + i * 37 % 60, Fame = 40,
    }).ToList();

    private static BackgroundMatchResolver FullSim(IMatchReplayCollector? replays = null)
        => new(new NationRosters(new AiRosterDeps()), new GameContext(), yearIndex: 1, replays: replays);

    /// <summary>渡された条件を控えて、中身はそのまま解く。</summary>
    private sealed class Recorder : IBackgroundMatchResolver
    {
        private readonly IBackgroundMatchResolver _inner = FullSim();
        public readonly List<(TournamentMatchContext Context, GameResult Result)> Games = new();

        public GameResult Resolve(School away, School home, IRandomSource rng, TournamentMatchContext? context = null)
        {
            var g = _inner.Resolve(away, home, rng, context);
            lock (Games) Games.Add((context!, g));
            return g;
        }
    }

    /// <summary>自校の試合に渡ったコールドの有無を控える（自校が必ず勝つ＝決勝まで進む）。</summary>
    private sealed class PlayerRecorder : IPlayerMatchResolver
    {
        public readonly List<(int RoundsRemaining, bool Mercy)> Calls = new();

        public PlayerMatchDetail Resolve(School manager, School opponent, IRandomSource rng, bool mercyRuleEnabled, TournamentMatchContext? context = null)
        {
            Assert.Equal(mercyRuleEnabled, context!.MercyRule);   // 自校の試合の条件にも同じ値が載る
            Calls.Add((context.RoundsRemaining, mercyRuleEnabled));
            return new PlayerMatchDetail(new GameResult
            {
                AwayName = manager.Name, HomeName = opponent.Name, AwayRuns = 3, HomeRuns = 1, InningsPlayed = 9, TotalPitches = 100, PitcherChanges = 0,
            }, ManagerIsAway: true);
        }

        public PlayerMatchLive BeginLive(School manager, School opponent, IRandomSource rng, bool mercyRuleEnabled, TournamentMatchContext? context = null)
            => throw new NotSupportedException();
    }

    /// <summary>コールドが成立した回（その回の表裏が終わった時点の点差）。成立しなければ null。</summary>
    private static int? MercyInning(GameResult g)
    {
        var (away, home) = (0, 0);
        for (var inning = 1; inning <= g.AwayLineScore.Count && inning < 9; inning++)
        {
            away += g.AwayLineScore[inning - 1];
            if (inning <= g.HomeLineScore.Count) home += g.HomeLineScore[inning - 1];
            var diff = Math.Abs(away - home);
            if (inning >= 5 && diff >= 10 || inning >= 7 && diff >= 7) return inning;
        }
        return null;
    }

    [Theory]
    [InlineData(1, false, false, false)]   // 地方大会の決勝
    [InlineData(2, false, false, true)]
    [InlineData(7, false, false, true)]
    [InlineData(1, true, false, false)]    // 甲子園・センバツ
    [InlineData(5, true, false, false)]
    [InlineData(1, false, true, true)]     // 出場校決定戦（決勝ではない）
    public void Rule_IsOffOnlyForFinalsAndNationalTournaments(int roundsRemaining, bool national, bool playoff, bool expected)
        => Assert.Equal(expected, TournamentMercyRule.AppliesTo(roundsRemaining, national, playoff));

    [Fact]
    public void PrefecturalTournament_EndsLopsidedGamesEarly_ExceptTheFinal()
    {
        var recorder = new Recorder();
        var runner = TournamentRunner.Spectated(Field(48), Coeff, new Xoshiro256Random(3), Schedule, "県大会",
            recorder, thirdPlaceMatch: true);
        runner.DrainBracketResolution();

        var called = 0;
        foreach (var (context, g) in recorder.Games)
        {
            Assert.Equal(context.RoundsRemaining != 1, context.MercyRule);
            var inning = MercyInning(g);
            if (!context.MercyRule) { Assert.False(g.MercyEnded); continue; }
            Assert.Equal(inning is not null, g.MercyEnded);
            if (inning is { } i) { Assert.Equal(i, g.InningsPlayed); called++; }
        }
        Assert.True(called >= 8, $"コールドが {called} 試合しか無い（確かめられていない）");

        // 組み合わせ表にも同じ印が付く（画面の「コ」）
        var matches = runner.BuildBracketView().Matches;
        Assert.Equal(recorder.Games.Count(x => x.Result.MercyEnded), matches.Count(m => m.MercyEnded));
        Assert.DoesNotContain(matches, m => m.RoundsRemaining == 1 && m.MercyEnded);
        Assert.Contains(runner.BuildBracketView().Rounds.SelectMany(r => r.Cards), c => c.MercyEnded);
    }

    [Fact]
    public void FinalsAndNationalTournaments_PlayAllNineInnings_EvenWhenLopsided()
    {
        // 力の差が極端な2校だけの大会＝決勝。甲子園は1回戦から
        var final = new Recorder();
        for (var seed = 1UL; seed <= 12; seed++)
            TournamentRunner.Spectated(new[] { Strong(1), Weak(2) }, Coeff, new Xoshiro256Random(seed), Schedule, "決勝", final).DrainBracketResolution();
        Assert.Contains(final.Games, x => MercyInning(x.Result) is not null);   // 前提: コールドの点差は付いている
        Assert.All(final.Games, x => { Assert.False(x.Result.MercyEnded); Assert.True(x.Result.InningsPlayed >= 9); });

        var koshien = new Recorder();
        TournamentRunner.Spectated(Field(32), Coeff, new Xoshiro256Random(5), Schedule, "甲子園", koshien, isNationalTournament: true).DrainBracketResolution();
        Assert.Contains(koshien.Games, x => MercyInning(x.Result) is not null);
        Assert.All(koshien.Games, x => { Assert.False(x.Result.MercyEnded); Assert.True(x.Result.InningsPlayed >= 9); });
    }

    private static School Strong(int id) => new() { Id = id, Name = "強", PrefectureId = 13, Strength = 92 };
    private static School Weak(int id) => new() { Id = id, Name = "弱", PrefectureId = 13, Strength = 20 };

    /// <summary>同じ大会の同じラウンドなら、自校の試合と裏試合のコールドの有無が一致する。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OwnGamesAndBackgroundGames_FollowTheSameRule(bool national)
    {
        var field = Field(32);
        var player = new PlayerRecorder();
        var background = new Recorder();
        var runner = new TournamentRunner(field, field[0], Coeff, new Xoshiro256Random(9), Schedule, "大会", player, background, isNationalTournament: national);
        while (!runner.Finished) runner.PlayNextPlayerMatch();

        Assert.Equal(5, player.Calls.Count);   // 自校が決勝まで戦った
        var own = player.Calls.ToDictionary(c => c.RoundsRemaining, c => c.Mercy);
        Assert.NotEmpty(background.Games);
        foreach (var (context, _) in background.Games) Assert.Equal(own[context.RoundsRemaining], context.MercyRule);
        Assert.Equal(!national, own[2]);
        Assert.False(own[1]);
    }

    /// <summary>先読みが温めた結果を本解決がそのまま使う＝先読みもコールドありで解いている（条件が違えば解き直しが起きる）。</summary>
    [Fact]
    public void Lookahead_WarmsTheSameGames()
    {
        var memo = new MemoizingBackgroundResolver(FullSim());
        var field = Field(32);
        var runner = new TournamentRunner(field, field[0], Coeff, new Xoshiro256Random(21), Schedule, "先読み", new PlayerRecorder(), memo);
        var lookahead = runner.CreateLookahead();
        Assert.NotNull(lookahead);
        lookahead!.RunToEnd();
        var warmed = memo.ComputedCount;
        Assert.True(warmed >= lookahead.PlannedCards);   // 引き分け再試合のぶん多くなりうる

        while (!runner.Finished) runner.PlayNextPlayerMatch();   // 自校は決勝まで勝つ＝裏カードは全部、先読みした山の中

        Assert.Equal(warmed, memo.ComputedCount);
        Assert.Contains(runner.BuildBracketView().Matches, m => m.MercyEnded && !m.ManagerInvolved);
    }

    [Fact]
    public void Memo_DoesNotMixGamesWithAndWithoutTheRule()
    {
        var memo = new MemoizingBackgroundResolver(FullSim());
        var ledger = new TournamentPitchLedger();
        GameResult Play(bool mercy) => memo.Resolve(Strong(1), Weak(2), new Xoshiro256Random(4),
            new TournamentMatchContext(3, 1, ledger, MercyRule: mercy));
        var with = Play(true);
        var without = Play(false);
        Assert.True(with.MercyEnded, "前提: コールドになる組み合わせ");
        Assert.False(without.MercyEnded);
        Assert.Equal(2, memo.ComputedCount);
        Assert.Same(with, Play(true));
    }

    [Fact]
    public void LeagueGames_AlsoEndEarly()
    {
        var field = Field(12);
        var blocks = Enumerable.Range(0, 3).Select(b => (IReadOnlyList<School>)field.Where((_, i) => i % 3 == b).ToList()).ToList();
        var recorder = new Recorder();
        var league = BlockLeagueRunner.Spectated(blocks, 2, Coeff, new Xoshiro256Random(2), Schedule, "地区予選", recorder);
        league.DrainBracketResolution();
        Assert.NotEmpty(recorder.Games);
        Assert.All(recorder.Games, x => { Assert.True(x.Context.MercyRule); Assert.Equal(MercyInning(x.Result) is not null, x.Result.MercyEnded); });
        Assert.Contains(recorder.Games, x => x.Result.MercyEnded);
    }

    /// <summary>代表校の成績の打ち直しも、決勝だけ9回まで（本大会と同じ）。</summary>
    [Fact]
    public void QualifierReplay_UsesTheSameRule()
    {
        var schools = new[] { Strong(1), Weak(2), Weak(3), Weak(4) }.ToDictionary(s => s.Id);
        var recorder = new Recorder();
        QualifierStatsSim.ReplayPath(1, new[] { new ChampionMatchup(2, 3), new ChampionMatchup(3, 2), new ChampionMatchup(4, 1) },
            id => schools[id], recorder, (_, _, _) => { }, Schedule, totalRounds: 3, yearIndex: 1, new Xoshiro256Random(8));
        Assert.Equal(new[] { true, true, false }, recorder.Games.Select(x => x.Context.MercyRule));
        Assert.Contains(recorder.Games, x => x.Result.MercyEnded);
        Assert.False(recorder.Games[2].Result.MercyEnded);
    }

    private sealed class Collector : IMatchReplayCollector
    {
        public readonly List<MatchReplayRecord> Records = new();
        public NotableReason Evaluate(School away, School home) => NotableReason.Koshien;
        public void Collect(MatchReplayRecord record) => Records.Add(record);
    }

    /// <summary>コールドで終わった裏試合も、再生データから1ビットも違わずに解き直せる。</summary>
    [Fact]
    public void CalledGame_ReplaysToTheSameGame()
    {
        var collector = new Collector();
        var original = FullSim(collector).Resolve(Strong(1), Weak(2), new Xoshiro256Random(4),
            new TournamentMatchContext(3, 1, new TournamentPitchLedger(), MercyRule: true));
        Assert.True(original.MercyEnded);
        var replayed = MatchReplayer.Replay(Assert.Single(collector.Records));
        Assert.Equal(GameResultDigest.Sha256Of(original), GameResultDigest.Sha256Of(replayed!));
    }
}
