using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>
/// 相手校の投手陣の型（issue #3562）。以前はどの学校もエースと2番手の力がほぼ同じで、先発をKOする旨みが無かった。
/// </summary>
public sealed class AiPitchingStaffTests
{
    private static readonly AiRosterDeps Deps = new() { SeedMix = 5UL };

    private static School SchoolOf(int id, double strength, SchoolStyle style = SchoolStyle.Standard)
        => new() { Id = id, Name = "校" + id, PrefectureId = 1, Strength = strength, Fame = 50, Style = style };

    private static double Lv(Player p) => p.Pitching.ReliefScore() / 4.0;

    /// <summary>投手の力の順（エース・2番手・3番手…）。野手のほうが投げられるチームもあるので全員で並べる。</summary>
    private static double[] Ranked(Team t) => t.BattingOrder.Concat(t.Reserves).Select(Lv).OrderByDescending(x => x).ToArray();

    private static double Median(IEnumerable<double> x) { var l = x.OrderBy(v => v).ToList(); return l[l.Count / 2]; }

    // ── 型の決め方 ──

    [Fact]
    public void Type_SplitsWeakerSchools_As15_60_25()
    {
        // 校風は全国の生成と同じくらいの割合（約1割が豪腕依存）で混ぜる
        var types = Enumerable.Range(1, 4000).Select(id => AiPitchingStaff.TypeFor(
            SchoolOf(id, 30 + id % 40, id % 10 == 0 ? SchoolStyle.AceDependent : SchoolStyle.Standard), Deps)).ToList();
        double Share(PitchingStaffType t) => 100.0 * types.Count(x => x == t) / types.Count;
        Assert.InRange(Share(PitchingStaffType.OneMan), 13.0, 17.0);
        Assert.InRange(Share(PitchingStaffType.Standard), 57.0, 63.0);
        Assert.InRange(Share(PitchingStaffType.TwinAces), 22.5, 27.5);
        Assert.Equal(0.0, Share(PitchingStaffType.Deep));
    }

    [Theory]
    [InlineData(35.0)]
    [InlineData(55.0)]
    [InlineData(75.0)]
    [InlineData(92.0)]
    public void Type_IsAlwaysOneMan_ForAceDependentSchools(double strength)
        => Assert.All(Enumerable.Range(1, 50), id =>
            Assert.Equal(PitchingStaffType.OneMan, AiPitchingStaff.TypeFor(SchoolOf(id, strength, SchoolStyle.AceDependent), Deps)));

    [Fact]
    public void Type_IsDeep_ForStrongSchools_AndStaysTheSameThroughAGame()
    {
        Assert.All(Enumerable.Range(1, 50), id => Assert.Equal(PitchingStaffType.Deep, AiPitchingStaff.TypeFor(SchoolOf(id, 70.0), Deps)));
        // 同じゲームなら、強さが少し動いても型は変わらない。別のゲーム（母種）では変わる
        Assert.All(Enumerable.Range(1, 200), id => Assert.Equal(AiPitchingStaff.TypeFor(SchoolOf(id, 45.0), Deps), AiPitchingStaff.TypeFor(SchoolOf(id, 62.0), Deps)));
        var other = Deps with { SeedMix = 6UL };
        Assert.Contains(Enumerable.Range(1, 200), id => AiPitchingStaff.TypeFor(SchoolOf(id, 45.0), Deps) != AiPitchingStaff.TypeFor(SchoolOf(id, 45.0), other));
    }

    // ── 伸びの配り直し ──

    private static List<(AiPlayer, double, int)> Staff(params (double Score, int Growth)[] xs)
        => xs.Select((x, i) => (new AiPlayer(i + 1, 1, new int[9], PhenomType.None, 3, new Player()), x.Score, x.Growth)).ToList();

    private static double[] After(List<(AiPlayer P, double Score, int Growth)> staff, IReadOnlyDictionary<AiPlayer, int> change)
        => staff.Select(s => s.Score + s.Growth + change.GetValueOrDefault(s.P)).ToArray();

