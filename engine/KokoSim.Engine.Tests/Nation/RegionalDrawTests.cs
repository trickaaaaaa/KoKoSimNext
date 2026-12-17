using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>地区大会の組み合わせ抽選の決まり（issue #2332）。抽選の種を何百通り振っても決まりを破らない。</summary>
public sealed class RegionalDrawTests
{
    private const int Seeds = 300;

    private static RegionalFormatSet Autumn() => RegionalFormatParser.Parse(System.IO.File.ReadAllText(
        Balance.BalanceRegressionTests.FindDataFile("pref-formats/regional-tournaments.yaml")));

    private static RegionalFormatSet Spring() => RegionalFormatParser.Parse(System.IO.File.ReadAllText(
        Balance.BalanceRegressionTests.FindDataFile("spring-regional-tournaments.yaml")));

    /// <summary>地区の出場校（県ごとに順位の順）。強さは無作為（抽選が強さに頼らないことも見る）。</summary>
    private static (List<School> Field, RegionalDrawPlan Plan) Field(RegionalFormat fmt, int year)
    {
        var id = 1000;
        var placements = new List<(string, IReadOnlyList<School>)>();
        foreach (var pref in fmt.MemberPrefectures())
        {
            var pid = PrefectureNames.IdOf(pref);
            var n = System.Math.Max(1, fmt.BerthsFor(pref, year));
            placements.Add((pref, Enumerable.Range(0, n)
                .Select(i => new School { Id = id++, Name = $"{pref}{i + 1}", PrefectureId = pid, Strength = 40 + (id * 37) % 40 }).ToList()));
        }
        var (direct, _) = RegionalPlayoff.Split(fmt, year, placements);
        return (direct, RegionalDrawPlan.FromFieldOrder(fmt.Draw, direct, fmt.HostFor(year)));
    }

    /// <summary>同じ出場校（同じ物）で抽選の種を振る。</summary>
    private static IEnumerable<School?[]> Draws(List<School> field, RegionalDrawPlan plan)
    {
        for (var s = 0; s < Seeds; s++)
            yield return plan.Arrange(field, new Xoshiro256Random((ulong)(s * 7919 + 13)));
    }

    private static RegionalSeed SeedOf(RegionalDrawPlan plan, School s) => plan.Seeds[s.Id];

    [Theory]
    [InlineData("tohoku")]
    [InlineData("kanto")]
    [InlineData("hokushinetsu")]
    [InlineData("tokai")]
    [InlineData("kinki")]
    [InlineData("chugoku")]
    [InlineData("shikoku")]
    [InlineData("kyushu")]
    public void Autumn_FirstMatches_AreNeverSamePrefecture_NorTwoChampions(string region)
    {
        var fmt = Autumn().ForRegion(region)!;
        var (field, plan) = Field(fmt, 2025);
        foreach (var slots in Draws(field, plan))
        {
            Assert.Equal(plan.Seeds.Count, slots.Count(x => x is not null));
            foreach (var (a, b) in RegionalDraw.FirstMatchPairs(slots))
            {
                Assert.NotEqual(SeedOf(plan, a).Pref, SeedOf(plan, b).Pref);
                Assert.False(SeedOf(plan, a).Rank == 1 && SeedOf(plan, b).Rank == 1, $"{region}: 1位校どうしが初戦 {a.Name}-{b.Name}");
            }
        }
    }

    private static int SlotOf(School?[] slots, School s) => System.Array.IndexOf(slots, s);

    [Fact]
    public void Kinki_SamePrefectureChampionAndRunnerUp_AreInDifferentHalves()
    {
        var fmt = Autumn().ForRegion("kinki")!;
        var (field, plan) = Field(fmt, 2025);
        foreach (var slots in Draws(field, plan))
            foreach (var g in field.GroupBy(s => SeedOf(plan, s).Pref))
            {
                var first = g.FirstOrDefault(s => SeedOf(plan, s).Rank == 1);
                var second = g.FirstOrDefault(s => SeedOf(plan, s).Rank == 2);
                if (first is null || second is null) continue;
                Assert.NotEqual(SlotOf(slots, first) / (slots.Length / 2), SlotOf(slots, second) / (slots.Length / 2));
            }
    }

