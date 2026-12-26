using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>
/// センバツの21世紀枠（issue #1866・オーナー決定2026-12-01/02）。候補の推薦条件（県の参加校数で32/16を切る・
/// 甲子園に未出場か10年以上出ていない）と、重み付き抽選（公立・遠ざかった年数・県大会の順位）を検証する。
/// </summary>
public sealed class CenturyBerthSelectionTests
{
    private static readonly SenbatsuBerths Berths = new();
    private static readonly IReadOnlyDictionary<string, IReadOnlyList<School>> EmptyPlacements
        = new Dictionary<string, IReadOnlyList<School>>();

    private static School Sch(int id, Establishment est = Establishment.Public, int prefectureId = 0)
        => new() { Id = id, Name = $"校{id}", PrefectureId = prefectureId, Establishment = est };

    /// <summary>9つの地区（21世紀枠の選考単位）を1県ずつ。関東と東京は同じ地区。</summary>
    private static readonly string[] Regions =
        { "hokkaido", "tohoku", "kanto", "tokai", "hokushinetsu", "kinki", "chugoku", "shikoku", "kyushu" };

    // ===== 推薦条件: 参加校数の境目（128校／129校・2013年以降の実際の運用） =====

    [Fact]
    public void MeetsRankThreshold_At128Entrants_UsesSmallPrefectureLine()
    {
        // 128校は「上回る」ではない＝ベスト16基準のまま。32位は対象外。
        var c = new CenturyCandidate(Sch(1), 32, 128);
        Assert.False(SenbatsuSelection.MeetsRankThreshold(c, Berths.Century));
        var c16 = new CenturyCandidate(Sch(2), 16, 128);
        Assert.True(SenbatsuSelection.MeetsRankThreshold(c16, Berths.Century));
    }

    [Fact]
    public void MeetsRankThreshold_At129Entrants_UsesLargePrefectureLine()
    {
        // 129校は128を上回る＝ベスト32基準。32位も対象。
        var c32 = new CenturyCandidate(Sch(1), 32, 129);
        Assert.True(SenbatsuSelection.MeetsRankThreshold(c32, Berths.Century));
        var c33 = new CenturyCandidate(Sch(2), 33, 129);
        Assert.False(SenbatsuSelection.MeetsRankThreshold(c33, Berths.Century));
    }

    [Fact]
    public void MeetsRankThreshold_SmallPrefecture_Top16Only()
    {
        Assert.True(SenbatsuSelection.MeetsRankThreshold(new CenturyCandidate(Sch(1), 16, 50), Berths.Century));
        Assert.False(SenbatsuSelection.MeetsRankThreshold(new CenturyCandidate(Sch(2), 17, 50), Berths.Century));
    }

    // ===== 推薦条件: 甲子園に未出場か10年以上出ていない（オーナー決定2026-12-01） =====

    [Fact]
    public void MeetsAwayCondition_NoRecords_TreatedAsNeverAppeared_IsEligible()
        => Assert.True(SenbatsuSelection.MeetsAwayCondition(1, null, 2026, Berths.Century));

    [Fact]
    public void MeetsAwayCondition_RecentAppearance_IsIneligible()
    {
        var records = new SchoolRecordBook();
        records.RecordKoshienAppearance(1, KoshienKind.Summer, 2020);
        Assert.False(SenbatsuSelection.MeetsAwayCondition(1, records, 2026, Berths.Century)); // 6年＜10年
    }

    [Fact]
    public void MeetsAwayCondition_ExactlyTenYearsAway_IsEligible()
    {
        var records = new SchoolRecordBook();
        records.RecordKoshienAppearance(1, KoshienKind.Spring, 2016);
        Assert.True(SenbatsuSelection.MeetsAwayCondition(1, records, 2026, Berths.Century)); // ちょうど10年
    }

    [Fact]
    public void MeetsAwayCondition_UsesMoreRecentOfSummerOrSpring()
    {
        var records = new SchoolRecordBook();
        records.RecordKoshienAppearance(1, KoshienKind.Summer, 2010);
        records.RecordKoshienAppearance(1, KoshienKind.Spring, 2022);   // より最近
        Assert.False(SenbatsuSelection.MeetsAwayCondition(1, records, 2026, Berths.Century)); // 4年＜10年
    }

    // ===== 抽選本体 =====

