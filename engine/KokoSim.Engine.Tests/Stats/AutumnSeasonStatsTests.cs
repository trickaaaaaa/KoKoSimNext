using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;
using KokoSim.Engine.Tests.Saves;
using Xunit;

namespace KokoSim.Engine.Tests.Stats;

/// <summary>
/// 「この秋の成績」（秋の地区予選〜県大会〜地区大会〜神宮大会の通算・issue #1849）。
/// 今大会（大会ごとに0へ戻る）とは別の帳簿で、区切りは <see cref="AutumnStatsScope"/> 1か所が決める。
/// </summary>
public sealed class AutumnSeasonStatsTests
{
    private const int ManagerSchoolId = -1;
    private const int OpponentSchoolId = 100;
    private const int PlayerId = 5;
    private const int Year = 3;

    private static GameResult Game(int hits) => new()
    {
        AwayName = "相手", HomeName = "自校", AwayRuns = 2, HomeRuns = 5,
        InningsPlayed = 9, TotalPitches = 0, PitcherChanges = 0,
        HomeBatting = new[]
        {
            new BattingLine(5, FieldPosition.CenterField, "自校の5番", 4, 4, hits, 0, 0, 0, 0, 0, 0, SourceId: PlayerId),
        },
        AwayBatting = new[]
        {
            new BattingLine(5, FieldPosition.LeftField, "相手の5番", 4, 4, hits, 0, 0, 0, 0, 0, 0, SourceId: PlayerId),
        },
        HomePitching = new[] { new PitchingLine("自校投", 27, 0, 0, 0, 0, 0, 0, SourceId: 1) },
        AwayPitching = new[] { new PitchingLine("相手投", 24, 0, 0, 0, 0, 0, 0, SourceId: 1) },
    };

    private static int AutumnHits(PlayerStatStore s) => s.AutumnSeason.Get(PlayerId)?.Batting.Hits ?? 0;

    [Theory]
    [InlineData(TournamentKind.AutumnDistrict, true)]
    [InlineData(TournamentKind.Autumn, true)]
    [InlineData(TournamentKind.Regional, true)]
    [InlineData(TournamentKind.Jingu, true)]
    [InlineData(TournamentKind.Summer, false)]
    [InlineData(TournamentKind.SummerKoshien, false)]
    [InlineData(TournamentKind.SenbatsuKoshien, false)]
    [InlineData(TournamentKind.Spring, false)]
    [InlineData(TournamentKind.SpringRegional, false)]
    public void IsAutumn_OnlyAutumnTournaments(TournamentKind kind, bool expected)
        => Assert.Equal(expected, AutumnStatsScope.IsAutumn(kind));

    private static int RegionalHits(PlayerStatStore s) => s.RegionalQualifier.Get(PlayerId)?.Batting.Hits ?? 0;

    /// <summary>
    /// 自校が地区大会に出ない年は、去年の地区大会成績を引きずらない（#3002-9）。秋以外の大会の開幕では捨てない（センバツの展望まで持ち越す）。
    /// 21世紀枠で選ばれた年は、空の地区大会成績へ今年の秋の成績を写す。地区大会に出た年（空でない）は触らない。
    /// </summary>
    [Fact]
    public void RegionalQualifier_DoesNotCarryLastYear_AndFillsFromAutumnWhenEmpty()
    {
        var s = new PlayerStatStore();
        s.StartTournament(TournamentKind.Regional, 2);
        s.FoldGame(Game(hits: 3), managerIsAway: false);
        s.SnapshotRegionalQualifier();
        Assert.Equal(3, RegionalHits(s));

        // 秋以外の大会（センバツ・春・夏）の開幕では残る。
        s.StartTournament(TournamentKind.SenbatsuKoshien, 2);
        Assert.Equal(3, RegionalHits(s));
        s.StartTournament(TournamentKind.Summer, 3);
        Assert.Equal(3, RegionalHits(s));

        // 次の秋の始まりで去年の分は消える。
        s.StartTournament(TournamentKind.AutumnDistrict, 3);
        Assert.Equal(0, RegionalHits(s));
        s.FoldGame(Game(hits: 2), managerIsAway: false);   // 県大会で敗退（地区大会には出ない）
        s.StartTournament(TournamentKind.Autumn, 3);       // 同じ秋の続きでは捨てない
        Assert.Equal(2, s.AutumnSeason.Get(PlayerId)?.Batting.Hits ?? 0);

        Assert.True(s.FillRegionalQualifierFromAutumnIfEmpty());
        Assert.Equal(2, RegionalHits(s));
        // 空でなければ（地区大会に出た年）上書きしない。
        Assert.False(s.FillRegionalQualifierFromAutumnIfEmpty());
        Assert.Equal(2, RegionalHits(s));
    }

