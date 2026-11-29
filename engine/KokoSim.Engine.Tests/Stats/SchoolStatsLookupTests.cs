using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Stats;
using Xunit;

namespace KokoSim.Engine.Tests.Stats;

/// <summary>
/// 成績を (校ID, 校内選手ID) で引く seam（<see cref="SchoolStatsLookup"/>）と、全国ストアの
/// 通算スコープ（issue #634）の検証。
///
/// <para>元の不具合: 永続ロスター（#80）以降は相手校の生成選手も SourceId を持つのに、表示側が
/// 「SourceId が非 null＝自校」の前提で自校ストアを引いていた。選手IDは<b>校ごとに1から</b>振るので
/// 相手校の選手に<b>同じ番号の自校選手の成績</b>が出る（その自校選手が未出場なら「—」＝成績が無いように見える）。</para>
/// </summary>
public sealed class SchoolStatsLookupTests
{
    private const int ManagerSchoolId = -1;
    private const int OpponentSchoolId = 100;
    private const int OtherSchoolId = 200;
    private const int SharedPlayerId = 5;   // 両校が持つ選手ID（校をまたいで一意でない）

    /// <summary>自校=後攻・相手校=先攻。両校とも 5番打者の SourceId が 5（＝ID衝突を再現）。</summary>
    private static GameResult Game(int managerHits, int opponentHits) => new()
    {
        AwayName = "相手", HomeName = "自校", AwayRuns = 2, HomeRuns = 5,
        InningsPlayed = 9, TotalPitches = 0, PitcherChanges = 0,
        HomeBatting = new[]
        {
            new BattingLine(5, FieldPosition.CenterField, "自校の5番", 4, 4, managerHits, 0, 0, 0, 0, 0, 0,
                SourceId: SharedPlayerId),
        },
        AwayBatting = new[]
        {
            new BattingLine(5, FieldPosition.LeftField, "相手の5番", 4, 4, opponentHits, 0, 0, 0, 0, 0, 0,
                SourceId: SharedPlayerId),
        },
        HomePitching = new[] { new PitchingLine("自校投", 27, 0, 0, 0, 0, 0, 0, SourceId: 1) },
        AwayPitching = new[] { new PitchingLine("相手投", 24, 0, 0, 0, 0, 0, 0, SourceId: 1) },
    };

    private static (PlayerStatStore Manager, NationTournamentStats Nation, SchoolStatsLookup Lookup) Setup()
    {
        var manager = new PlayerStatStore();
        var nation = new NationTournamentStats();
        return (manager, nation, new SchoolStatsLookup(ManagerSchoolId, manager, nation));
    }

    [Fact]
    public void Career_OpponentPlayer_DoesNotFallBackToManagerStore()
    {
        var (manager, _, lookup) = Setup();
        manager.FoldGame(Game(managerHits: 3, opponentHits: 1), managerIsAway: false);

        // 自校の5番は3安打。相手校の5番（同じ選手ID）は全国ストアに何も無いので null＝「—」。
        Assert.Equal(3, lookup.Career(ManagerSchoolId, SharedPlayerId)!.Batting.Hits);
        Assert.Null(lookup.Career(OpponentSchoolId, SharedPlayerId));
    }

    [Fact]
    public void Career_DispatchesBySchool_WhenBothStoresHaveTheSameId()
    {
        var (manager, nation, lookup) = Setup();
        var g = Game(managerHits: 3, opponentHits: 1);
        manager.FoldGame(g, managerIsAway: false);
        nation.FoldSchool(OpponentSchoolId, g, schoolIsAway: true);

        Assert.Equal(3, lookup.Career(ManagerSchoolId, SharedPlayerId)!.Batting.Hits);
        Assert.Equal(1, lookup.Career(OpponentSchoolId, SharedPlayerId)!.Batting.Hits);
    }

    [Fact]
    public void FoldSchool_FoldsOnlyThatSide()
    {
        var (_, nation, lookup) = Setup();
        nation.FoldSchool(OpponentSchoolId, Game(3, 1), schoolIsAway: true);

        Assert.Equal(1, lookup.Career(OpponentSchoolId, SharedPlayerId)!.Batting.Hits);   // 先攻＝相手校の行
        Assert.Null(lookup.Career(OtherSchoolId, SharedPlayerId));                        // 相手側は積まない
    }

    [Fact]
    public void StartTournament_ClearsCurrentTournament_ButKeepsCareer()
    {
        var (_, nation, lookup) = Setup();
        nation.FoldSchool(OpponentSchoolId, Game(3, 2), schoolIsAway: true);

        Assert.Equal(2, lookup.CurrentTournament(OpponentSchoolId, SharedPlayerId)!.Batting.Hits);
        nation.StartTournament();

        Assert.Null(lookup.CurrentTournament(OpponentSchoolId, SharedPlayerId));
        Assert.Equal(2, lookup.Career(OpponentSchoolId, SharedPlayerId)!.Batting.Hits);
    }

