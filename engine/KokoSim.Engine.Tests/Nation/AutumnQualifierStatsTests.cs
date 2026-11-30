using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Stats;
using Xunit;
using Xunit.Abstractions;
using NationModel = KokoSim.Engine.Nation.Nation;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>
/// 秋の地区大会・神宮大会に出る他県校の「県大会の道のり」の打ち直し（issue #1850）。他県の秋季県大会は集計モデルで
/// 順位だけを決めるので、そのままだと試合中の相手の通算が全員「—」になる。
/// </summary>
public sealed class AutumnQualifierStatsTests
{
    private const int MyPrefectureId = 1;
    private static readonly NationCoefficients Coeff = new();
    private static readonly TournamentSchedule Schedule = new();
    private readonly ITestOutputHelper _output;

    public AutumnQualifierStatsTests(ITestOutputHelper output) => _output = output;

    private static NationModel MakeMiniNation(int perPref = 8)
    {
        var prefs = new List<Prefecture>();
        var schools = new List<School>();
        var id = 0;
        for (var p = 1; p <= 3; p++)
        {
            prefs.Add(new Prefecture(p, $"県{p}", perPref));
            for (var s = 0; s < perPref; s++)
                schools.Add(new School
                {
                    Id = id++, Name = $"県{p}校{s}", PrefectureId = p,
                    Strength = 42 + (s * 29) % 40, Fame = 45,
                });
        }
        return new NationModel(prefs, schools);
    }

    private static IReadOnlyList<AutumnPrefectureResult> RunAutumn(NationModel nation, NationRosters rosters, ulong seed)
        => AutumnNationEngine.RunAutumn(
            nation, rosters, new GameContext(), Coeff, Schedule, yearIndex: 1, new NationTournamentStats(),
            new Xoshiro256Random(seed), excludePrefectureId: MyPrefectureId,
            resolution: SummerResolution.ChampionsOnly);

    private static void Replay(
        IReadOnlyList<AutumnReplayJob> jobs, NationModel nation, NationRosters rosters, NationTournamentStats stats,
        int yearIndex = 1, ulong seed = 11)
    {
        var byId = nation.Schools.ToDictionary(s => s.Id);
        var resolver = new BackgroundMatchResolver(rosters, new GameContext(), yearIndex, stats: null);
        var rng = new Xoshiro256Random(seed ^ QualifierStatsSim.AutumnStreamId);
        foreach (var job in jobs)
            QualifierStatsSim.ReplayPath(
                job.SchoolId, job.Path, id => byId.TryGetValue(id, out var s) ? s : null, resolver,
                stats.FoldAutumnQualifier, Schedule, QualifierStatsSim.RoundsFor(job.Entrants), yearIndex, rng);
    }

    private static IReadOnlyList<AutumnReplayJob> Pending(
        NationModel nation, IReadOnlyList<AutumnPrefectureResult> results, NationTournamentStats stats,
        IEnumerable<int>? field = null)
    {
        var byId = nation.Schools.ToDictionary(s => s.Id);
        // 地区大会の出場校＝各県の上位3校（県1は自県）。
        field ??= results.SelectMany(r => r.Top(3)).Concat(nation.InPrefecture(MyPrefectureId).Take(3).Select(s => s.Id));
        return QualifierStatsSim.PendingAutumnJobs(
            field, results, id => byId.TryGetValue(id, out var s) ? s : null, stats, MyPrefectureId);
    }

