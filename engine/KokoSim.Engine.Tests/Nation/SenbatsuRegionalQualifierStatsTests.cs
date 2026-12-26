using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Stats;
using Xunit;
using NationModel = KokoSim.Engine.Nation.Nation;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>
/// センバツ出場校の「地区大会」成績の仕込み（issue #1865）。他地区の複数県開催以外にも、
/// 東京・北海道（県大会が地区大会を兼ねる）と自地区の他校が打ち直しの対象から漏れていた。
/// </summary>
public sealed class SenbatsuRegionalQualifierStatsTests
{
    private const int MyPrefectureId = 1;
    private const int SinglePrefId = 2;
    private static readonly NationCoefficients Coeff = new();
    private static readonly TournamentSchedule Schedule = new();

    private static NationModel MakeMiniNation(int perPref = 8)
    {
        var prefs = new List<Prefecture>();
        var schools = new List<School>();
        var id = 0;
        for (var p = 1; p <= 3; p++)
        {
            prefs.Add(new Prefecture(p, $"県{p}", perPref));
            for (var s = 0; s < perPref; s++)
                schools.Add(new School { Id = id++, Name = $"県{p}校{s}", PrefectureId = p, Strength = 42 + (s * 29) % 40, Fame = 45 });
        }
        return new NationModel(prefs, schools);
    }

    private static IReadOnlyList<AutumnPrefectureResult> RunAutumn(NationModel nation, NationRosters rosters)
        => AutumnNationEngine.RunAutumn(
            nation, rosters, new GameContext(), Coeff, Schedule, yearIndex: 1, new NationTournamentStats(),
            new Xoshiro256Random(42), excludePrefectureId: MyPrefectureId, resolution: SummerResolution.ChampionsOnly);

    private static void Replay(
        RegionalQualifierPlan plan, NationModel nation, NationRosters rosters, NationTournamentStats stats)
    {
        var byId = nation.Schools.ToDictionary(s => s.Id);
        var resolver = new BackgroundMatchResolver(rosters, new GameContext(), 1, stats: null);
        var rng = new Xoshiro256Random(11);
        foreach (var id in plan.CopyFromAutumn) stats.CopyAutumnToRegionalQualifier(id);
        foreach (var job in plan.Replays)
            QualifierStatsSim.ReplayPath(
                job.SchoolId, job.Path, id => byId.TryGetValue(id, out var s) ? s : null, resolver,
                stats.FoldRegionalQualifier, Schedule, job.TotalRounds, 1, rng);
    }

    private static RegionalResult SinglePrefRegion(AutumnPrefectureResult pref)
        => new("tokyo", pref.PlacementIds, true);

    private static bool HasStats(NationTournamentStats stats, int id)
        => stats.RegionalQualifierForSchool(id) is { } b && b.Players.Values.Sum(p => p.Batting.AtBats) > 0;

    /// <summary>再現: 東京・北海道の出場校は、これまで道のりの出どころが無く地区大会の成績が空のままだった。</summary>
    [Fact]
    public void SinglePrefectureRegion_EntrantsGetRegionalStats()
    {
        var nation = MakeMiniNation();
        var rosters = new NationRosters(new AiRosterDeps());
        var results = RunAutumn(nation, rosters);
        var pref = results.Single(r => r.PrefectureId == SinglePrefId);
        var field = pref.Top(3);
        var stats = new NationTournamentStats();
        var byId = nation.Schools.ToDictionary(s => s.Id);

        var plan = QualifierStatsSim.PlanRegionalQualifier(
            field, new[] { SinglePrefRegion(pref) }, new int[0], null, false, results, id => byId[id], stats);

        Assert.Equal(field.OrderBy(x => x), plan.Replays.Select(j => j.SchoolId));
        Assert.Empty(plan.CopyFromAutumn);
        Assert.All(field, id => Assert.False(HasStats(stats, id)));

        Replay(plan, nation, rosters, stats);

        Assert.All(field, id => Assert.True(HasStats(stats, id), $"校{id}"));
    }