    [Fact]
    public void Career_AccumulatesAcrossTournaments()
    {
        var (_, nation, lookup) = Setup();
        nation.FoldSchool(OpponentSchoolId, Game(3, 2), schoolIsAway: true);
        nation.StartTournament();
        nation.FoldSchool(OpponentSchoolId, Game(3, 1), schoolIsAway: true);

        Assert.Equal(1, lookup.CurrentTournament(OpponentSchoolId, SharedPlayerId)!.Batting.Hits);   // 今大会だけ
        Assert.Equal(3, lookup.Career(OpponentSchoolId, SharedPlayerId)!.Batting.Hits);              // 2+1
    }

    [Fact]
    public void FoldMatch_FoldsBothSidesIntoBothScopes()
    {
        var (_, nation, lookup) = Setup();
        nation.FoldMatch(OpponentSchoolId, OtherSchoolId, Game(3, 1));

        Assert.Equal(1, lookup.CurrentTournament(OpponentSchoolId, SharedPlayerId)!.Batting.Hits);   // away
        Assert.Equal(3, lookup.CurrentTournament(OtherSchoolId, SharedPlayerId)!.Batting.Hits);      // home
        Assert.Equal(1, lookup.Career(OpponentSchoolId, SharedPlayerId)!.Batting.Hits);
        Assert.Equal(3, lookup.Career(OtherSchoolId, SharedPlayerId)!.Batting.Hits);
    }

    [Fact]
    public void UnknownSchoolOrPlayer_IsNull()
    {
        var (manager, _, lookup) = Setup();
        manager.FoldGame(Game(3, 1), managerIsAway: false);

        Assert.Null(lookup.Career(OtherSchoolId, SharedPlayerId));   // 未登録の校
        Assert.Null(lookup.Career(ManagerSchoolId, 999));            // 未登録の選手
        Assert.Null(lookup.Career(ManagerSchoolId, null));           // 選手IDなし
        Assert.Null(lookup.CurrentTournamentBook(OtherSchoolId));
    }

    [Fact]
    public void IsManagerSchool_SeparatesTheTwoStores()
    {
        var (_, _, lookup) = Setup();
        Assert.True(lookup.IsManagerSchool(ManagerSchoolId));
        Assert.False(lookup.IsManagerSchool(OpponentSchoolId));
    }

    // ── 県予選スコープ（甲子園の大会展望が引く。設計書05 §1.4b）────────

    /// <summary>
    /// 県予選スコープは今大会からの焼き取り。<b>甲子園の開始で今大会が消えても残る</b>
    /// ＝これが無いと展望の「選手一人一人の県予選成績」が全部「—」になる。
    /// </summary>
    [Fact]
    public void PrefQualifier_SurvivesTheNextTournamentStart()
    {
        var (manager, nation, lookup) = Setup();
        var g = Game(managerHits: 3, opponentHits: 2);
        manager.FoldGame(g, managerIsAway: false);
        nation.FoldSchool(OpponentSchoolId, g, schoolIsAway: true);

        // 県予選が終わった瞬間に焼き取る。
        manager.SnapshotPrefQualifier();
        nation.SnapshotPrefQualifier();

        // 甲子園の開始で今大会は消えるが、県予選は残る。
        manager.StartTournament();
        nation.StartTournament();

        Assert.Null(lookup.CurrentTournament(ManagerSchoolId, SharedPlayerId));
        Assert.Null(lookup.CurrentTournament(OpponentSchoolId, SharedPlayerId));
        Assert.Equal(3, lookup.PrefQualifier(ManagerSchoolId, SharedPlayerId)!.Batting.Hits);
        Assert.Equal(2, lookup.PrefQualifier(OpponentSchoolId, SharedPlayerId)!.Batting.Hits);
    }

    /// <summary>焼き取りは値の複写＝焼いた後に今大会へ積んでも県予選側は動かない。</summary>
    [Fact]
    public void SnapshotPrefQualifier_CopiesValues_NotTheLiveBook()
    {
        var (manager, nation, lookup) = Setup();
        manager.FoldGame(Game(3, 2), managerIsAway: false);
        nation.FoldSchool(OpponentSchoolId, Game(3, 2), schoolIsAway: true);
        manager.SnapshotPrefQualifier();
        nation.SnapshotPrefQualifier();

        manager.FoldGame(Game(3, 2), managerIsAway: false);            // 甲子園の1試合目のつもり
        nation.FoldSchool(OpponentSchoolId, Game(3, 2), schoolIsAway: true);

        Assert.Equal(3, lookup.PrefQualifier(ManagerSchoolId, SharedPlayerId)!.Batting.Hits);
        Assert.Equal(2, lookup.PrefQualifier(OpponentSchoolId, SharedPlayerId)!.Batting.Hits);
    }

