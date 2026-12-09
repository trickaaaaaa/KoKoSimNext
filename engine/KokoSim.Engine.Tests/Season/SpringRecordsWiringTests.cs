using System.Collections.Generic;
using KokoSim.Engine.Career.Draft;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// 春季大会⑥（issue #1817）: 春の試合が公式戦の成績・記録室・注目度・通算戦績・歴代大会結果へ入る。
/// 春だけの成績集計は作らない（Q66）＝既存の汎用経路に乗ることを確かめる。
/// </summary>
public sealed class SpringRecordsWiringTests
{
    private const int PlayerId = 5;
    private const int ManagerId = 999;

    private static GameResult Game() => new()
    {
        AwayName = "相手", HomeName = "自校", AwayRuns = 1, HomeRuns = 6,
        InningsPlayed = 9, TotalPitches = 0, PitcherChanges = 0,
        HomeBatting = new[]
        {
            new BattingLine(4, FieldPosition.CenterField, "自校の4番", 4, 4, 3, 1, 0, 1, 2, 0, 0, SourceId: PlayerId),
        },
        AwayBatting = new[]
        {
            new BattingLine(4, FieldPosition.LeftField, "相手の4番", 4, 4, 0, 0, 0, 0, 0, 0, 2, SourceId: 77),
        },
        HomePitching = new[] { new PitchingLine("自校投", 27, 0, 0, 0, 0, 0, 0, SourceId: 1) },
        AwayPitching = new[] { new PitchingLine("相手投", 24, 0, 0, 0, 0, 0, 0, SourceId: 1) },
    };

    private static PlayerStatStore StoreAfterSpring(TournamentKind kind, int games)
    {
        var s = new PlayerStatStore();
        s.StartTournament(kind, yearIndex: 2);
        for (var i = 0; i < games; i++) s.FoldGame(Game(), managerIsAway: false);
        return s;
    }

    [Theory]
    [InlineData(TournamentKind.Spring)]
    [InlineData(TournamentKind.SpringRegional)]
    public void SpringGame_FoldsIntoOfficialCareerAndCurrentTournament_ButNotTheAutumn(TournamentKind kind)
    {
        var s = StoreAfterSpring(kind, games: 1);

        Assert.Equal(3, s.Official.Get(PlayerId)!.Batting.Hits);
        Assert.Equal(3, s.Career.Get(PlayerId)!.Batting.Hits);
        Assert.Equal(3, s.CurrentTournament.Get(PlayerId)!.Batting.Hits);
        Assert.Null(s.AutumnSeason.Get(PlayerId));
    }

    [Fact]
    public void SpringGames_AddToTheOfficialTotalAlongsideSummer()
    {
        var s = new PlayerStatStore();
        s.StartTournament(TournamentKind.Spring, yearIndex: 2);
        s.FoldGame(Game(), managerIsAway: false);
        s.StartTournament(TournamentKind.Summer, yearIndex: 2);
        s.FoldGame(Game(), managerIsAway: false);

        Assert.Equal(6, s.Official.Get(PlayerId)!.Batting.Hits);
        Assert.Equal(3, s.CurrentTournament.Get(PlayerId)!.Batting.Hits);
    }

    [Fact]
    public void SpringGame_IsInTheRecordRoomCareerCandidates()
    {
        var s = StoreAfterSpring(TournamentKind.Spring, games: 1);

        var top = RecordRoom.Top(RecordRoom.CareerCandidates(s.Official), RecordCategory.Hits, 3);

        var entry = Assert.Single(top);
        Assert.Equal(PlayerId, entry.PlayerId);
        Assert.Equal(3.0, entry.Value);
    }

    [Fact]
    public void SpringStats_MoveTheDraftNotability()
    {
        var c = new DraftCoefficients();
        var p = new DevelopingPlayer { Id = PlayerId, Name = "4番", Grade = 3 };

        var without = NotabilityModel.PerformanceScore(p, null, c);
        var s = StoreAfterSpring(TournamentKind.Spring, games: 30);
        var with = NotabilityModel.PerformanceScore(p, s.Official.Get(PlayerId), c);

        Assert.Equal(50.0, without, 6);
        Assert.True(with > without, $"春の好成績が注目度の実績に入る（{with:F1} > {without:F1}）");
    }

    private static BracketMatch M(string roundName, int roundsRemaining, int winnerId, int loserId, bool managerInvolved)
        => new(roundName, roundsRemaining, "勝", "負", winnerId, loserId, 5, 2, managerInvolved);

    private static List<BracketMatch> SpringBracketLostInSemifinal() => new()
    {
        M("2回戦", 3, ManagerId, 11, true),
        M("準決勝", 2, 12, ManagerId, true),
        M("決勝", 1, 12, 13, false),
    };

    [Theory]
    [InlineData(TournamentKind.Spring)]
    [InlineData(TournamentKind.SpringRegional)]
    public void SpringTournament_CountsOfficialWinsOnly_NotAppearancesOrKoshien(TournamentKind kind)
    {
        var book = new SchoolRecordBook();

        var champion = book.FoldTournament(SpringBracketLostInSemifinal(), kind, calendarYear: 2027);

        Assert.Equal(12, champion!.Value.Id);
        var manager = book.For(ManagerId);
        Assert.Equal(1, manager.OfficialWins);
        Assert.Equal(1, manager.OfficialLosses);
        Assert.Equal(0, manager.TotalAppearances);
        Assert.Equal(0, manager.KoshienWins);
        Assert.Equal(BestResult.None, manager.BestResult);
        Assert.Equal(0, book.For(12).TotalAppearances);
    }

    [Theory]
    [InlineData(TournamentKind.Spring)]
    [InlineData(TournamentKind.SpringRegional)]
    public void SpringTournament_GetsItsOwnRowInTheHistory(TournamentKind kind)
    {
        var history = new TournamentHistory();

        var e = history.Fold(SpringBracketLostInSemifinal(), kind, year: 2, ManagerId, new TournamentChampion(12, "勝"));

        Assert.Equal(kind, e.Kind);
        Assert.Equal("準決勝", e.ReachedRoundName);
        Assert.False(e.ManagerIsChampion);
        Assert.Single(history.Entries);
    }
}
