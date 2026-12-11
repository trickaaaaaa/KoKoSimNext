using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>
/// 試合開始前の画面（オーダー交換）が覗く次戦の文脈（issue #2279）。
/// <see cref="ITournamentRunner.PeekNextMatchContext"/> が、後で自校の試合の resolver に渡る文脈
/// （残りの回戦数・試合日・球数の台帳・温存の塩）と同じものを返すことを固定する＝画面の相手の先発と
/// 実際の先発がエース温存の判断で食い違わない。
/// </summary>
public sealed class PeekNextMatchContextTests
{
    private static readonly NationCoefficients Coeff = new();
    private static readonly TournamentSchedule Schedule = new();

    private static School Sch(int id, double strength) => new() { Id = id, Name = $"校{id}", PrefectureId = 0, Strength = strength };

    private static List<School> Field(int others)
    {
        var list = new List<School> { Sch(1, 60) };
        for (var i = 0; i < others; i++) list.Add(Sch(100 + i, 50 + i % 7));
        return list;
    }

    private static GameResult Score(string away, string home, int awayRuns, int homeRuns) => new()
    {
        AwayName = away, HomeName = home, AwayRuns = awayRuns, HomeRuns = homeRuns, AwayHits = 6, HomeHits = 4,
        InningsPlayed = 9, TotalPitches = 0, PitcherChanges = 0,
    };

    /// <summary>渡された文脈を控え、自校を先攻にして固定スコアで返す。<see cref="LoseAtRounds"/> の回戦だけ負ける。</summary>
    private sealed class CapturingResolver : IPlayerMatchResolver
    {
        public TournamentMatchContext? Captured;
        public School? CapturedManager;
        public int? LoseAtRounds;

        public PlayerMatchDetail Resolve(School manager, School opponent, IRandomSource rng, bool mercyRuleEnabled,
            TournamentMatchContext? context = null)
        {
            Captured = context;
            CapturedManager = manager;
            var lose = context is not null && context.RoundsRemaining == LoseAtRounds;
            return new(Score(manager.Name, opponent.Name, lose ? 1 : 5, lose ? 5 : 1), ManagerIsAway: true);
        }

        public PlayerMatchLive BeginLive(School manager, School opponent, IRandomSource rng, bool mercyRuleEnabled,
            TournamentMatchContext? context = null) => throw new System.NotSupportedException();
    }

    private sealed class FixedScoreBackgroundResolver : IBackgroundMatchResolver
    {
        public GameResult Resolve(School away, School home, IRandomSource rng, TournamentMatchContext? context = null)
            => Score(away.Name, home.Name, 3, 1);
    }

    private static void AssertPeekMatchesEveryMatch(ITournamentRunner r, CapturingResolver resolver)
    {
        var played = 0;
        while (!r.Finished)
        {
            var peeked = r.PeekNextMatchContext();
            Assert.NotNull(peeked);
            Assert.Equal(peeked, r.PeekNextMatchContext());   // 何度覗いても同じ（本流を進めない）
            r.PlayNextPlayerMatch();
            Assert.Equal(peeked!.Context, resolver.Captured);
            Assert.Same(peeked.Context.Ledger, resolver.Captured!.Ledger);
            Assert.Same(peeked.Manager, resolver.CapturedManager);   // 温存の判断に使う自校（ティア）も同じもの
            played++;
        }
        Assert.True(played >= 2);
        Assert.Null(r.PeekNextMatchContext());
    }

    [Fact]
    public void TournamentRunner_PeekedContextIsWhatEveryPlayerMatchUses()
    {
        var resolver = new CapturingResolver();
        var r = new TournamentRunner(Field(15), Sch(1, 60), Coeff,
            new Xoshiro256Random(42), Schedule, "テスト大会", resolver, new FixedScoreBackgroundResolver());
        AssertPeekMatchesEveryMatch(r, resolver);
    }

    [Fact]
    public void TournamentRunner_ThirdPlaceMatch_PeekedContextIsWhatItUses()
    {
        var resolver = new CapturingResolver { LoseAtRounds = 2 };   // 準決勝で負けて3位決定戦へ
        var r = new TournamentRunner(Field(15), Sch(1, 60), Coeff,
            new Xoshiro256Random(7), Schedule, "テスト大会", resolver, new FixedScoreBackgroundResolver(),
            thirdPlaceMatch: true);
        AssertPeekMatchesEveryMatch(r, resolver);
        Assert.Contains(r.BuildBracketView().Matches, m => m.IsThirdPlace && m.ManagerInvolved);
    }

    [Fact]
    public void BlockLeagueRunner_PeekedContextIsWhatEveryPlayerMatchUses()
    {
        var resolver = new CapturingResolver();
        var schools = Field(5);
        var blocks = new List<IReadOnlyList<School>> { schools };
        var r = new BlockLeagueRunner(blocks, schools[0], 2, Coeff,
            new Xoshiro256Random(11), Schedule, "地区予選", resolver, new FixedScoreBackgroundResolver());
        AssertPeekMatchesEveryMatch(r, resolver);
    }

    // 画面を開いたかどうかで大会が変わらない（覗くのは Fork と読み取りだけ）。
    [Fact]
    public void Peeking_DoesNotChangeTheTournament()
    {
        string Run(bool peek)
        {
            var r = new TournamentRunner(Field(15), Sch(1, 60), Coeff,
                new Xoshiro256Random(99), Schedule, "テスト大会", new CapturingResolver(), new FixedScoreBackgroundResolver());
            while (!r.Finished)
            {
                if (peek) r.PeekNextMatchContext();
                r.PlayNextPlayerMatch();
            }
            return string.Join("|", r.BuildBracketView().Matches.Select(m => $"{m.WinnerId}-{m.LoserId}:{m.WinnerScore}-{m.LoserScore}"));
        }
        Assert.Equal(Run(peek: false), Run(peek: true));
    }
}
