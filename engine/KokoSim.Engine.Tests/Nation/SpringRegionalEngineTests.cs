using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;
using Xunit;
using NationModel = KokoSim.Engine.Nation.Nation;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>春季大会③（issue #1814）: 春季地区大会の地区割り・出場枠（YAML）と、県大会の順位から出場校を決める判定。</summary>
public sealed class SpringRegionalEngineTests
{
    private static readonly NationCoefficients Coeff = new();

    private static RegionalFormatSet LoadSpring()
        => RegionalFormatParser.Parse(System.IO.File.ReadAllText(
            Balance.BalanceRegressionTests.FindDataFile("spring-regional-tournaments.yaml")));

    private static NationModel MiniNation(int prefectures = 3, int perPref = 8)
    {
        var prefs = new List<Prefecture>();
        var schools = new List<School>();
        var id = 0;
        for (var p = 0; p < prefectures; p++)
        {
            prefs.Add(new Prefecture(p, $"県{p}", perPref));
            for (var s = 0; s < perPref; s++)
                schools.Add(new School { Id = id++, Name = $"県{p}校{s}", PrefectureId = p, Strength = 40 + (s * 7 + p * 3) % 40, Fame = 45 });
        }
        return new NationModel(prefs, schools);
    }

    [Fact]
    public void SpringFormat_AgreesWithConfigLoader()
    {
        var path = Balance.BalanceRegressionTests.FindDataFile("spring-regional-tournaments.yaml");
        var viaConfig = KokoSim.Config.RegionalFormatLoader.LoadFromFile(path);
        var viaParser = LoadSpring();

        Assert.Equal(viaConfig.Regions.Count, viaParser.Regions.Count);
        foreach (var expected in viaConfig.Regions)
        {
            var actual = viaParser.ForRegion(expected.Region);
            Assert.NotNull(actual);
            Assert.Equal(expected.SinglePrefecture, actual!.SinglePrefecture);
            Assert.Equal(expected.HostPrefectureBonus, actual.HostPrefectureBonus);
            Assert.Equal(expected.HostBonusBerths, actual.HostBonusBerths);
            Assert.Equal(expected.HostByYear, actual.HostByYear);
            Assert.Equal(expected.HostRotation, actual.HostRotation);
            Assert.Equal(expected.FixedBerths, actual.FixedBerths);
            Assert.Equal(expected.BerthsPerPref, actual.BerthsPerPref);
            Assert.Equal(expected.OddYearBerths, actual.OddYearBerths);
            Assert.Equal(expected.EvenYearBerths, actual.EvenYearBerths);
        }
    }

    [Fact]
    public void SpringFormat_UsesTheAutumnRegions_ExceptTokyoWhichPlaysInKanto()
    {
        // 春の東京は都大会が地区大会を兼ねず、上位2校が関東大会へ出る（issue #1819）。ほかの地区割りは秋と同じ。
        var autumn = RegionalFormatParser.Parse(System.IO.File.ReadAllText(
            Balance.BalanceRegressionTests.FindDataFile("pref-formats/regional-tournaments.yaml")));
        var spring = LoadSpring();

        Assert.Equal(autumn.Regions.Select(r => r.Region).Where(r => r != "tokyo"), spring.Regions.Select(r => r.Region));
        Assert.Equal("kanto", spring.RegionContaining("tokyo")!.Region);
        Assert.True(spring.ForRegion("hokkaido")!.SinglePrefecture);
    }

    [Fact]
    public void SpringFormat_HasABerthForEveryPrefectureOutsideHokkaido_AndNoAutumnOnlyRules()
    {
        var spring = LoadSpring();
        for (var prefId = 0; prefId < PrefectureNames.JisOrder.Count; prefId++)
        {
            var name = PrefectureNames.JisOrder[prefId];
            if (name == "hokkaido") continue;   // 全道大会が最上位＝春季地区大会は開かない
            var fmt = spring.RegionContaining(name);
            Assert.NotNull(fmt);
            foreach (var year in new[] { 2025, 2026, 2030 })
                Assert.True(fmt!.BerthsFor(name, year) >= 1, $"{name}（{fmt.Region}）に枠が無い（{year}年）");
        }
        foreach (var r in spring.Regions)
        {
            Assert.Null(r.Playoff);              // 出場校決定戦（近畿の秋）は採らない
            Assert.False(r.ChampionToJingu);     // 春の先に全国大会は無い
            Assert.Null(r.OddYearBerths);        // 春の近畿は隔年制でない
        }
    }

    /// <summary>2024〜2026年の実際の春季地区大会の出場校数（issue #1819 の調べ）。九州はセンバツ推薦の代わりに各県2。</summary>
    [Theory]
    [InlineData("tohoku", 2025, 13)]       // 各県2＋開催県（山形）3。実際は翌年の開催県も3で14
    [InlineData("kanto", 2025, 17)]        // 8都県×2＋開催県（茨城）3
    [InlineData("kanto", 2026, 17)]        // 開催県（千葉）3
    [InlineData("hokushinetsu", 2025, 8)]  // 各県1＋開催県（新潟）4
    [InlineData("tokai", 2026, 8)]         // 各県2
    [InlineData("kinki", 2025, 8)]         // 各府県1＋開催県（奈良）3
    [InlineData("kinki", 2026, 8)]         // 開催府県（京都）3
    [InlineData("chugoku", 2025, 8)]       // 各県1＋開催県（岡山）4
    [InlineData("shikoku", 2025, 8)]       // 各県2
    [InlineData("kyushu", 2025, 16)]       // 各県2
    public void SpringRegionalFieldSize_MatchesTheRealTournament(string region, int year, int expected)
    {
        var fmt = LoadSpring().ForRegion(region)!;
        Assert.Equal(expected, fmt.MemberPrefectures().Sum(p => fmt.BerthsFor(p, year)));
    }

