using System.Linq;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Nation.Tournaments;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>AiTeamBuilder の先発選択（エース温存, issue #42）の検証。</summary>
public sealed class AiTeamBuilderStarterTests
{
    private static School MakeSchool(int id, double strength) => new()
    {
        Id = id, Name = $"校{id}", PrefectureId = 13, Strength = strength,
    };

    private static AceRestContext ForcedRest => new(Tier.G, RoundsRemaining: 3, MatchDay: 10, Ledger: null);

    private static readonly EnemyAiCoefficients AlwaysRest = new() { AceRestFloor = 1.0, AceRestCap = 1.0 };

    [Fact]
    public void NoAceRestContext_AlwaysStartsRankedAce()
    {
        var deps = new AiRosterDeps();
        var school = MakeSchool(1, 90);
        var roster = AiRosterFactory.Bootstrap(school, 1, deps);

        var team = AiTeamBuilder.Build(roster, school, 1, deps);

        var starter = team.BattingOrder[team.PitcherSlot];
        Assert.Equal(AceRestSelector.AceUniformNumber, starter.UniformNumber);
        Assert.DoesNotContain(team.Reserves, p => p.UniformNumber == AceRestSelector.AceUniformNumber);
    }

    [Fact]
    public void AceRestForced_BenchesAce_StartsNextPitcher()
    {
        var deps = new AiRosterDeps { EnemyAi = AlwaysRest };
        var school = MakeSchool(1, 90);   // S級＝ AceRestMinTier(既定3)のゲートを通る
        var roster = AiRosterFactory.Bootstrap(school, 1, deps);

        var team = AiTeamBuilder.Build(roster, school, 1, deps, aceRest: ForcedRest);

        var starter = team.BattingOrder[team.PitcherSlot];
        Assert.NotEqual(AceRestSelector.AceUniformNumber, starter.UniformNumber);
        Assert.Contains(team.Reserves, p => p.UniformNumber == AceRestSelector.AceUniformNumber);
    }

    [Fact]
    public void AceIdentity_KeepsSameJersey_WhetherStartingOrBenched()
    {
        var baseDeps = new AiRosterDeps();
        var school = MakeSchool(1, 90);
        var roster = AiRosterFactory.Bootstrap(school, 1, baseDeps);

        var teamAceStarts = AiTeamBuilder.Build(roster, school, 1, baseDeps);
        var aceWhenStarting = teamAceStarts.BattingOrder[teamAceStarts.PitcherSlot];

        var forcedDeps = baseDeps with { EnemyAi = AlwaysRest };
        var teamAceRests = AiTeamBuilder.Build(roster, school, 1, forcedDeps, aceRest: ForcedRest);
        var aceWhenBenched = teamAceRests.Reserves.First(p => p.UniformNumber == AceRestSelector.AceUniformNumber);

        // 温存の有無に関わらず、真のエースの背番号(1)とSourceId(同一個人)は不変＝台帳キー同定の安定性。
        Assert.Equal(aceWhenStarting.SourceId, aceWhenBenched.SourceId);
    }

    [Fact]
    public void BelowAceRestMinTier_IgnoresContext_StillStartsAce()
    {
        var deps = new AiRosterDeps
        {
            EnemyAi = AlwaysRest with { AceRestMinTier = 3 },
        };
        var school = MakeSchool(1, 45);   // Tier E(2) < AceRestMinTier(3)
        var roster = AiRosterFactory.Bootstrap(school, 1, deps);

        var team = AiTeamBuilder.Build(roster, school, 1, deps, aceRest: ForcedRest);

        var starter = team.BattingOrder[team.PitcherSlot];
        Assert.Equal(AceRestSelector.AceUniformNumber, starter.UniformNumber);
    }

    /// <summary>issue #191: 永続ロスター（3学年）は20人を大きく超えるため、打ち切りが無いと背番号21以降が
    /// 控えに混入する。ベンチ入り20人制（背番号1〜20）に収まることを検証する。</summary>
    [Fact]
    public void Build_CapsRosterAtTwentyUniformNumbers()
    {
        var deps = new AiRosterDeps();
        var school = MakeSchool(1, 70);
        var roster = AiRosterFactory.Bootstrap(school, 1, deps);   // 3学年ぶん＝20人を大きく超える母数

        var team = AiTeamBuilder.Build(roster, school, 1, deps);

        var all = team.BattingOrder.Concat(team.Reserves).ToList();
        Assert.All(all, p => Assert.InRange(p.UniformNumber, 1, 20));
        Assert.Equal(all.Count, all.Select(p => p.UniformNumber).Distinct().Count());
        Assert.Equal(20, all.Count + (team.StartingPitcher is null ? 0 : 1));
    }