    private static string CareerDigest(NationTournamentStats stats)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var id in stats.CareerSchools.OrderBy(x => x))
        {
            sb.Append(id).Append(':');
            foreach (var (pid, line) in stats.CareerForSchool(id)!.Players.OrderBy(kv => kv.Key))
                sb.Append(pid).Append('#').Append(line.Batting.Hits).Append('/').Append(line.Batting.AtBats)
                  .Append('/').Append(line.Pitching.Outs).Append(';');
            sb.Append('|');
        }
        return sb.ToString();
    }

    /// <summary>再現: 他県の出場校は、打ち直す前は通算が空（試合中の画面が「—」になる）。打ち直すと全員に通算ができる。</summary>
    [Fact]
    public void OtherPrefectureEntrants_HaveNoCareerUntilReplayed_ThenAllHaveIt()
    {
        var nation = MakeMiniNation();
        var rosters = new NationRosters(new AiRosterDeps());
        var results = RunAutumn(nation, rosters, 42);
        var stats = new NationTournamentStats();

        var jobs = Pending(nation, results, stats);
        Assert.Equal(6, jobs.Count);   // 他2県 × 上位3校
        Assert.All(jobs, j => Assert.Null(stats.CareerForSchool(j.SchoolId)));

        Replay(jobs, nation, rosters, stats);

        foreach (var j in jobs)
        {
            var career = stats.CareerForSchool(j.SchoolId);
            Assert.NotNull(career);
            Assert.True(career!.Players.Values.Sum(p => p.Batting.AtBats) > 0, $"校{j.SchoolId}の打撃");
            Assert.True(career.Players.Values.Sum(p => p.Pitching.Outs) > 0, $"校{j.SchoolId}の投球");
            Assert.NotNull(stats.AutumnQualifierForSchool(j.SchoolId));
            // 勝ち上がった試合数ぶんだけ（道のりの長さ）出場している。
            Assert.Equal(j.Path.Count, career.Players.Values.Max(p => p.Batting.Games));
        }
        Assert.Empty(stats.Schools);   // 今大会には混ぜない
    }

    /// <summary>自校・自県の校は対象外（自県の県大会は1球シムで解いていて実測がある）。</summary>
    [Fact]
    public void Pending_SkipsManagerAndOwnPrefectureSchools()
    {
        var nation = MakeMiniNation();
        var results = RunAutumn(nation, new NationRosters(new AiRosterDeps()), 42);
        var own = nation.InPrefecture(MyPrefectureId).Select(s => s.Id).ToList();

        var jobs = Pending(nation, results, new NationTournamentStats(), field: own.Concat(new[] { -1 }));

        Assert.Empty(jobs);
    }

    /// <summary>打ち直し済みの校は二度と対象にならない（地区大会→神宮大会で同じ校が出ても通算を二重に積まない）。</summary>
    [Fact]
    public void Pending_SkipsAlreadyReplayedSchools()
    {
        var nation = MakeMiniNation();
        var rosters = new NationRosters(new AiRosterDeps());
        var results = RunAutumn(nation, rosters, 42);
        var stats = new NationTournamentStats();

        Replay(Pending(nation, results, stats), nation, rosters, stats);
        var before = CareerDigest(stats);

        Assert.Empty(Pending(nation, results, stats));
        Assert.Equal(before, CareerDigest(stats));
    }

    /// <summary>年度が替われば去年の「積み済み」は捨てる（去年の数字が残らず、今年の打ち直しも止まらない）。通算は残る。</summary>
    [Fact]
    public void BeginAutumnQualifier_NewYearDropsLastYearsMarkersButKeepsCareer()
    {
        var nation = MakeMiniNation();
        var rosters = new NationRosters(new AiRosterDeps());
        var results = RunAutumn(nation, rosters, 42);
        var stats = new NationTournamentStats();

        stats.BeginAutumnQualifier(1);
        Replay(Pending(nation, results, stats), nation, rosters, stats);
        var careerYear1 = CareerDigest(stats);

        stats.BeginAutumnQualifier(1);   // 同じ年の2回目（神宮大会）＝何も消えない
        Assert.Empty(Pending(nation, results, stats));

        stats.BeginAutumnQualifier(2);   // 翌年の秋
        Assert.Empty(stats.AutumnQualifierSchools);
        Assert.Equal(careerYear1, CareerDigest(stats));
        Assert.Equal(6, Pending(nation, results, stats).Count);
    }

    /// <summary>セーブ→ロードで「積み済み」が残る＝ロード後に同じ校を打ち直さず、通算の数字も変わらない（#1107・#1108・#1116）。</summary>
    [Fact]
    public void SaveLoad_KeepsReplayedMarkersAndCareer()
    {
        var nation = MakeMiniNation();
        var rosters = new NationRosters(new AiRosterDeps());
        var results = RunAutumn(nation, rosters, 42);
        var stats = new NationTournamentStats();
        stats.BeginAutumnQualifier(3);
        Replay(Pending(nation, results, stats), nation, rosters, stats, yearIndex: 3);

        var loaded = new NationTournamentStats();
        StatsSaves.RestoreCareerInto(loaded, StatsSaves.NationCareerToJson(stats));
        StatsSaves.RestoreAutumnQualifierInto(loaded, StatsSaves.NationAutumnQualifierToJson(stats));

        Assert.Equal(3, loaded.AutumnQualifierYear);
        Assert.Equal(CareerDigest(stats), CareerDigest(loaded));
        loaded.BeginAutumnQualifier(3);   // ロード復帰の積み直しの入口
        Assert.Empty(Pending(nation, results, loaded));
    }

    /// <summary>決定論: 同じシードなら同じ通算。順番を入れ替えても同じ（背景の並列消化が順不同でも不変）。</summary>
    [Fact]
    public void Replay_IsDeterministicAndOrderIndependent()
    {
        var nation = MakeMiniNation();
        var rosters = new NationRosters(new AiRosterDeps());
        var results = RunAutumn(nation, rosters, 42);

        NationTournamentStats Run(bool reversed)
        {
            var stats = new NationTournamentStats();
            var jobs = Pending(nation, results, stats).ToList();
            if (reversed) jobs.Reverse();
            Replay(jobs, nation, rosters, stats);
            return stats;
        }

        Assert.Equal(CareerDigest(Run(false)), CareerDigest(Run(false)));
        Assert.Equal(CareerDigest(Run(false)), CareerDigest(Run(true)));
    }

    /// <summary>道のり: 優勝校は全ラウンドを勝ち上がって決勝で終わり、初戦敗退校は1試合だけ。3位決定戦は含めない。</summary>
    [Fact]
    public void PathOf_BracketMatches_FollowsWinsAndStopsAtTheLoss_WithoutThirdPlace()
    {
        var nation = MakeMiniNation();
        var result = RunAutumn(nation, new NationRosters(new AiRosterDeps()), 42).First();
        Assert.Contains(result.Matches, m => m.IsThirdPlace);

        var champion = KnockoutPlacement.PathOf(result.Matches, result.ChampionId);
        Assert.Equal(1, champion[^1].RoundsRemaining);   // 最後は決勝
        Assert.Equal(champion.Count, champion.Select(c => c.RoundsRemaining).Distinct().Count());

        var runnerUp = KnockoutPlacement.PathOf(result.Matches, result.PlacementIds[1]);
        Assert.Equal(1, runnerUp[^1].RoundsRemaining);   // 準優勝も決勝まで
        Assert.Equal(champion[^1].OpponentId, result.PlacementIds[1]);

        var fourth = KnockoutPlacement.PathOf(result.Matches, result.PlacementIds[3]);
        Assert.Equal(2, fourth[^1].RoundsRemaining);     // 準決勝で終わる（3位決定戦は数えない）

        var last = result.PlacementIds[^1];
        var lastPath = KnockoutPlacement.PathOf(result.Matches, last);
        Assert.Equal(lastPath.Count, lastPath.Select(c => c.RoundsRemaining).Distinct().Count());
        Assert.All(lastPath.Take(lastPath.Count - 1), c => Assert.NotEqual(0, c.RoundsRemaining));
    }

    /// <summary>1校ぶんの打ち直しの費用（地区大会15校前後で足りるか見積もる）。</summary>
    [Fact]
    public void Replay_Cost_IsReported()
    {
        var nation = MakeMiniNation(perPref: 32);
        var rosters = new NationRosters(new AiRosterDeps());
        var results = RunAutumn(nation, rosters, 42);
        var stats = new NationTournamentStats();
        var jobs = Pending(nation, results, stats);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        Replay(jobs, nation, rosters, stats);
        sw.Stop();

        var matches = jobs.Sum(j => j.Path.Count);
        _output.WriteLine($"{jobs.Count}校 {matches}試合 {sw.ElapsedMilliseconds}ms（1試合あたり {sw.ElapsedMilliseconds / (double)matches:F1}ms）");
        Assert.True(matches > 0);
    }
}
