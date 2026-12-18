using System.Collections.Generic;
using KokoSim.Engine.Nation.Tournaments;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>秋季県大会への夏の代表校の推薦（issue #2382）。東京だけ東・西の2校、ほかの県は1校のまま。</summary>
public sealed class SummerSeedRecommendationTests
{
    private const int Tokyo = 12;
    private const int Kanagawa = 13;

    private static PrefectureResult Result(int prefId, string name, int champion)
        => new(prefId, name, "校", ChampionId: champion);

    [Fact]
    public void Tokyo_RecommendsTheOwnRegionChampionAndTheOtherRegionChampion()
    {
        var results = new List<PrefectureResult>
        {
            Result(Kanagawa, "神奈川", 900),
            Result(Tokyo, "西東京", 700),
            Result(5, "秋田", 800),
        };
        var ids = SummerSeedRecommendation.Ids(true, Tokyo, 600, results);
        Assert.Equal(new[] { 600, 700 }, ids);
    }

    [Fact]
    public void Tokyo_WhenTheManagerWonSummer_RecommendsManagerAndTheOtherRegion()
    {
        var results = new List<PrefectureResult> { Result(Tokyo, "西東京", 700) };
        Assert.Equal(new[] { -1, 700 }, SummerSeedRecommendation.Ids(true, Tokyo, -1, results));
    }

    [Fact]
    public void NonSplitPrefecture_StaysAtOne_BecauseNoResultCarriesItsOwnId()
    {
        // 自県が分割県でない年は、背景結果に自県の区画が無い（自県は丸ごと除外される）。
        var results = new List<PrefectureResult> { Result(Tokyo, "西東京", 700), Result(5, "秋田", 800) };
        Assert.Equal(new[] { 900 }, SummerSeedRecommendation.Ids(true, Kanagawa, 900, results));
    }

    [Fact]
    public void WithoutSeedExemption_RecommendsNobody()
    {
        var results = new List<PrefectureResult> { Result(Tokyo, "西東京", 700) };
        Assert.Empty(SummerSeedRecommendation.Ids(false, Tokyo, 600, results));
    }

    [Fact]
    public void IgnoresARegionWithoutAChampion_AndDoesNotDuplicate()
    {
        var results = new List<PrefectureResult>
        {
            new(Tokyo, "西東京", null),   // 区画に2校未満＝代表なし
            Result(Tokyo, "西東京", 600),
        };
        Assert.Equal(new[] { 600 }, SummerSeedRecommendation.Ids(true, Tokyo, 600, results));
    }

    [Fact]
    public void Count_IsTwoOnlyForASplitPrefectureWithSeedExemption()
    {
        Assert.Equal(2, SummerSeedRecommendation.CountOf(true, true));
        Assert.Equal(1, SummerSeedRecommendation.CountOf(true, false));
        Assert.Equal(0, SummerSeedRecommendation.CountOf(false, true));
    }
}