    [Theory]
    [InlineData("tokai")]
    [InlineData("shikoku")]
    public void Tokai_Shikoku_ChampionsGetByes_AndRoundOneIsOtherPrefecturesSecondAndThird(string region)
    {
        var fmt = Autumn().ForRegion(region)!;
        var (field, plan) = Field(fmt, 2025);
        foreach (var slots in Draws(field, plan))
            for (var i = 0; i < slots.Length; i += 2)
            {
                var a = slots[i];
                var b = slots[i + 1];
                if (a is null || b is null)
                {
                    var bye = a ?? b;
                    if (bye is not null) Assert.Equal(1, SeedOf(plan, bye).Rank);   // 不戦勝は1位校
                    continue;
                }
                Assert.NotEqual(1, SeedOf(plan, a).Rank);
                Assert.NotEqual(1, SeedOf(plan, b).Rank);
                Assert.NotEqual(SeedOf(plan, a).Pref, SeedOf(plan, b).Pref);
            }
    }

    [Fact]
    public void Shikoku_SamePrefecture_OneAndTwoMeetOnlyInFinal_OneAndThreeOnlyInSemis()
    {
        var fmt = Autumn().ForRegion("shikoku")!;
        var (field, plan) = Field(fmt, 2025);
        foreach (var slots in Draws(field, plan))
            foreach (var g in field.GroupBy(s => SeedOf(plan, s).Pref))
            {
                var by = g.ToDictionary(s => SeedOf(plan, s).Rank, s => SlotOf(slots, s));
                Assert.NotEqual(by[1] / (slots.Length / 2), by[2] / (slots.Length / 2));
                Assert.NotEqual(by[1] / (slots.Length / 4), by[3] / (slots.Length / 4));
            }
    }

    [Fact]
    public void Kanto_HostChampionGetsTheBye_AndOtherSamePrefectureSchoolsMeetOnlyInFinal()
    {
        var fmt = Autumn().ForRegion("kanto")!;
        var (field, plan) = Field(fmt, 2026);
        var host = fmt.HostFor(2026);
        foreach (var slots in Draws(field, plan))
        {
            for (var i = 0; i < slots.Length; i += 2)
                if (slots[i] is null || slots[i + 1] is null)
                {
                    var bye = slots[i] ?? slots[i + 1];
                    if (bye is null) continue;
                    Assert.Equal(host, SeedOf(plan, bye).Pref);
                    Assert.Equal(1, SeedOf(plan, bye).Rank);
                }
            foreach (var g in field.GroupBy(s => SeedOf(plan, s).Pref).Where(g => g.Key != host))
            {
                var halves = g.Select(s => SlotOf(slots, s) / (slots.Length / 2)).ToList();
                Assert.Equal(halves.Count, halves.Distinct().Count());
            }
        }
    }

    [Theory]
    [InlineData("tohoku")]
    [InlineData("kanto")]
    [InlineData("hokushinetsu")]
    [InlineData("tokai")]
    [InlineData("kinki")]
    [InlineData("chugoku")]
    [InlineData("shikoku")]
    [InlineData("kyushu")]
    public void Spring_FirstMatches_AreNeverSamePrefecture(string region)
    {
        // 春は枠が小さく1位校どうしを避けきれない地区がある（近畿・北信越・中国は8校のうち1位校が6校）＝同じ県どうしだけは必ず守る。
        var fmt = Spring().ForRegion(region)!;
        var (field, plan) = Field(fmt, 2026);
        foreach (var slots in Draws(field, plan))
            foreach (var (a, b) in RegionalDraw.FirstMatchPairs(slots))
                Assert.NotEqual(SeedOf(plan, a).Pref, SeedOf(plan, b).Pref);
    }

    private static int ChampionClashes(School?[] slots, RegionalDrawPlan plan)
        => RegionalDraw.FirstMatchPairs(slots).Count(p => SeedOf(plan, p.A).Rank == 1 && SeedOf(plan, p.B).Rank == 1);

    [Theory]
    [InlineData("hokushinetsu")]
    [InlineData("tokai")]
    [InlineData("kinki")]
    [InlineData("chugoku")]
    [InlineData("shikoku")]
    public void Spring_ChampionsFirstMatches_AreAsFewAsTheFieldAllows(string region)
    {
        // 枠が2の冪で不戦勝が無い地区。1位校が c 校なら、1位校でない学校 (n-c) 校と組んでも (2c-n)/2 組は1位校どうしになる＝それが最少。
        var fmt = Spring().ForRegion(region)!;
        var (field, plan) = Field(fmt, 2027);
        var champs = field.Count(s => SeedOf(plan, s).Rank == 1);
        var fewest = System.Math.Max(0, (2 * champs - field.Count) / 2);
        foreach (var slots in Draws(field, plan))
            Assert.Equal(fewest, ChampionClashes(slots, plan));
    }