    /// <summary>21世紀枠の写しは、セーブ→ロードをはさんでも同じ（空の地区大会成績・秋の成績の両方が往復する）（#3002-9）。</summary>
    [Fact]
    public void RegionalQualifierFill_SurvivesSaveLoad()
    {
        var s = new PlayerStatStore();
        s.StartTournament(TournamentKind.AutumnDistrict, 3);
        s.FoldGame(Game(hits: 2), managerIsAway: false);
        Assert.Equal(0, RegionalHits(s));

        var loaded = new PlayerStatStore();
        KokoSim.Engine.Saves.StatsSaves.RestoreInto(loaded, KokoSim.Engine.Saves.StatsSaves.StoreToJson(s));
        Assert.Equal(0, RegionalHits(loaded));
        Assert.True(loaded.FillRegionalQualifierFromAutumnIfEmpty());
        Assert.Equal(2, RegionalHits(loaded));

        var again = new PlayerStatStore();
        KokoSim.Engine.Saves.StatsSaves.RestoreInto(again, KokoSim.Engine.Saves.StatsSaves.StoreToJson(loaded));
        Assert.Equal(2, RegionalHits(again));
        Assert.False(again.FillRegionalQualifierFromAutumnIfEmpty());
    }

    [Fact]
    public void ClearsOnStart_FirstAutumnTournament_ClearsAndLaterOnesKeep()
    {
        // 帳簿が空（年度0）→最初の秋の大会＝0へ戻す。同じ年度の秋の大会が続くあいだは消さない。
        Assert.True(AutumnStatsScope.ClearsOnStart(TournamentKind.AutumnDistrict, activeYearIndex: 0, yearIndex: Year));
        Assert.False(AutumnStatsScope.ClearsOnStart(TournamentKind.Autumn, activeYearIndex: Year, yearIndex: Year));
        Assert.False(AutumnStatsScope.ClearsOnStart(TournamentKind.Regional, activeYearIndex: Year, yearIndex: Year));
        Assert.False(AutumnStatsScope.ClearsOnStart(TournamentKind.Jingu, activeYearIndex: Year, yearIndex: Year));
        // 次の年の秋・夏や春の大会は常に0へ戻す。
        Assert.True(AutumnStatsScope.ClearsOnStart(TournamentKind.Autumn, activeYearIndex: Year, yearIndex: Year + 1));
        Assert.True(AutumnStatsScope.ClearsOnStart(TournamentKind.Summer, activeYearIndex: Year, yearIndex: Year));
        Assert.True(AutumnStatsScope.ClearsOnStart(TournamentKind.SpringRegional, activeYearIndex: Year, yearIndex: Year));
    }

    [Fact]
    public void Manager_AccumulatesAcrossAutumnTournaments_WhileCurrentTournamentResets()
    {
        var s = new PlayerStatStore();
        s.StartTournament(TournamentKind.AutumnDistrict, Year);
        s.FoldGame(Game(hits: 1), managerIsAway: false);
        s.StartTournament(TournamentKind.Autumn, Year);
        s.FoldGame(Game(hits: 2), managerIsAway: false);
        s.StartTournament(TournamentKind.Regional, Year);
        s.FoldGame(Game(hits: 3), managerIsAway: false);
        s.StartTournament(TournamentKind.Jingu, Year);
        s.FoldGame(Game(hits: 4), managerIsAway: false);

        Assert.Equal(1 + 2 + 3 + 4, AutumnHits(s));
        Assert.Equal(4, s.CurrentTournament.Get(PlayerId)!.Batting.Hits);   // 今大会は大会ごとに0へ戻る（アーカイブの意味は不変）
    }

    [Fact]
    public void Manager_PracticeMatch_IsNotCounted()
    {
        var s = new PlayerStatStore();
        s.StartTournament(TournamentKind.Autumn, Year);
        s.FoldGame(Game(hits: 2), managerIsAway: false, isOfficial: false);
        Assert.Equal(0, AutumnHits(s));
    }

