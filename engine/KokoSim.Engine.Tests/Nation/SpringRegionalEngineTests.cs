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
            Assert.Equal(expected.FixedBerths, actual.FixedBerths);
            Assert.Equal(expected.BerthsPerPref, actual.BerthsPerPref);
            Assert.Equal(expected.OddYearBerths, actual.OddYearBerths);
            Assert.Equal(expected.EvenYearBerths, actual.EvenYearBerths);
        }
    }

    [Fact]
    public void SpringFormat_UsesTheSameTenRegionsAsAutumn()
    {
        var autumn = RegionalFormatParser.Parse(System.IO.File.ReadAllText(
            Balance.BalanceRegressionTests.FindDataFile("pref-formats/regional-tournaments.yaml")));
        var spring = LoadSpring();

        Assert.Equal(autumn.Regions.Select(r => r.Region), spring.Regions.Select(r => r.Region));
        foreach (var a in autumn.Regions)
            Assert.Equal(a.SinglePrefecture, spring.ForRegion(a.Region)!.SinglePrefecture);
    }

    [Fact]
    public void SpringFormat_HasABerthForEveryPrefectureOfEveryRegionalRegion_AndNoAutumnOnlyRules()
    {
        var spring = LoadSpring();
        for (var prefId = 0; prefId < PrefectureNames.JisOrder.Count; prefId++)
        {
            var fmt = spring.ForRegion(PrefectureNames.RegionOf(prefId));
            Assert.NotNull(fmt);
            if (fmt!.SinglePrefecture) continue;   // 都大会・全道大会が地区大会を兼ねる＝春季地区大会は開かない
            foreach (var year in new[] { 2025, 2026 })
                Assert.True(fmt.BerthsFor(PrefectureNames.JisOrder[prefId], year) >= 1,
                    $"{PrefectureNames.JisOrder[prefId]}（{fmt.Region}）に枠が無い（{year}年）");
        }
        // 春は開催県ボーナスも出場校決定戦も採らない（計画書 §2.2）。
        foreach (var r in spring.Regions)
        {
            Assert.False(r.HostPrefectureBonus);
            Assert.Null(r.Playoff);
            Assert.False(r.ChampionToJingu);
        }
    }

    [Fact]
    public void Kanto_FieldIsTwoPerPrefecture_FromThePrefectureTournamentTop()
    {
        var fmt = LoadSpring().ForRegion("kanto")!;
        var prefs = Enumerable.Range(0, PrefectureNames.JisOrder.Count).Where(p => PrefectureNames.RegionOf(p) == "kanto").ToList();
        var placements = prefs.Select(p => (
            PrefectureNames.JisOrder[p],
            (IReadOnlyList<School>)Enumerable.Range(0, 4)
                .Select(i => new School { Id = p * 10 + i, Name = $"{p}-{i}", PrefectureId = p }).ToList())).ToList();

        var field = SpringRegionalEngine.Field(fmt, 2026, placements);

        Assert.Equal(prefs.Count * 2, field.Count);
        Assert.All(field, s => Assert.True(s.Id % 10 < 2));   // 県大会の優勝・準優勝だけが進む
    }

    [Fact]
    public void Kinki_BerthsFollowTheBiennialRotation_NoPlayoff()
    {
        var fmt = LoadSpring().ForRegion("kinki")!;
        Assert.Equal(3, fmt.BerthsFor("osaka", 2026));
        Assert.Equal(3, fmt.BerthsFor("shiga", 2025));
        Assert.Equal(2, fmt.BerthsFor("shiga", 2026));
        Assert.Null(fmt.PlayoffCandidateIndex("shiga", 2026));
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