    /// <summary>焼き取りは毎年上書き＝去年の県予選成績を持ち越さない。</summary>
    [Fact]
    public void SnapshotPrefQualifier_ReplacesLastYear()
    {
        var (manager, nation, lookup) = Setup();
        manager.FoldGame(Game(3, 2), managerIsAway: false);
        nation.FoldSchool(OpponentSchoolId, Game(3, 2), schoolIsAway: true);
        manager.SnapshotPrefQualifier();
        nation.SnapshotPrefQualifier();

        manager.StartTournament();
        nation.StartTournament();
        manager.FoldGame(Game(1, 1), managerIsAway: false);            // 翌年の県予選
        nation.FoldSchool(OpponentSchoolId, Game(1, 1), schoolIsAway: true);
        manager.SnapshotPrefQualifier();
        nation.SnapshotPrefQualifier();

        Assert.Equal(1, lookup.PrefQualifier(ManagerSchoolId, SharedPlayerId)!.Batting.Hits);
        Assert.Equal(1, lookup.PrefQualifier(OpponentSchoolId, SharedPlayerId)!.Batting.Hits);
    }

    /// <summary>
    /// 他県代表の再シム（<see cref="NationTournamentStats.FoldPrefQualifier"/>）は
    /// 県予選スコープと<b>通算</b>に積む（試合中の画面が相手の通算を引く・issue #1850）。今大会（甲子園）には混ざらない。
    /// </summary>
    [Fact]
    public void FoldPrefQualifier_TouchesPrefQualifierAndCareerButNotTheCurrentTournament()
    {
        var (_, nation, lookup) = Setup();
        nation.FoldPrefQualifier(OpponentSchoolId, Game(3, 2), schoolIsAway: true);

        Assert.Equal(2, lookup.PrefQualifier(OpponentSchoolId, SharedPlayerId)!.Batting.Hits);
        Assert.Null(lookup.CurrentTournament(OpponentSchoolId, SharedPlayerId));
        Assert.Equal(2, lookup.Career(OpponentSchoolId, SharedPlayerId)!.Batting.Hits);
    }

    /// <summary>センバツ選出校の再シム（<see cref="NationTournamentStats.FoldRegionalQualifier"/>）も通算に積む（issue #1850）。</summary>
    [Fact]
    public void FoldRegionalQualifier_AlsoFoldsCareer()
    {
        var (_, nation, lookup) = Setup();
        nation.FoldRegionalQualifier(OpponentSchoolId, Game(3, 2), schoolIsAway: true);

        Assert.Equal(2, lookup.RegionalQualifier(OpponentSchoolId, SharedPlayerId)!.Batting.Hits);
        Assert.Null(lookup.CurrentTournament(OpponentSchoolId, SharedPlayerId));
        Assert.Equal(2, lookup.Career(OpponentSchoolId, SharedPlayerId)!.Batting.Hits);
    }

    /// <summary>焼き取りの後に再シムが足す（自県の校を消さない）＝49代表ぶんが同じ帳簿に並ぶ。</summary>
    [Fact]
    public void FoldPrefQualifier_AddsOnTopOfTheSnapshot()
    {
        var (_, nation, lookup) = Setup();
        nation.FoldSchool(OpponentSchoolId, Game(3, 2), schoolIsAway: true);   // 自県の校（実測あり）
        nation.SnapshotPrefQualifier();
        nation.FoldPrefQualifier(OtherSchoolId, Game(3, 1), schoolIsAway: true); // 他県代表（再シム）

        Assert.Equal(2, lookup.PrefQualifier(OpponentSchoolId, SharedPlayerId)!.Batting.Hits);
        Assert.Equal(1, lookup.PrefQualifier(OtherSchoolId, SharedPlayerId)!.Batting.Hits);
    }

    /// <summary>
    /// 地区大会の帳簿は毎年センバツ選考の積み前に全消去する＝2年続けて選ばれた校に去年の数字が残らず、
    /// 「実測あり」で今年の積み直しが飛ばされることもない。
    /// </summary>
    [Fact]
    public void ClearRegionalQualifier_DropsLastYearBeforeThisYearIsFolded()
    {
        var (_, nation, lookup) = Setup();
        nation.FoldRegionalQualifier(OpponentSchoolId, Game(3, 2), schoolIsAway: true);   // 去年
        Assert.NotNull(nation.RegionalQualifierForSchool(OpponentSchoolId));

        nation.ClearRegionalQualifier();                                                  // 今年の選考・積み前
        Assert.Null(nation.RegionalQualifierForSchool(OpponentSchoolId));
        Assert.Empty(nation.RegionalQualifierSchools);

        nation.FoldRegionalQualifier(OpponentSchoolId, Game(1, 1), schoolIsAway: true);   // 今年
        Assert.Equal(1, lookup.RegionalQualifierBook(OpponentSchoolId)!.Players[SharedPlayerId].Batting.Hits);
    }
}
