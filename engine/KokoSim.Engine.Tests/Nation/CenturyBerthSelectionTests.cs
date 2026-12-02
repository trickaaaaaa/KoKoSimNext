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

    private static School Sch(int id, Establishment est = Establishment.Public)
        => new() { Id = id, Name = $"校{id}", PrefectureId = 0, Establishment = est };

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
        // 1〜16位は対象、17〜20位は対象外（ベスト16基準・20校の県）。
        var candidates = Enumerable.Range(1, 20).Select(i => new CenturyCandidate(Sch(i), i, 20)).ToList();
        var field = SenbatsuSelection.Select(
            EmptyPlacements, berths, null, null, candidates, null, 2026, new Xoshiro256Random(1));
        Assert.Equal(berths.Century.Count, field.Count);
        Assert.All(field, s => Assert.InRange(s.Id, 1, 16));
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
        var candidates = Enumerable.Range(1, 30).Select(i => new CenturyCandidate(Sch(i), (i % 16) + 1, 16)).ToList();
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
}