    /// <summary>県大会の道のりを打ち直し済みの校（地区大会・神宮大会で他校と当たる）は、打ち直さず写す。通算は二重に積まない。</summary>
    [Fact]
    public void SinglePrefectureRegion_CopiesAutumnBookInsteadOfReplayingTwice()
    {
        var nation = MakeMiniNation();
        var rosters = new NationRosters(new AiRosterDeps());
        var results = RunAutumn(nation, rosters);
        var pref = results.Single(r => r.PrefectureId == SinglePrefId);
        var champion = pref.ChampionId;
        var byId = nation.Schools.ToDictionary(s => s.Id);
        var stats = new NationTournamentStats();
        stats.BeginAutumnQualifier(1);
        var autumn = QualifierStatsSim.PendingAutumnJobs(new[] { champion }, results, id => byId[id], stats, MyPrefectureId);
        var resolver = new BackgroundMatchResolver(rosters, new GameContext(), 1, stats: null);
        var rng = new Xoshiro256Random(11);
        foreach (var j in autumn)
            QualifierStatsSim.ReplayPath(j.SchoolId, j.Path, id => byId[id], resolver, stats.FoldAutumnQualifier,
                Schedule, QualifierStatsSim.RoundsFor(j.Entrants), 1, rng);
        var careerBefore = stats.CareerForSchool(champion)!.Players.Values.Sum(p => p.Batting.AtBats);

        var plan = QualifierStatsSim.PlanRegionalQualifier(
            new[] { champion }, new[] { SinglePrefRegion(pref) }, new int[0], null, false, results, id => byId[id], stats);

        Assert.Equal(new[] { champion }, plan.CopyFromAutumn);
        Assert.Empty(plan.Replays);
        Replay(plan, nation, rosters, stats);
        Assert.True(HasStats(stats, champion));
        Assert.Equal(careerBefore, stats.CareerForSchool(champion)!.Players.Values.Sum(p => p.Batting.AtBats));
    }

    /// <summary>去年の秋の道のり帳簿が残っていても、年度を据え直せば写さず打ち直しの対象になる（#3002-8）。</summary>
    [Fact]
    public void StaleAutumnBookFromLastYear_IsReplayedNotCopied_AfterBeginAutumnQualifier()
    {
        var nation = MakeMiniNation();
        var rosters = new NationRosters(new AiRosterDeps());
        var results = RunAutumn(nation, rosters);
        var pref = results.Single(r => r.PrefectureId == SinglePrefId);
        var champion = pref.ChampionId;
        var byId = nation.Schools.ToDictionary(s => s.Id);
        var stats = new NationTournamentStats();
        stats.BeginAutumnQualifier(1);
        var autumn = QualifierStatsSim.PendingAutumnJobs(new[] { champion }, results, id => byId[id], stats, MyPrefectureId);
        var resolver = new BackgroundMatchResolver(rosters, new GameContext(), 1, stats: null);
        var rng = new Xoshiro256Random(11);
        foreach (var j in autumn)
            QualifierStatsSim.ReplayPath(j.SchoolId, j.Path, id => byId[id], resolver, stats.FoldAutumnQualifier,
                Schedule, QualifierStatsSim.RoundsFor(j.Entrants), 1, rng);

        // 翌年のセンバツの仕込み: 年度を据え直す前は去年の帳簿を写してしまう（これが症状）。
        var stale = QualifierStatsSim.PlanRegionalQualifier(
            new[] { champion }, new[] { SinglePrefRegion(pref) }, new int[0], null, false, results, id => byId[id], stats);
        Assert.Equal(new[] { champion }, stale.CopyFromAutumn);

        stats.BeginAutumnQualifier(2);
        var plan = QualifierStatsSim.PlanRegionalQualifier(
            new[] { champion }, new[] { SinglePrefRegion(pref) }, new int[0], null, false, results, id => byId[id], stats);
        Assert.Empty(plan.CopyFromAutumn);
        Assert.Equal(new[] { champion }, plan.Replays.Select(j => j.SchoolId));

        // 同じ年度で呼び直しても、積み済みは消えない。
        Replay(plan, nation, rosters, stats);
        Assert.True(HasStats(stats, champion));
        stats.BeginAutumnQualifier(2);
        Assert.True(HasStats(stats, champion));
    }

