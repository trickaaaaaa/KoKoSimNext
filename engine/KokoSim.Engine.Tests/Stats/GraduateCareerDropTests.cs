using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Stats;
using KokoSim.Engine.Tests.Saves;
using Xunit;

namespace KokoSim.Engine.Tests.Stats;

/// <summary>
/// 卒業した他校の選手の通算成績は持ち続けない（issue #2194・2026-12-08 オーナー決定）。名簿に居ない選手の行を、
/// 夏の代替わりの直後とセーブの読み込みで落とす。名簿を持たない学校は誰が卒業したか分からないので触らない。
/// </summary>
public sealed class GraduateCareerDropTests
{
    private const int Year = 4;

    private static GameResult OneBatter(int sourceId, int hits) => new()
    {
        AwayName = "相手", HomeName = "学校", AwayRuns = 0, HomeRuns = 0,
        InningsPlayed = 9, TotalPitches = 0, PitcherChanges = 0,
        HomeBatting = new[]
        {
            new BattingLine(1, FieldPosition.CenterField, "打者", hits + 1, hits + 1, hits, 0, 0, 0, 0, 0, 0,
                SourceId: sourceId),
        },
    };

    private static int Hits(StatBook? book, int id) => book?.Get(id)?.Batting.Hits ?? 0;

    [Fact]
    public void PlayersNotOnTheRoster_AreDropped_OthersStay()
    {
        var nation = SaveTestFixtures.BuildNation();
        var schools = nation.InPrefecture(13).Take(3).ToList();
        var rosters = new NationRosters(new AiRosterDeps());
        var withRoster = rosters.GetOrBootstrap(schools[0], Year);
        var onlyGraduates = rosters.GetOrBootstrap(schools[1], Year);
        var stats = new NationTournamentStats();
        var current = withRoster.Players[0].Id;
        stats.FoldSchool(schools[0].Id, OneBatter(current, 3), schoolIsAway: false);
        stats.FoldSchool(schools[0].Id, OneBatter(9999, 5), schoolIsAway: false);     // 卒業済み
        stats.FoldSchool(schools[1].Id, OneBatter(9998, 2), schoolIsAway: false);     // 卒業生しか居ない
        stats.FoldSchool(schools[2].Id, OneBatter(9997, 4), schoolIsAway: false);     // 名簿を持たない学校

        var dropped = stats.DropCareerOfPlayersNotOn(rosters.Snapshot());

        Assert.Equal(2, dropped);
        Assert.Equal(3, Hits(stats.CareerForSchool(schools[0].Id), current));
        Assert.Null(stats.CareerForSchool(schools[0].Id)!.Get(9999));
        Assert.Null(stats.CareerForSchool(schools[1].Id));                              // 空になった帳簿は消える
        Assert.Equal(4, Hits(stats.CareerForSchool(schools[2].Id), 9997));             // 名簿が無ければ触らない
        Assert.DoesNotContain(schools[1].Id, stats.CareerSchools);
        Assert.Equal(0, stats.DropCareerOfPlayersNotOn(rosters.Snapshot()));            // 2回目は何もしない
    }

    [Fact]
    public void SummerRetirement_ThenDrop_RemovesTheThirdYears_Only()
    {
        var nation = SaveTestFixtures.BuildNation();
        var school = nation.InPrefecture(13).First();
        var rosters = new NationRosters(new AiRosterDeps());
        var roster = rosters.GetOrBootstrap(school, Year);
        var third = roster.Players.First(p => p.Grade == 3).Id;
        var first = roster.Players.First(p => p.Grade == 1).Id;
        var stats = new NationTournamentStats();
        stats.FoldSchool(school.Id, OneBatter(third, 2), schoolIsAway: false);
        stats.FoldSchool(school.Id, OneBatter(first, 1), schoolIsAway: false);

        rosters.RetireGraduatesAll();
        stats.DropCareerOfPlayersNotOn(rosters.Snapshot());

        Assert.Null(stats.CareerForSchool(school.Id)!.Get(third));
        Assert.Equal(1, Hits(stats.CareerForSchool(school.Id), first));
    }

    /// <summary>古いセーブ（卒業生の行が残っている）を読むと落ちる。版は上げない。今大会・県予選の帳簿は触らない。</summary>
    [Fact]
    public void LoadingASave_DropsGraduateRows()
    {
        var nation = SaveTestFixtures.BuildNation();
        var school = nation.InPrefecture(13).First();
        var rosters = new NationRosters(new AiRosterDeps());
        var roster = rosters.GetOrBootstrap(school, Year);
        var current = roster.Players[0].Id;
        var state = new SaveState { NationRosters = rosters.Snapshot().ToList() };
        state.TournamentStats.FoldSchool(school.Id, OneBatter(current, 3), schoolIsAway: false);
        state.TournamentStats.FoldSchool(school.Id, OneBatter(9999, 5), schoolIsAway: false);

        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);

        var book = s.TournamentStats.CareerForSchool(school.Id);
        Assert.Equal(3, Hits(book, current));
        Assert.Null(book!.Get(9999));
        Assert.Equal(5, Hits(s.TournamentStats.ForSchool(school.Id), 9999));   // 今大会の帳簿はそのまま
    }
}