    [Theory]
    [InlineData(TournamentKind.Summer)]
    [InlineData(TournamentKind.SummerKoshien)]
    [InlineData(TournamentKind.Spring)]
    [InlineData(TournamentKind.SenbatsuKoshien)]
    public void Manager_NonAutumnTournamentStart_ZeroesTheAutumn(TournamentKind kind)
    {
        var s = new PlayerStatStore();
        s.StartTournament(TournamentKind.Jingu, Year);
        s.FoldGame(Game(hits: 2), managerIsAway: false);
        Assert.Equal(2, AutumnHits(s));

        s.StartTournament(kind, Year + 1);
        Assert.Equal(0, AutumnHits(s));
        s.FoldGame(Game(hits: 3), managerIsAway: false);   // 夏・春の試合は「この秋」へ積まない
        Assert.Equal(0, AutumnHits(s));
        Assert.Equal(0, s.AutumnSeasonYear);
    }

    [Fact]
    public void Manager_NextYearsFirstAutumnTournament_StartsFromZero()
    {
        var s = new PlayerStatStore();
        s.StartTournament(TournamentKind.Autumn, Year);
        s.FoldGame(Game(hits: 2), managerIsAway: false);

        s.StartTournament(TournamentKind.Autumn, Year + 1);
        Assert.Equal(0, AutumnHits(s));
    }

    [Fact]
    public void Nation_AccumulatesAcrossAutumnTournaments_AndStopsOutsideAutumn()
    {
        var nation = new NationTournamentStats();
        var lookup = new SchoolStatsLookup(ManagerSchoolId, new PlayerStatStore(), nation);

        nation.StartTournament(TournamentKind.Autumn, Year);
        nation.FoldSchool(OpponentSchoolId, Game(1), schoolIsAway: true);
        nation.StartTournament(TournamentKind.Regional, Year);
        nation.FoldSchool(OpponentSchoolId, Game(2), schoolIsAway: true);

        Assert.Equal(3, lookup.AutumnSeasonBook(OpponentSchoolId)!.Get(PlayerId)!.Batting.Hits);
        Assert.Equal(2, lookup.CurrentTournament(OpponentSchoolId, PlayerId)!.Batting.Hits);

        nation.StartTournament(TournamentKind.Summer, Year + 1);
        Assert.Null(lookup.AutumnSeasonBook(OpponentSchoolId));
        nation.FoldSchool(OpponentSchoolId, Game(5), schoolIsAway: true);
        Assert.Null(lookup.AutumnSeasonBook(OpponentSchoolId));
        Assert.Equal(0, nation.AutumnSeasonYear);
    }

    [Fact]
    public void Nation_PracticeMatch_FoldsOnlyIntoCareer()
    {
        var nation = new NationTournamentStats();
        var lookup = new SchoolStatsLookup(ManagerSchoolId, new PlayerStatStore(), nation);

        nation.StartTournament(TournamentKind.Autumn, Year);
        nation.FoldSchool(OpponentSchoolId, Game(1), schoolIsAway: true);
        nation.FoldSchool(OpponentSchoolId, Game(4), schoolIsAway: true, isOfficial: false);

        Assert.Equal(1, lookup.AutumnSeasonBook(OpponentSchoolId)!.Get(PlayerId)!.Batting.Hits);
        Assert.Equal(1, lookup.CurrentTournament(OpponentSchoolId, PlayerId)!.Batting.Hits);
        // 通算には練習試合の分も積まれる（1+4）
        Assert.Equal(5, nation.CareerForSchool(OpponentSchoolId)!.Get(PlayerId)!.Batting.Hits);
    }

    [Fact]
    public void Nation_AddsTheOtherPrefecturesQualifierPath()
    {
        var nation = new NationTournamentStats();
        nation.BeginAutumnQualifier(Year);
        nation.FoldAutumnQualifier(OpponentSchoolId, Game(4), schoolIsAway: true);   // 県大会の道のり（打ち直し）
        nation.StartTournament(TournamentKind.Regional, Year);
        nation.FoldSchool(OpponentSchoolId, Game(2), schoolIsAway: true);            // 地区大会

        Assert.Equal(6, nation.AutumnSeasonForSchool(OpponentSchoolId)!.Get(PlayerId)!.Batting.Hits);
        // 呼んだ時点の複写＝返した帳簿へ足しても本体は変わらない。
        Assert.Equal(6, nation.AutumnSeasonForSchool(OpponentSchoolId)!.Get(PlayerId)!.Batting.Hits);
    }