    /// <summary>自校が出ず同期で解いた自地区の大会は、全カードを渡せば他校ぶんの成績が入る。自校が対話で戦った年（null）は打ち直さない。</summary>
    [Fact]
    public void OwnRegion_SyncSolved_ReplaysFromMatches_ButInteractiveYearDoesNot()
    {
        var nation = MakeMiniNation();
        var rosters = new NationRosters(new AiRosterDeps());
        var results = RunAutumn(nation, rosters);
        var pref = results.Single(r => r.PrefectureId == SinglePrefId);
        var field = pref.Top(4);
        var byId = nation.Schools.ToDictionary(s => s.Id);

        var interactive = QualifierStatsSim.PlanRegionalQualifier(
            field, new RegionalResult[0], pref.PlacementIds, null, false, new AutumnPrefectureResult[0],
            id => byId[id], new NationTournamentStats());
        Assert.Empty(interactive.Replays);

        var stats = new NationTournamentStats();
        var plan = QualifierStatsSim.PlanRegionalQualifier(
            field, new RegionalResult[0], pref.PlacementIds, pref.Matches, false, new AutumnPrefectureResult[0],
            id => byId[id], stats);
        Assert.Equal(field.OrderBy(x => x), plan.Replays.Select(j => j.SchoolId));
        Replay(plan, nation, rosters, stats);
        Assert.All(field, id => Assert.True(HasStats(stats, id), $"校{id}"));
    }

    /// <summary>21世紀枠（issue #1937）: 地区大会に出ていない校は、秋の県大会の道のりを打ち直して地区大会の成績に入る。</summary>
    [Fact]
    public void CenturyBerth_NotInAnyRegion_ReplaysPrefecturePathIntoRegionalStats()
    {
        var nation = MakeMiniNation();
        var rosters = new NationRosters(new AiRosterDeps());
        var results = RunAutumn(nation, rosters);
        var pref = results.Single(r => r.PrefectureId == SinglePrefId);
        var byId = nation.Schools.ToDictionary(s => s.Id);
        var eliminatedEarly = pref.PlacementIds.Last();   // 地区大会の出場枠に届かなかった最下位
        var stats = new NationTournamentStats();

        var plan = QualifierStatsSim.PlanRegionalQualifier(
            new[] { eliminatedEarly }, new RegionalResult[0], new int[0], null, false, results, id => byId[id], stats);

        Assert.Equal(new[] { eliminatedEarly }, plan.Replays.Select(j => j.SchoolId));
        Assert.Empty(plan.CopyFromAutumn);
        Assert.False(HasStats(stats, eliminatedEarly));

        Replay(plan, nation, rosters, stats);

        Assert.True(HasStats(stats, eliminatedEarly));
        Assert.Equal(
            KnockoutPlacement.PathOf(pref.Matches, eliminatedEarly).Count,
            stats.RegionalQualifierForSchool(eliminatedEarly)!.Players.Values.Max(p => p.Batting.Games));
    }

    /// <summary>21世紀枠の校が「この秋の道のり」を打ち直し済みなら、打ち直さず写す（通算を二重に積まない）。</summary>
    [Fact]
    public void CenturyBerth_WithAutumnBook_CopiesInsteadOfReplaying()
    {
        var nation = MakeMiniNation();
        var rosters = new NationRosters(new AiRosterDeps());
        var results = RunAutumn(nation, rosters);
        var pref = results.Single(r => r.PrefectureId == SinglePrefId);
        var byId = nation.Schools.ToDictionary(s => s.Id);
        var school = pref.PlacementIds.Last();
        var stats = new NationTournamentStats();
        stats.BeginAutumnQualifier(1);
        var resolver = new BackgroundMatchResolver(rosters, new GameContext(), 1, stats: null);
        foreach (var j in QualifierStatsSim.PendingAutumnJobs(new[] { school }, results, id => byId[id], stats, MyPrefectureId))
            QualifierStatsSim.ReplayPath(j.SchoolId, j.Path, id => byId[id], resolver, stats.FoldAutumnQualifier,
                Schedule, QualifierStatsSim.RoundsFor(j.Entrants), 1, new Xoshiro256Random(11));
        var careerBefore = stats.CareerForSchool(school)!.Players.Values.Sum(p => p.Batting.AtBats);

        var plan = QualifierStatsSim.PlanRegionalQualifier(
            new[] { school }, new RegionalResult[0], new int[0], null, false, results, id => byId[id], stats);

        Assert.Equal(new[] { school }, plan.CopyFromAutumn);
        Assert.Empty(plan.Replays);
        Replay(plan, nation, rosters, stats);
        Assert.True(HasStats(stats, school));
        Assert.Equal(careerBefore, stats.CareerForSchool(school)!.Players.Values.Sum(p => p.Batting.AtBats));
    }

