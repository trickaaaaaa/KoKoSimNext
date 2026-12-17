using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>地区予選の進出数を、県の合計から地区の学校数で按分する（issue #1819）。</summary>
public sealed class DistrictAdvanceTests
{
    [Theory]
    [InlineData(23, new[] { 10, 30, 20, 30, 25 })]
    [InlineData(40, new[] { 50, 50, 60, 40 })]
    [InlineData(3, new[] { 5, 5, 5, 5, 5 })]      // 合計が地区数より少ない
    [InlineData(100, new[] { 3, 4, 0, 2 })]       // 合計が学校数より多い＝全校
    public void Allocate_SumsToTheTotal_WithinEachDistrictsSchools(int total, int[] sizes)
    {
        var a = DistrictAdvance.Allocate(total, sizes);
        Assert.Equal(System.Math.Min(total, sizes.Sum()), a.Sum());
        for (var i = 0; i < sizes.Length; i++) Assert.InRange(a[i], 0, sizes[i]);
    }

    [Fact]
    public void Allocate_GivesEveryDistrictWithSchoolsAtLeastOne_WhenTheTotalAllows()
    {
        var a = DistrictAdvance.Allocate(20, new[] { 2, 60, 60, 60 });
        Assert.All(a, x => Assert.True(x >= 1));
    }

    [Fact]
    public void Allocate_IsProportionalToSchoolCounts()
    {
        // 岡山の秋（東部9・西部8・北部3＝20）と同じ比の学校数なら、実在どおりに配る。
        Assert.Equal(new[] { 9, 8, 3 }, DistrictAdvance.Allocate(20, new[] { 45, 40, 15 }));
    }

    [Fact]
    public void Allocate_SharesTheRestByRemainingSchools_WhenManyTinyDistrictsTakeTheFirstSlots()
    {
        // 1校ずつ配ると残り12校。残りの学校数（0×6・19・73）に比例して配る＝20校の地区が1校に削られない（issue #2363）。
        var a = DistrictAdvance.Allocate(20, new[] { 1, 1, 1, 1, 1, 1, 20, 74 });
        Assert.Equal(20, a.Sum());
        Assert.Equal(new[] { 1, 1, 1, 1, 1, 1 }, a.Take(6));
        Assert.Equal(new[] { 3, 11 }, a.Skip(6));
        Assert.True(a[6] >= 2);
    }

    [Fact]
    public void GroupSplit_WithAdvanceTotal_SendsExactlyTheTotal()
    {
        var schools = Enumerable.Range(0, 60).Select(i => new School { Id = i, Name = $"校{i}", PrefectureId = 0, Strength = 40 + i % 30 }).ToList();
        var stage = new StageFormat
        {
            Type = StageType.GroupSplit, Groups = 3, Grouping = GroupingMode.Geographic,
            Child = new ChildStage(StageType.Knockout, null, null), AdvanceTotal = 20,
        };
        var advancers = GroupSplit.Run(schools, stage, new NationCoefficients(), new Xoshiro256Random(5),
            districtOf: s => s.Id < 30 ? 0 : s.Id < 50 ? 1 : 2);
        Assert.Equal(20, advancers.Count);
        Assert.Equal(new[] { 10, 7, 3 }, new[] { advancers.Count(s => s.Id < 30), advancers.Count(s => s.Id is >= 30 and < 50), advancers.Count(s => s.Id >= 50) });
    }

    [Fact]
    public void DistrictParser_ReadsAdvanceTotal_AndAllocatesByDistrictSize()
    {
        const string yaml = @"pref: okayama
districts: [東部, 西部, 北部]
district_assignment: geographic
stages:
  - name: 地区予選
    type: group_split
    groups: 3
    grouping: geographic
    child:
      type: knockout
    advance_total: 20
  - name: 県大会
    type: knockout
";
        var rule = PrefFormatDistrictParser.ParseRule(yaml);
        Assert.Equal(3, rule.Districts);
        Assert.Equal(20, rule.AdvanceTotal);
        Assert.Equal(9, rule.AdvanceOf(0, new[] { 45, 40, 15 }));
        Assert.Equal(3, rule.AdvanceOf(2, new[] { 45, 40, 15 }));
    }

    [Fact]
    public void Generator_GivesTokyoSchoolsTheSummerEastWestDistrict()
    {
        var plan = new Dictionary<int, int> { [SummerRegions.TokyoId] = 2 };
        var nation = NationGenerator.Generate(new SchoolNameVocab(), new NationCoefficients(), new Xoshiro256Random(2026), plan);
        var tokyo = nation.Schools.Where(s => s.PrefectureId == SummerRegions.TokyoId).ToList();
        Assert.NotEmpty(tokyo);
        Assert.All(tokyo, s => Assert.Equal(s.Id % 2, s.DistrictId));
        Assert.All(tokyo, s => Assert.Equal(SummerRegions.SplitOf(s), s.DistrictId));
    }
}