    /// <summary>issue #2455: 背番号は大会の登録で固定。温存日でも、同じ選手は登録（エース先発日）の番号のまま
    /// ＝球数台帳キー (校ID, 背番号) が日によって動かない。</summary>
    [Fact]
    public void AceRestDay_KeepsRegisteredUniformNumbers()
    {
        var baseDeps = new AiRosterDeps();
        var forcedDeps = baseDeps with { EnemyAi = AlwaysRest };
        var checkedSchools = 0;
        for (var id = 1; id <= 20; id++)
        {
            var school = MakeSchool(id, 90);
            var roster = AiRosterFactory.Bootstrap(school, 1, baseDeps);
            var normal = AiTeamBuilder.Build(roster, school, 1, baseDeps);
            var rest = AiTeamBuilder.Build(roster, school, 1, forcedDeps, aceRest: ForcedRest);

            var reg = normal.BattingOrder.Concat(normal.Reserves).ToDictionary(p => p.SourceId, p => p.UniformNumber);
            var today = rest.BattingOrder.Concat(rest.Reserves).ToList();
            Assert.Equal(today.Count, today.Select(p => p.UniformNumber).Distinct().Count());
            foreach (var p in today.Where(p => reg.ContainsKey(p.SourceId)))
                Assert.Equal(reg[p.SourceId], p.UniformNumber);
            // 温存日の先発（二番手）も、登録の番号のまま台帳へ載る。
            var starter = rest.BattingOrder[rest.PitcherSlot];
            Assert.Equal(reg[starter.SourceId], starter.UniformNumber);
            checkedSchools++;
        }
        Assert.Equal(20, checkedSchools);
    }

    // ── 週の球数の上限（設計書05 §1.3・オーナー決定 2026-12-24）: 上限に達した投手は先発させない ──

    private const int Day = 10;
    private static readonly ModernRules Rules = new();

    /// <summary>先発（背番号・選手ID）。<paramref name="spent"/> の背番号は前日までに500球投げている。</summary>
    private static (int Number, int? Id) StarterWhenSpent(EnemyAiCoefficients ai, int year, params int[] spent)
    {
        var deps = new AiRosterDeps { EnemyAi = ai };
        var school = MakeSchool(1, 90);
        var ledger = new TournamentPitchLedger();
        foreach (var n in spent) ledger.Record(PitcherLedgerKey.ForOpponent(school.Id, n), 500, Day - 1);
        var team = AiTeamBuilder.Build(AiRosterFactory.Bootstrap(school, 1, deps), school, 1, deps, Rules, year,
            new AceRestContext(Tier.G, RoundsRemaining: 3, MatchDay: Day, Ledger: ledger));
        var starter = team.StartingPitcher ?? team.BattingOrder[team.PitcherSlot];   // DH の日は打順に投手が居ない
        return (starter.UniformNumber, starter.SourceId);
    }

    private static readonly EnemyAiCoefficients NeverRest = new() { AceRestFloor = 0.0, AceRestCap = 0.0 };

    [Fact]
    public void AceAtTheWeeklyLimit_DoesNotStart()
    {
        Assert.Equal(AceRestSelector.AceUniformNumber, StarterWhenSpent(NeverRest, 2026).Number);
        Assert.NotEqual(AceRestSelector.AceUniformNumber, StarterWhenSpent(NeverRest, 2026, AceRestSelector.AceUniformNumber).Number);
    }

    [Fact]
    public void RestDay_SkipsTheNextPitcherAtTheLimit_AndFallsBackToTheAce()
    {
        var second = StarterWhenSpent(AlwaysRest, 2026);
        var third = StarterWhenSpent(AlwaysRest, 2026, second.Number);
        Assert.NotEqual(second.Id, third.Id);
        Assert.NotEqual(AceRestSelector.AceUniformNumber, third.Number);

        // 控えが全員上限なら、温存をやめてエースが投げる
        var others = Enumerable.Range(2, AiUniformNumbers.BenchSize - 1).ToArray();
        Assert.Equal(AceRestSelector.AceUniformNumber, StarterWhenSpent(AlwaysRest, 2026, others).Number);
    }

    [Fact]
    public void EveryoneAtTheLimit_OrBeforeTheRule_KeepsTheOriginalChoice()
    {
        var all = Enumerable.Range(1, AiUniformNumbers.BenchSize).ToArray();
        Assert.Equal(AceRestSelector.AceUniformNumber, StarterWhenSpent(NeverRest, 2026, all).Number);
        Assert.Equal(AceRestSelector.AceUniformNumber, StarterWhenSpent(NeverRest, 2019, all).Number);   // 球数制限の前の年代
    }
}