    [Fact]
    public void Select_Century_AddsOnlyEligibleCandidates()
    {
        var berths = Berths with { GeneralByRegion = new Dictionary<string, int>(), KantoTokyoShared = 0 };
        // 1〜16位は対象、17〜20位は対象外（ベスト16基準・20校の県）。地区の違う2県に同じ並びの学校を置く。
        var candidates = Enumerable.Range(1, 20)
            .SelectMany(i => new[]
            {
                new CenturyCandidate(Sch(i, prefectureId: 1), i, 20, "tohoku"),
                new CenturyCandidate(Sch(100 + i, prefectureId: 2), i, 20, "kinki"),
            })
            .ToList();
        var field = SenbatsuSelection.Select(
            EmptyPlacements, berths, null, null, candidates, null, 2026, new Xoshiro256Random(1));
        Assert.Equal(berths.Century.Count, field.Count);
        Assert.All(field, s => Assert.InRange(s.Id % 100, 1, 16));
    }

    [Fact]
    public void Select_Century_ExcludesSchoolsAlreadyInGeneralSelection()
    {
        var placements = new Dictionary<string, IReadOnlyList<School>> { ["kanto"] = new List<School> { Sch(100) } };
        var berths = Berths with { GeneralByRegion = new Dictionary<string, int> { ["kanto"] = 1 }, KantoTokyoShared = 0 };
        var candidates = new List<CenturyCandidate> { new(Sch(100), 1, 16), new(Sch(101), 2, 16) };
        var field = SenbatsuSelection.Select(
            placements, berths, null, null, candidates, null, 2026, new Xoshiro256Random(1));
        // 100は一般選考で既に入っているので21世紀枠は101だけ＝重複して2回取られない。
        Assert.Equal(new[] { 100, 101 }, field.Select(s => s.Id).OrderBy(x => x));
    }

    [Fact]
    public void Select_Century_WithoutEligibleCandidates_AddsNone()
    {
        var berths = Berths with { GeneralByRegion = new Dictionary<string, int>(), KantoTokyoShared = 0 };
        var candidates = new List<CenturyCandidate> { new(Sch(1), 20, 20) };   // 20位 > 16（ベスト16基準）
        var field = SenbatsuSelection.Select(
            EmptyPlacements, berths, null, null, candidates, null, 2026, new Xoshiro256Random(1));
        Assert.Empty(field);
    }

    [Fact]
    public void Select_Century_FewerEligibleThanCount_TakesAllEligible()
    {
        var berths = Berths with { GeneralByRegion = new Dictionary<string, int>(), KantoTokyoShared = 0 };
        var candidates = new List<CenturyCandidate> { new(Sch(1), 1, 16) };   // 候補1校だけ（枠は2）
        var field = SenbatsuSelection.Select(
            EmptyPlacements, berths, null, null, candidates, null, 2026, new Xoshiro256Random(1));
        Assert.Equal(new[] { 1 }, field.Select(s => s.Id));
    }

    [Fact]
    public void Select_Century_IsDeterministic()
    {
        var berths = Berths with { GeneralByRegion = new Dictionary<string, int>(), KantoTokyoShared = 0 };
        var candidates = Enumerable.Range(1, 30)
            .Select(i => new CenturyCandidate(Sch(i, prefectureId: i % 9), (i % 16) + 1, 16, Regions[i % 9])).ToList();
        var a = SenbatsuSelection.Select(EmptyPlacements, berths, null, null, candidates, null, 2026, new Xoshiro256Random(99))
            .Select(s => s.Id).ToList();
        var b = SenbatsuSelection.Select(EmptyPlacements, berths, null, null, candidates, null, 2026, new Xoshiro256Random(99))
            .Select(s => s.Id).ToList();
        Assert.Equal(a, b);
    }

    [Fact]
    public void Select_Century_ManagerSchool_CanBeSelected_WhenItIsTheOnlyEligibleCandidate()
    {
        // 自校（校ID=-1想定）も候補の対象（オーナー決定2026-12-01「自校も候補になる」）。
        var berths = Berths with
        {
            GeneralByRegion = new Dictionary<string, int>(), KantoTokyoShared = 0,
            Century = Berths.Century with { Count = 1 },
        };
        var candidates = new List<CenturyCandidate> { new(Sch(-1), 1, 16) };
        var field = SenbatsuSelection.Select(
            EmptyPlacements, berths, null, null, candidates, null, 2026, new Xoshiro256Random(5));
        Assert.Contains(-1, field.Select(s => s.Id));
    }