    [Fact]
    public void Nation_DoesNotAddQualifierPathFromAnotherYear()
    {
        var nation = new NationTournamentStats();
        nation.BeginAutumnQualifier(Year);
        nation.FoldAutumnQualifier(OpponentSchoolId, Game(4), schoolIsAway: true);   // 去年の道のり
        nation.StartTournament(TournamentKind.Autumn, Year + 1);                      // 翌秋
        nation.FoldSchool(OpponentSchoolId, Game(2), schoolIsAway: true);

        Assert.Equal(2, nation.AutumnSeasonForSchool(OpponentSchoolId)!.Get(PlayerId)!.Batting.Hits);
    }

    [Fact]
    public void Lookup_DispatchesAutumnBookBySchool()
    {
        var manager = new PlayerStatStore();
        var nation = new NationTournamentStats();
        var lookup = new SchoolStatsLookup(ManagerSchoolId, manager, nation);
        manager.StartTournament(TournamentKind.Autumn, Year);
        nation.StartTournament(TournamentKind.Autumn, Year);
        manager.FoldGame(Game(3), managerIsAway: false);
        nation.FoldSchool(OpponentSchoolId, Game(1), schoolIsAway: true);

        Assert.Equal(3, lookup.AutumnSeasonBook(ManagerSchoolId)!.Get(PlayerId)!.Batting.Hits);
        Assert.Equal(1, lookup.AutumnSeasonBook(OpponentSchoolId)!.Get(PlayerId)!.Batting.Hits);
    }

    [Fact]
    public void SaveLoad_MidAutumn_KeepsTheSameNumbers_AndKeepsAccumulating()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.Stats.StartTournament(TournamentKind.Autumn, Year);
        state.Stats.FoldGame(Game(2), managerIsAway: false);
        state.TournamentStats.StartTournament(TournamentKind.Autumn, Year);
        state.TournamentStats.FoldSchool(OpponentSchoolId, Game(1), schoolIsAway: true);

        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var loaded, out var err), err);
        Assert.Equal(2, loaded.Stats.AutumnSeason.Get(PlayerId)!.Batting.Hits);
        Assert.Equal(1, loaded.TournamentStats.AutumnSeasonForSchool(OpponentSchoolId)!.Get(PlayerId)!.Batting.Hits);
        Assert.Equal(Year, loaded.Stats.AutumnSeasonYear);
        Assert.Equal(Year, loaded.TournamentStats.AutumnSeasonYear);

        // ロード後に次の秋の大会が開いても消えず、積み続ける（ロードを挟んで積み方が変わらない）。
        loaded.Stats.StartTournament(TournamentKind.Regional, Year);
        loaded.Stats.FoldGame(Game(3), managerIsAway: false);
        Assert.Equal(5, loaded.Stats.AutumnSeason.Get(PlayerId)!.Batting.Hits);
        Assert.Equal(SaveCodec.Serialize(loaded), SaveCodec.Serialize(Reload(loaded)));
    }

    [Fact]
    public void OldSave_WithoutAutumnSeason_LoadsEmpty()
    {
        var state = SaveTestFixtures.BuildRichState();
        var json = SaveCodec.Serialize(state)
            .Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":54")
            .Replace("\"autumnSeason\"", "\"x_autumnSeason\"")
            .Replace("\"autumnSeasonYear\"", "\"x_autumnSeasonYear\"")
            .Replace("\"nationAutumnSeasonStats\"", "\"x_nationAutumnSeasonStats\"");

        Assert.True(SaveCodec.TryDeserialize(json, out var loaded, out var err), err);
        Assert.Empty(loaded.Stats.AutumnSeason.Players);
        Assert.Equal(0, loaded.Stats.AutumnSeasonYear);
        Assert.Equal(0, loaded.TournamentStats.AutumnSeasonYear);
        Assert.Empty(loaded.TournamentStats.AutumnSeasonSchools);
    }

    private static SaveState Reload(SaveState s)
    {
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(s), out var r, out var err), err);
        return r;
    }

    [Fact]
    public void CloseForTransfer_ClearsTheAutumn()
    {
        var s = new PlayerStatStore();
        s.StartTournament(TournamentKind.Autumn, Year);
        s.FoldGame(Game(2), managerIsAway: false);
        s.CloseForTransfer("旧校", startYearIndex: 1, endYearIndex: Year);
        Assert.Equal(0, AutumnHits(s));
        Assert.Equal(0, s.AutumnSeasonYear);
    }
}