    [Fact]
    public void Redistribute_MakesTheGap_ByRaisingTheAceAndHoldingTheOthers()
    {
        var staff = Staff((50, 5), (49, 5), (47, 5), (44, 5));
        var change = AiPitchingStaff.Redistribute(staff, PitchingStaffType.Standard, gap: 10, aceGrowthFactor: 2.0, aceShare: 0.4);
        var after = After(staff, change);
        Assert.Equal(10.0, after[0] - after[1], 9);
        Assert.True(change[staff[0].Item1] > 0);
        // ほかの投手は同じだけ減る＝控えどうしの順番も差も変わらない
        Assert.Equal(2.0, after[1] - after[2], 9);
        Assert.Equal(3.0, after[2] - after[3], 9);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.4)]
    [InlineData(1.0)]
    public void Redistribute_NeverTakesMoreThanTheYearsGrowth(double aceShare)
    {
        var staff = Staff((50, 4), (50, 4), (50, 1), (30, 0));
        var change = AiPitchingStaff.Redistribute(staff, PitchingStaffType.OneMan, gap: 60, aceGrowthFactor: 2.0, aceShare: aceShare);
        Assert.All(staff, s => Assert.True(s.Item3 + change.GetValueOrDefault(s.Item1) >= 0, "いまの能力を下げている"));
        Assert.True(change[staff[0].Item1] <= 8, "エースに足せる上限を超えている");
    }

    [Fact]
    public void Redistribute_DoesNothing_WhenTheGapIsAlreadyThere_OrTheStaffIsDeep()
    {
        Assert.Empty(AiPitchingStaff.Redistribute(Staff((62, 0), (50, 0), (48, 0)), PitchingStaffType.Standard, 10, 2.0));
        Assert.Empty(AiPitchingStaff.Redistribute(Staff((50, 5), (50, 5), (50, 5)), PitchingStaffType.Deep, 10, 2.0));
    }

    [Fact]
    public void Redistribute_KeepsTwinAcesTogether_AndDropsTheThird()
    {
        var staff = Staff((56, 5), (50, 5), (49, 5), (48, 5));
        var after = After(staff, AiPitchingStaff.Redistribute(staff, PitchingStaffType.TwinAces, gap: 8, aceGrowthFactor: 2.0, aceShare: 0.4, twinAcesWithin: 3.0));
        Assert.InRange(after[0] - after[1], 0.0, 3.0);
        Assert.True(after[1] - after[2] >= 7.5, $"2人目と3人目の差 {after[1] - after[2]}");
    }

    // ── 実際の名簿 ──

    /// <summary>生成した直後・4年たった夏・3年が抜けた秋のどれでも、型の差が付いている。総合は学校の強さのまま。</summary>
    [Theory]
    [InlineData(PitchingStaffType.Standard, 45.0)]
    [InlineData(PitchingStaffType.Standard, 63.0)]
    [InlineData(PitchingStaffType.OneMan, 45.0)]
    [InlineData(PitchingStaffType.OneMan, 63.0)]
    [InlineData(PitchingStaffType.OneMan, 77.0)]
    [InlineData(PitchingStaffType.TwinAces, 45.0)]
    [InlineData(PitchingStaffType.TwinAces, 63.0)]
    public void Rosters_ShowTheirType_InSummerAndInTheNewTeam(PitchingStaffType type, double strength)
    {
        var style = strength >= 70 ? SchoolStyle.AceDependent : SchoolStyle.Standard;
        var schools = Enumerable.Range(1, 2000).Select(id => SchoolOf(id, strength, style)).Where(s => AiPitchingStaff.TypeFor(s, Deps) == type).Take(40).ToList();
        var byId = schools.ToDictionary(s => s.Id);
        var rosters = new NationRosters(Deps);
        rosters.BootstrapAll(schools, 1);
        Check("生成した夏", 1, strength);
        for (var y = 2; y <= 4; y++) rosters.AdvanceYearAll(schools, y);
        Check("4年目の夏", 4, strength);
        rosters.RetireGraduatesAll();
        rosters.ApplyGrowthNodeExisting(AiGrowthNode.Summer, id => byId[id], 4);
        Check("4年目の秋", 4, null);

        void Check(string when, int year, double? overall)
        {
            var teams = schools.Select(s => rosters.PeekTeamFor(s, year)).ToList();
            var r = teams.Select(Ranked).ToList();
            double first = Median(r.Select(x => x[0] - x[1])), second = Median(r.Select(x => x[1] - x[2]));
            var label = $"{when}・強さ{strength}・{type}: 1-2番の差 {first:F1} 2-3番の差 {second:F1}";
            switch (type)
            {
                case PitchingStaffType.OneMan: Assert.True(first is >= 13.0 and <= 21.0, label); break;
                case PitchingStaffType.Standard: Assert.True(first is >= 6.0 and <= 13.0, label); break;
                default: Assert.True(first <= 4.5 && second >= 5.0, label); break;
            }
            if (overall is not { } target) return;
            var mean = teams.Average(t => ScoutedTeamProfile.Compute(t, Deps.TeamStrength).Overall);
            Assert.True(Math.Abs(mean - target) < 1.0, $"{label} 総合 {mean:F1}");
        }
    }

    /// <summary>節目（夏・秋・冬・4月）を通る実際の暦でも、年が明けた夏に差が重なって広がらない。</summary>
    [Fact]
    public void CalendarGrowth_DoesNotStackTheGapYearAfterYear()
    {
        var schools = Enumerable.Range(1, 400).Select(id => SchoolOf(id, 52.0)).Where(s => AiPitchingStaff.TypeFor(s, Deps) == PitchingStaffType.Standard).Take(40).ToList();
        var byId = schools.ToDictionary(s => s.Id);
        var rosters = new NationRosters(Deps);
        rosters.BootstrapAll(schools, 1);
        for (var y = 1; y <= 5; y++)
        {
            var gap = Median(schools.Select(s => Ranked(rosters.PeekTeamFor(s, y))).Select(x => x[0] - x[1]));
            Assert.True(gap is >= 7.0 and <= 13.0, $"{y}年目の夏の差 {gap:F1}");
            rosters.RetireGraduatesAll();
            foreach (var node in new[] { AiGrowthNode.Summer, AiGrowthNode.Autumn, AiGrowthNode.Winter }) rosters.ApplyGrowthNodeExisting(node, id => byId[id], y);
            rosters.BeginExistingYear(id => byId[id], y + 1);
        }
    }

    /// <summary>
    /// 先発をKOする旨み: ふつうの学校とワンマンの学校では、出てきたばかりの2番手（1〜2巡目）のほうが、3巡目で疲れたエースより打たれる。
    /// 以前は逆だった（Dの学校で9回あたり 3.81→3.36）。同じ相手に、エースと2番手をそれぞれ交代なしで投げさせて比べる。
    /// </summary>
    [Fact]
    [Trait("Category", "Heavy")]
    public void KnockingOutTheAce_MakesTheTeamEasierToHit()
    {
        const int games = 40;
        var schools = new[] { 45.0, 55.0, 65.0 }.SelectMany((strength, k) => Enumerable.Range(1 + k * 1000, 400).Select(id => SchoolOf(id, strength)))
            .GroupBy(s => (s.Strength, Type: AiPitchingStaff.TypeFor(s, Deps)))
            .Where(g => g.Key.Type is PitchingStaffType.Standard or PitchingStaffType.OneMan)
            .SelectMany(g => g.Take(20)).ToList();
        var rosters = new NationRosters(Deps);
        rosters.BootstrapAll(schools, 1);
        var ctx = new GameContext();
        var totals = new (long Runs, long Outs)[schools.Count, 2];   // [学校, 0=3巡目のエース・1=1〜2巡目の2番手]
        System.Threading.Tasks.Parallel.For(0, schools.Count, i =>
        {
            // 相手は同じ強さの隣の学校（采配・交代なし）
            var opponent = rosters.PeekTeamFor(schools.Where(s => s.Strength == schools[i].Strength && s != schools[i]).ElementAt(i % 19), 1) with { Tactics = null, Reserves = Array.Empty<Player>() };
            var team = rosters.PeekTeamFor(schools[i], 1) with { Tactics = null };
            var pitchers = new[] { team.BattingOrder[team.PitcherSlot], team.Reserves.OrderByDescending(Lv).First() };
            for (var k = 0; k < 2; k++)
                for (var n = 0; n < games; n++)
                {
                    var order = team.BattingOrder.ToArray();
                    order[team.PitcherSlot] = pitchers[k];
                    var result = GameEngine.Play(opponent, team with { BattingOrder = order, Reserves = Array.Empty<Player>() }, ctx, new Xoshiro256Random((ulong)(i * 1000 + n)));
                    var faced = 0;
                    foreach (var e in result.Log.Where(e => e.IsTop && e.PitcherSourceId == pitchers[k].SourceId))
                    {
                        var round = faced++ / 9;
                        if (k == 0 ? round != 2 : round > 1) continue;
                        totals[i, k].Runs += e.RunsScored;
                        totals[i, k].Outs += e.OutsThisPa;
                    }
                }
        });
        double Ra(int k) => 27.0 * Enumerable.Range(0, schools.Count).Sum(i => totals[i, k].Runs) / Enumerable.Range(0, schools.Count).Sum(i => totals[i, k].Outs);
        Assert.True(Ra(1) > Ra(0) + 0.3, $"9回あたりの失点: 3巡目のエース {Ra(0):F2}・出てきた2番手 {Ra(1):F2}（{schools.Count}校）");
    }
}