    [Fact]
    public void HostPrefecture_GetsItsExtraBerths()
    {
        var spring = LoadSpring();
        Assert.Equal(3, spring.ForRegion("kinki")!.BerthsFor("nara", 2025));
        Assert.Equal(1, spring.ForRegion("kinki")!.BerthsFor("osaka", 2025));
        Assert.Equal(3, spring.ForRegion("kinki")!.BerthsFor("kyoto", 2026));
        Assert.Equal(4, spring.ForRegion("chugoku")!.BerthsFor("okayama", 2025));
        Assert.Equal(4, spring.ForRegion("hokushinetsu")!.BerthsFor("nagano", 2026));
        Assert.Equal(3, spring.ForRegion("kanto")!.BerthsFor("chiba", 2026));
        Assert.Equal(2, spring.ForRegion("kanto")!.BerthsFor("tokyo", 2026));
        Assert.Equal(2, spring.ForRegion("tokai")!.BerthsFor("aichi", 2026));   // 東海は開催県の追加枠なし
    }

    [Fact]
    public void HostBonusBerths_DefaultsToOne_ForTheAutumnTable()
    {
        var autumn = RegionalFormatParser.Parse(System.IO.File.ReadAllText(
            Balance.BalanceRegressionTests.FindDataFile("pref-formats/regional-tournaments.yaml")));
        Assert.All(autumn.Regions, r => Assert.Equal(1, r.HostBonusBerths));
    }

    [Fact]
    public void Kanto_FieldTakesThePrefectureTournamentTop_IncludingTokyo()
    {
        var fmt = LoadSpring().ForRegion("kanto")!;
        var placements = fmt.MemberPrefectures().Select(name => (
            name,
            (IReadOnlyList<School>)Enumerable.Range(0, 4)
                .Select(i => new School { Id = PrefectureNames.IdOf(name) * 10 + i, Name = $"{name}-{i}", PrefectureId = PrefectureNames.IdOf(name) }).ToList())).ToList();

        var field = SpringRegionalEngine.Field(fmt, 2026, placements);

        Assert.Equal(17, field.Count);
        Assert.Contains(field, s => s.PrefectureId == PrefectureNames.IdOf("tokyo"));
        Assert.Equal(3, field.Count(s => s.PrefectureId == PrefectureNames.IdOf("chiba")));   // 開催県は3位まで
        Assert.All(field, s => Assert.True(s.Id % 10 < 3));
    }

    [Fact]
    public void Qualifiers_AlwaysKeepTheChampion_EvenWhenTheTableHasNoBerth()
    {
        var fmt = new RegionalFormat { Region = "x" };
        var q = SpringRegionalEngine.Qualifiers(fmt, "nowhere", 2026, new[] { 7, 8, 9 });
        Assert.Equal(new[] { 7 }, q);
    }

    [Fact]
    public void RankOf_IsZeroBased_AndMinusOneWhenAbsent()
    {
        Assert.Equal(0, SpringRegionalEngine.RankOf(new[] { -1, 5, 6 }, -1));
        Assert.Equal(2, SpringRegionalEngine.RankOf(new[] { 4, 5, -1 }, -1));
        Assert.Equal(-1, SpringRegionalEngine.RankOf(new[] { 4, 5, 6 }, -1));
    }

    [Fact]
    public void RunPrefectures_PlacesEverySchoolOfEveryRequestedPrefectureOnce()
    {
        var nation = MiniNation();
        var results = SpringRegionalEngine.RunPrefectures(nation, new[] { 0, 2 }, Coeff, new Xoshiro256Random(11));

        Assert.Equal(new[] { 0, 2 }, results.Select(r => r.PrefectureId));
        foreach (var r in results)
        {
            var expected = nation.InPrefecture(r.PrefectureId).Select(s => s.Id).OrderBy(i => i).ToList();
            Assert.Equal(expected, r.PlacementIds.OrderBy(i => i).ToList());
        }
    }

    [Fact]
    public void RunPrefectures_IsDeterministic_AndAPrefecturesResultDoesNotDependOnWhichOthersAreSolved()
    {
        var nation = MiniNation();
        var all = SpringRegionalEngine.RunPrefectures(nation, new[] { 0, 1, 2 }, Coeff, new Xoshiro256Random(7));
        var again = SpringRegionalEngine.RunPrefectures(nation, new[] { 2, 1, 0 }, Coeff, new Xoshiro256Random(7));
        var onlyOne = SpringRegionalEngine.RunPrefectures(nation, new[] { 1 }, Coeff, new Xoshiro256Random(7));

        Assert.Equal(all.Select(r => r.PlacementIds), again.Select(r => r.PlacementIds));
        Assert.Equal(all.Single(r => r.PrefectureId == 1).PlacementIds, onlyOne.Single().PlacementIds);
    }

    [Fact]
    public void RunPrefectures_SoleSchoolPrefecture_PlacesItAlone()
    {
        var nation = new NationModel(
            new[] { new Prefecture(0, "県0", 1) },
            new[] { new School { Id = 0, Name = "唯一", PrefectureId = 0, Strength = 50, Fame = 45 } });
        var r = SpringRegionalEngine.RunPrefectures(nation, new[] { 0 }, Coeff, new Xoshiro256Random(1)).Single();
        Assert.Equal(new[] { 0 }, r.PlacementIds);
    }

    [Fact]
    public void SpringRegional_HasNoThirdPlaceMatch()
        => Assert.False(ThirdPlaceRule.AppliesTo(TournamentKind.SpringRegional));
}