    [Fact]
    public void Spring_Tohoku_ChampionsFirstMatches_AreAtMostOnePair()
    {
        var fmt = Spring().ForRegion("tohoku")!;
        var (field, plan) = Field(fmt, 2027);
        foreach (var slots in Draws(field, plan))
            Assert.True(ChampionClashes(slots, plan) <= 1);
    }

    [Fact]
    public void Spring_Kinki_HostChampionAndRunnerUp_AreInDifferentHalves_EvenWhenChampionsMustMeet()
    {
        var fmt = Spring().ForRegion("kinki")!;
        var (field, plan) = Field(fmt, 2027);
        var host = fmt.HostFor(2027);
        var first = field.First(s => SeedOf(plan, s).Pref == host && SeedOf(plan, s).Rank == 1);
        var second = field.First(s => SeedOf(plan, s).Pref == host && SeedOf(plan, s).Rank == 2);
        foreach (var slots in Draws(field, plan))
            Assert.NotEqual(SlotOf(slots, first) / (slots.Length / 2), SlotOf(slots, second) / (slots.Length / 2));
    }

    [Fact]
    public void Spring_Shikoku_SamePrefectureOneAndTwo_AreInDifferentHalves()
    {
        var fmt = Spring().ForRegion("shikoku")!;
        var (field, plan) = Field(fmt, 2026);
        foreach (var slots in Draws(field, plan))
            foreach (var g in field.GroupBy(s => SeedOf(plan, s).Pref))
            {
                var by = g.ToDictionary(s => SeedOf(plan, s).Rank, s => SlotOf(slots, s));
                Assert.NotEqual(by[1] / (slots.Length / 2), by[2] / (slots.Length / 2));
            }
    }

    [Fact]
    public void Draw_IsDeterministic_ForTheSameStream()
    {
        var fmt = Autumn().ForRegion("kinki")!;
        var (field, plan) = Field(fmt, 2025);
        var a = plan.Arrange(field, new Xoshiro256Random(42));
        var b = plan.Arrange(field, new Xoshiro256Random(42));
        Assert.Equal(a.Select(x => x?.Id), b.Select(x => x?.Id));
    }

    [Fact]
    public void ConfigLoader_ReadsTheSameDrawRules()
    {
        foreach (var file in new[] { "pref-formats/regional-tournaments.yaml", "spring-regional-tournaments.yaml" })
        {
            var path = Balance.BalanceRegressionTests.FindDataFile(file);
            var viaConfig = KokoSim.Config.RegionalFormatLoader.LoadFromFile(path);
            var viaParser = RegionalFormatParser.Parse(System.IO.File.ReadAllText(path));
            foreach (var c in viaConfig.Regions)
            {
                var p = viaParser.ForRegion(c.Region)!;
                Assert.Equal(c.Draw.ChampionsSeeded, p.Draw.ChampionsSeeded);
                Assert.Equal(c.Draw.HostChampionSeeded, p.Draw.HostChampionSeeded);
                Assert.Equal(c.Draw.AvoidSamePrefFirstMatch, p.Draw.AvoidSamePrefFirstMatch);
                Assert.Equal(c.Draw.AvoidChampionsFirstMatch, p.Draw.AvoidChampionsFirstMatch);
                Assert.Equal(c.Draw.Separations, p.Draw.Separations);
            }
        }
        var shikoku = Autumn().ForRegion("shikoku")!.Draw;
        Assert.True(shikoku.ChampionsSeeded);
        Assert.Equal(new[] { new RegionalSeparation(1, 2, 1, false), new RegionalSeparation(1, 3, 2, false) }, shikoku.Separations);
    }

    [Fact]
    public void PrefectureTournamentDraw_IsUnchanged_WhenNoRegionalPlanIsGiven()
    {
        // 県大会・甲子園は従来の抽選のまま（地区大会の一式を渡さない経路）。
        var schools = Enumerable.Range(0, 40).Select(i => new School { Id = i, Name = $"S{i}", PrefectureId = 0, Strength = 30 + i }).ToList();
        var a = TournamentDraw.Arrange(schools, new Xoshiro256Random(9).Fork(TournamentDraw.DrawStreamId));
        var r = Knockout.Run(schools, new NationCoefficients(), new Xoshiro256Random(9));
        var b = Knockout.Run(schools, new NationCoefficients(), new Xoshiro256Random(9), regionalDraw: null);
        Assert.Equal(r.Placement.Select(s => s.Id), b.Placement.Select(s => s.Id));
        Assert.Equal(64, a.Length);
    }
}