    /// <summary>自県の21世紀枠の校は、自校が出ず同期で解いた秋の県大会の全カードを自県の結果として渡せば打ち直せる。</summary>
    [Fact]
    public void CenturyBerth_OwnPrefecture_ReplaysFromSyncSolvedMatches()
    {
        var nation = MakeMiniNation();
        var rosters = new NationRosters(new AiRosterDeps());
        var other = RunAutumn(nation, rosters).Single(r => r.PrefectureId == SinglePrefId);
        var byId = nation.Schools.ToDictionary(s => s.Id);
        var school = other.PlacementIds.Last();
        var ownPref = new AutumnPrefectureResult(
            byId[school].PrefectureId, "自県", "kanto", new int[0], other.EntrantCount, null, other.Matches);
        var stats = new NationTournamentStats();

        var withoutOwn = QualifierStatsSim.PlanRegionalQualifier(
            new[] { school }, new RegionalResult[0], new int[0], null, false, new AutumnPrefectureResult[0], id => byId[id], stats);
        Assert.Empty(withoutOwn.Replays);

        var plan = QualifierStatsSim.PlanRegionalQualifier(
            new[] { school }, new RegionalResult[0], new int[0], null, false, new[] { ownPref }, id => byId[id], stats);
        Assert.Equal(new[] { school }, plan.Replays.Select(j => j.SchoolId));
        Replay(plan, nation, rosters, stats);
        Assert.True(HasStats(stats, school));
    }

    /// <summary>地区大会帳簿が空でない校（写し済み・打ち直し済み）と自校は、二度と対象にならない。</summary>
    [Fact]
    public void Plan_SkipsSchoolsThatAlreadyHaveRegionalStats_AndTheManager()
    {
        var nation = MakeMiniNation();
        var rosters = new NationRosters(new AiRosterDeps());
        var results = RunAutumn(nation, rosters);
        var pref = results.Single(r => r.PrefectureId == SinglePrefId);
        var byId = nation.Schools.ToDictionary(s => s.Id);
        var stats = new NationTournamentStats();
        var field = pref.Top(3).Concat(new[] { -1 }).ToList();

        Replay(QualifierStatsSim.PlanRegionalQualifier(
            field, new[] { SinglePrefRegion(pref) }, new int[0], null, false, results, id => byId[id], stats),
            nation, rosters, stats);
        var again = QualifierStatsSim.PlanRegionalQualifier(
            field, new[] { SinglePrefRegion(pref) }, new int[0], null, false, results, id => byId[id], stats);

        Assert.Empty(again.Replays);
        Assert.Empty(again.CopyFromAutumn);
    }

    /// <summary>自校が対話で戦った地区大会は、今大会スコープをそのまま地区大会へ写す。次の大会で今大会が消えても残り、通算には触れない。</summary>
    [Fact]
    public void SnapshotRegionalQualifier_CopiesCurrentTournamentAndSurvivesNextTournament()
    {
        var nation = MakeMiniNation();
        var rosters = new NationRosters(new AiRosterDeps());
        var a = nation.Schools[8];
        var b = nation.Schools[9];
        var resolver = new BackgroundMatchResolver(rosters, new GameContext(), 1, stats: null);
        var game = resolver.Resolve(a, b, new Xoshiro256Random(5));
        var stats = new NationTournamentStats();
        stats.FoldMatch(a.Id, b.Id, game);
        var careerBefore = stats.CareerForSchool(a.Id)!.Players.Values.Sum(p => p.Batting.AtBats);
        stats.FoldRegionalQualifier(7, game, true);   // 去年の残り（捨てられること）

        stats.SnapshotRegionalQualifier();
        stats.StartTournament();

        Assert.Null(stats.RegionalQualifierForSchool(7));
        Assert.True(HasStats(stats, a.Id));
        Assert.True(HasStats(stats, b.Id));
        Assert.Equal(careerBefore, stats.CareerForSchool(a.Id)!.Players.Values.Sum(p => p.Batting.AtBats));
    }
}