    [Fact]
    public void Select_WithoutCenturyRng_SkipsCenturySelection_EvenWithCandidates()
    {
        // centuryRng を渡さなければ21世紀枠は非採用のまま（既存呼び出し側の後方互換）。
        var candidates = new List<CenturyCandidate> { new(Sch(1), 1, 16) };
        var field = SenbatsuSelection.Select(EmptyPlacements, Berths, null, null, candidates);
        Assert.Empty(field);
    }

    // ===== 3段階（県で1校→地区で1校→人数ぶん・issue #2183） =====

    /// <summary>47県ぶんの候補（県ごとに16校・地区は data/prefectures.yaml と同じ数え方）。</summary>
    private static List<CenturyCandidate> NationwideCandidates()
    {
        var regionOfPref = new List<string>();
        void Add(string region, int n) { for (var i = 0; i < n; i++) regionOfPref.Add(region); }
        Add("hokkaido", 1); Add("tohoku", 6); Add("kanto", 7); Add("tokyo", 1); Add("hokushinetsu", 5);
        Add("tokai", 4); Add("kinki", 6); Add("chugoku", 5); Add("shikoku", 4); Add("kyushu", 8);
        var list = new List<CenturyCandidate>();
        for (var p = 0; p < regionOfPref.Count; p++)
            for (var rank = 1; rank <= 16; rank++)
                list.Add(new CenturyCandidate(Sch(p * 100 + rank, prefectureId: p), rank, 64, regionOfPref[p]));
        return list;
    }

    private static readonly SenbatsuBerths CenturyOnly = Berths with
    {
        GeneralByRegion = new Dictionary<string, int>(), KantoTokyoShared = 0,
    };

    [Fact]
    public void Select_Century_NeverTwoFromTheSamePrefectureOrDistrict()
    {
        var candidates = NationwideCandidates();
        var regionOf = candidates.ToDictionary(c => c.School.Id, c => SenbatsuSelection.CenturyDistrictOf(c.Region));
        var prefOf = candidates.ToDictionary(c => c.School.Id, c => c.School.PrefectureId);
        for (ulong seed = 1; seed <= 300; seed++)
        {
            var field = SenbatsuSelection.Select(
                EmptyPlacements, CenturyOnly, null, null, candidates, null, 2026, new Xoshiro256Random(seed));
            Assert.Equal(CenturyOnly.Century.Count, field.Count);
            Assert.Equal(field.Count, field.Select(s => prefOf[s.Id]).Distinct().Count());
            Assert.Equal(field.Count, field.Select(s => regionOf[s.Id]).Distinct().Count());
        }
    }

