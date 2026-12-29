using System.Linq;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Players;
using KokoSim.Engine.Practice;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;
using KokoSim.Engine.Tests.Match.Game;
using Xunit;

namespace KokoSim.Engine.Tests.Practice;

/// <summary>前回の対戦・今年度の練習試合の勝敗（選手分析の台帳から数える）と、相手の注目選手。</summary>
public sealed class OpponentMeetingsTests
{
    private static GameEventHeader Header(int opponent, bool away, int year = 1, bool official = false, int school = MatchRecordBook.ManagerKey)
        => new() { SchoolId = school, OpponentId = opponent, ManagerIsAway = away, Year = year, IsOfficial = official };

    // 本物の試合の点数と、台帳から数え直した点数が全部一致する（先攻でも後攻でも）
    [Fact]
    public void Runs_MatchTheRealScore()
    {
        var store = new AnalyticsEventStore();
        var games = Enumerable.Range(1, 12).Select(i => AnalyticsObservationTests.Play((ulong)i)).ToList();
        for (var i = 0; i < games.Count; i++) store.Record(games[i], Header(100 + i, away: i % 2 == 0), null);

        var got = OpponentMeetings.Of(store);
        Assert.Equal(games.Count, got.Count);
        for (var i = 0; i < games.Count; i++)
        {
            Assert.Equal(100 + i, got[i].OpponentId);
            Assert.Equal(i % 2 == 0 ? (games[i].AwayRuns, games[i].HomeRuns) : (games[i].HomeRuns, games[i].AwayRuns),
                (got[i].OwnRuns, got[i].OpponentRuns));
        }
        Assert.True(got.Any(m => m.Won) && got.Any(m => m.Lost), "前提: 勝ちと負けの両方がある");
    }

    [Fact]
    public void Latest_And_PracticeOfYear_PickTheRightGames()
    {
        var store = new AnalyticsEventStore();
        void Add(ulong seed, GameEventHeader h) => store.Record(AnalyticsObservationTests.Play(seed), h, null);
        Add(1, Header(5, true, year: 1));
        Add(2, Header(5, false, year: 2, official: true));
        Add(3, Header(6, true, year: 2));
        Add(4, Header(5, true, year: 2, school: 900));   // 転任前の学校で戦った試合
        Add(5, Header(7, false, year: 2));

        var all = OpponentMeetings.Of(store);
        Assert.Equal(new[] { 5, 5, 6, 7 }, all.Select(m => m.OpponentId));
        var latest = OpponentMeetings.LatestByOpponent(all);
        Assert.Equal(3, latest.Count);
        Assert.Equal(2, latest[5].Sequence);
        Assert.True(latest[5].IsOfficial);
        Assert.Equal(new[] { 6, 7 }, OpponentMeetings.PracticeOf(all, 2).Select(m => m.OpponentId));
        Assert.Equal(new[] { 5 }, OpponentMeetings.PracticeOf(all, 1).Select(m => m.OpponentId));
    }

    [Theory]
    [InlineData(25, false)] [InlineData(50, true)] [InlineData(80, false)]
    public void KeyPlayers_AreTheStarter_AndTheBestBatterInTheOrder(double strength, bool dh)
    {
        var c = new TeamStrengthCoefficients();
        for (var seed = 1; seed <= 10; seed++)
        {
            var team = StrengthTeamFactory.Create(strength, "T", new Xoshiro256Random((ulong)seed),
                modernRules: dh ? new ModernRules() : null, calendarYear: 2026);
            var k = OpponentKeyPlayers.Of(team, c);
            Assert.Same(team.StartingPitcher ?? team.BattingOrder[team.PitcherSlot], k.Pitcher);
            Assert.NotSame(k.Pitcher, k.Batter);
            Assert.Contains(k.Batter, team.BattingOrder);
            double V(Player p) => PlayerStrengthProfile.Compute(ScoutedTeamProfile.ToDeveloping(p), c).Batting;
            Assert.Equal(team.BattingOrder.Where(p => !ReferenceEquals(p, k.Pitcher)).Max(V), V(k.Batter), 9);
            Assert.Equal(V(k.Batter), k.BatterStrength, 9);
        }
    }

    // 投手が打線でいちばん打てても、注目選手は投手と別の打者を出す（同じ選手が2行並ばない）
    [Fact]
    public void KeyPlayers_NeverListTheStarterTwice()
    {
        var team = StrengthTeamFactory.Create(50, "T", new Xoshiro256Random(3), modernRules: null, calendarYear: 2026);
        var order = team.BattingOrder.ToList();
        order[team.PitcherSlot] = order[team.PitcherSlot] with { Contact = 99, Power = 99, Discipline = 99 };
        team = team with { BattingOrder = order };
        var k = OpponentKeyPlayers.Of(team, new TeamStrengthCoefficients());
        Assert.Same(order[team.PitcherSlot], k.Pitcher);
        Assert.NotSame(k.Pitcher, k.Batter);
        Assert.True(k.BatterStrength < 99);
    }

    [Theory]
    [InlineData(-1, "")] [InlineData(0, "優勝")] [InlineData(1, "準優勝")] [InlineData(3, "ベスト4")] [InlineData(4, "ベスト8")]
    [InlineData(15, "ベスト16")] [InlineData(31, "ベスト32")] [InlineData(63, "ベスト64")] [InlineData(64, "")]
    public void PlacementLabel(int index, string expected) => Assert.Equal(expected, KnockoutPlacement.LabelOf(index));
}