    [Fact]
    public void Select_Century_KantoAndTokyo_AreOneDistrict()
    {
        // 関東の1県と東京だけに候補がある＝同じ地区なので、枠が2でも選ばれるのは1校。
        var candidates = new List<CenturyCandidate>
        {
            new(Sch(1, prefectureId: 1), 1, 64, "kanto"),
            new(Sch(2, prefectureId: 2), 1, 64, "tokyo"),
        };
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var field = SenbatsuSelection.Select(
                EmptyPlacements, CenturyOnly, null, null, candidates, null, 2026, new Xoshiro256Random(seed));
            Assert.Single(field);
        }
    }

    [Fact]
    public void Select_Century_PrefectureWithoutEligibleSchool_NominatesNone()
    {
        // 県1は推薦ラインの外（20位・ベスト16基準）だけ＝推薦なし。地区の違う県2の1校だけが残る。
        var candidates = new List<CenturyCandidate>
        {
            new(Sch(1, prefectureId: 1), 20, 20, "tohoku"),
            new(Sch(2, prefectureId: 2), 1, 20, "kinki"),
        };
        var field = SenbatsuSelection.Select(
            EmptyPlacements, CenturyOnly, null, null, candidates, null, 2026, new Xoshiro256Random(3));
        Assert.Equal(new[] { 2 }, field.Select(s => s.Id));
    }

    [Fact]
    public void Select_Century_EveryDistrictGetsPickedOverManyYears()
    {
        // 9地区すべてが、どこかの年で選ばれる（偏って一度も選ばれない地区が無い）。
        var candidates = NationwideCandidates();
        var regionOf = candidates.ToDictionary(c => c.School.Id, c => SenbatsuSelection.CenturyDistrictOf(c.Region));
        var counts = new Dictionary<string, int>();
        for (ulong seed = 1; seed <= 900; seed++)
            foreach (var s in SenbatsuSelection.Select(
                         EmptyPlacements, CenturyOnly, null, null, candidates, null, 2026, new Xoshiro256Random(seed)))
                counts[regionOf[s.Id]] = counts.GetValueOrDefault(regionOf[s.Id]) + 1;
        Assert.Equal(9, counts.Count);
        // 9地区から2校＝地区あたり 900×2/9＝200 回前後（重みが全校同じなので一様）。
        Assert.All(counts.Values, n => Assert.InRange(n, 140, 260));
    }
    // ===== 重み付き抽選の重み（公立・遠ざかった年数・県大会の順位。issue #3090）=====
    // 同じ県に条件だけが違う2校を置き（枠は1）、数千シードの当選比を重みの比と比べる。
    // 既定係数: 未出場・1位の公立 = 1 + 1(公立) + 30×0.08(年数) + 1(順位) = 5.4。

    private const int WeightTrials = 4000;

    /// <summary>校1（a）が選ばれた割合。a・b は同じ県・同じ地区の候補。</summary>
    private static double WinRateOfFirst(
        CenturyCandidate a, CenturyCandidate b, SchoolRecordBook? records, CenturyBerthCoefficients coeff)
    {
        var berths = CenturyOnly with { Century = coeff with { Count = 1 } };
        var candidates = new List<CenturyCandidate> { a, b };
        var wins = 0;
        for (ulong seed = 1; seed <= WeightTrials; seed++)
        {
            var field = SenbatsuSelection.Select(
                EmptyPlacements, berths, null, null, candidates, records, 2026, new Xoshiro256Random(seed));
            Assert.Single(field);
            if (field[0].Id == a.School.Id) wins++;
        }
        return wins / (double)WeightTrials;
    }

    private static CenturyCandidate Cand(int id, Establishment est = Establishment.Public, int placement = 1)
        => new(Sch(id, est, prefectureId: 1), placement, 64, "kanto");

    /// <summary>二項分布の揺れ（4σ）ぶんの許容。</summary>
    private static double Tolerance(double p) => 4 * System.Math.Sqrt(p * (1 - p) / WeightTrials);

    private static void AssertRate(double expected, double actual)
        => Assert.InRange(actual, expected - Tolerance(expected), expected + Tolerance(expected));

    private static SchoolRecordBook AppearedIn(int schoolId, int year)
    {
        var book = new SchoolRecordBook();
        book.RecordKoshienAppearance(schoolId, KoshienKind.Summer, year);
        return book;
    }

    private static readonly CenturyBerthCoefficients Default = new();

    [Fact]
    public void Weight_PublicVsPrivate_FollowsPublicBonus()
    {
        var rate = WinRateOfFirst(Cand(1), Cand(2, Establishment.Private), null, Default);
        AssertRate(5.4 / (5.4 + 4.4), rate);
    }

    [Fact]
    public void Weight_NeverAppearedVsFifteenYearsAway_FollowsYearsAwayWeight()
    {
        // 未出場（30年相当＝2.4）対 15年ぶり（1.2）。
        var rate = WinRateOfFirst(Cand(1), Cand(2), AppearedIn(2, 2026 - 15), Default);
        AssertRate(5.4 / (5.4 + 4.2), rate);
    }

    [Fact]
    public void Weight_FirstVsSixteenthPlace_FollowsRankWeight()
    {
        // 参加校64＝ベスト16が線。16位の順位の係数は 1 - 15/16。
        var rate = WinRateOfFirst(Cand(1), Cand(2, placement: 16), null, Default);
        AssertRate(5.4 / (5.4 + 4.4 + 1.0 / 16), rate);
    }

    [Fact]
    public void Weight_ZeroingEachCoefficient_MakesItEvenOdds()
    {
        AssertRate(0.5, WinRateOfFirst(Cand(1), Cand(2, Establishment.Private), null, Default with { PublicBonus = 0 }));
        AssertRate(0.5, WinRateOfFirst(Cand(1), Cand(2), AppearedIn(2, 2026 - 15), Default with { YearsAwayWeight = 0 }));
        AssertRate(0.5, WinRateOfFirst(Cand(1), Cand(2, placement: 16), null, Default with { RankWeight = 0 }));
    }
}
