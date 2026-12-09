using System.Collections.Generic;
using System.Linq;
using KokoSim.Config;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>
/// もじり校名（issue #2208・2026-12-09 オーナー決定）。全国を作ったあと、県の強さ上位2校を強い順に見て、
/// その学校の区分（公立/私立）に合うもじり名を表（data/school-names.yaml）の順に当てる。区分は書き換えない。
/// 乱数は引かない＝名前以外（強さ・名声・校風・地区）は1つも変わらない。
/// </summary>
public sealed class ParodySchoolNameTests
{
    private static SchoolNameVocab LoadVocab()
        => SchoolNamesLoader.LoadFromFile(
            Engine.Tests.Balance.BalanceRegressionTests.FindDataFile("school-names.yaml"));

    private static SchoolNameVocab WithoutParody(SchoolNameVocab v) => v with
    {
        ParodyPrivateByPrefecture = new Dictionary<int, IReadOnlyList<string>>(),
        ParodyPublicByPrefecture = new Dictionary<int, IReadOnlyList<string>>(),
    };

    private static IReadOnlyList<string> NamesFor(SchoolNameVocab v, int prefId, Establishment e)
    {
        var map = e == Establishment.Private ? v.ParodyPrivateByPrefecture : v.ParodyPublicByPrefecture;
        return map.TryGetValue(prefId, out var list) ? list : new List<string>();
    }

    [Fact]
    public void RealFile_HasPrivateAndPublicParodyNames_ForEvery47Prefectures()
    {
        var v = LoadVocab();
        for (var pref = 0; pref < 47; pref++)
        {
            Assert.NotEmpty(NamesFor(v, pref, Establishment.Private));
            Assert.NotEmpty(NamesFor(v, pref, Establishment.Public));
        }
        var all = v.ParodyPrivateByPrefecture.Values.SelectMany(x => x)
            .Concat(v.ParodyPublicByPrefecture.Values.SelectMany(x => x)).ToList();
        Assert.Equal(108, all.Count);
        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.DoesNotContain(all, n => n.EndsWith("高校"));
    }

    /// <summary>
    /// もじり名は、語彙から作れる架空名とも、実在校として除外している名前とも重ならない
    /// （語彙の架空名と被ると、上位でない学校と同じ名前に見える）。
    /// </summary>
    [Fact]
    public void ParodyNames_AreNeitherExcludedRealNames_NorGeneratableFromTheVocab()
    {
        var v = LoadVocab();
        var places = v.PlacesByPrefecture.Values.SelectMany(x => x).Concat(v.PlacePrefixes).ToHashSet();
        var generatable = places.SelectMany(p => v.PublicSuffixes.Select(s => p + s))
            .Concat(v.PrivateStems.SelectMany(t => v.PrivateSuffixes.Select(s => t + s)))
            .ToHashSet();
        var all = v.ParodyPrivateByPrefecture.Values.SelectMany(x => x)
            .Concat(v.ParodyPublicByPrefecture.Values.SelectMany(x => x));
        foreach (var name in all)
        {
            Assert.DoesNotContain(name, generatable);
            Assert.DoesNotContain(name, v.ExcludedPrivateNames);
            Assert.DoesNotContain(name, v.ExcludedPublicNames);
        }
    }

    [Fact]
    public void TopSchools_GetTheParodyNameOfTheirOwnEstablishment_InTableOrder()
    {
        var v = LoadVocab();
        var nation = NationGenerator.Generate(v, new NationCoefficients(), new Xoshiro256Random(2026));
        for (var pref = 0; pref < 47; pref++)
        {
            var inPref = nation.Schools.Where(s => s.PrefectureId == pref).ToList();
            var top = inPref.OrderByDescending(s => s.Strength).ThenBy(s => s.Id).Take(NationGenerator.ParodyTopCount).ToList();
            var used = new Dictionary<Establishment, int> { [Establishment.Private] = 0, [Establishment.Public] = 0 };
            var renamed = 0;
            foreach (var school in top)
            {
                var names = NamesFor(v, pref, school.Establishment);
                if (used[school.Establishment] >= names.Count)
                {
                    Assert.DoesNotContain(names, n => n + "高校" == school.Name);
                    continue;
                }
                Assert.Equal(names[used[school.Establishment]++] + "高校", school.Name);
                Assert.Equal(school.Name, school.GeneratedName);   // 「元に戻す」の戻り先ももじり名
                renamed++;
            }
            Assert.InRange(renamed, 1, NationGenerator.ParodyTopCount);   // 各県1〜2校（区分ごとに名前がある）

            // 上位でない学校にもじり名は付かない。県内の名前は重ならない。
            var parody = NamesFor(v, pref, Establishment.Private).Concat(NamesFor(v, pref, Establishment.Public))
                .Select(n => n + "高校").ToHashSet();
            Assert.DoesNotContain(inPref.Except(top), s => parody.Contains(s.Name));
            Assert.Equal(inPref.Count, inPref.Select(s => s.Name).Distinct().Count());
        }
    }

    /// <summary>差し替えは名前だけ＝乱数を引かず、強さ・名声・区分・校風・地区・采配は1つも変わらない。</summary>
    [Fact]
    public void ParodyNames_ChangeOnlyNames()
    {
        var v = LoadVocab();
        var with = NationGenerator.Generate(v, new NationCoefficients(), new Xoshiro256Random(2026));
        var without = NationGenerator.Generate(WithoutParody(v), new NationCoefficients(), new Xoshiro256Random(2026));
        Assert.Equal(without.Schools.Count, with.Schools.Count);
        var changed = 0;
        for (var i = 0; i < with.Schools.Count; i++)
        {
            var a = with.Schools[i];
            var b = without.Schools[i];
            Assert.Equal(b.Id, a.Id);
            Assert.Equal(b.PrefectureId, a.PrefectureId);
            Assert.Equal(b.Strength, a.Strength);
            Assert.Equal(b.Fame, a.Fame);
            Assert.Equal(b.Establishment, a.Establishment);
            Assert.Equal(b.Tradition, a.Tradition);
            Assert.Equal(b.Style, a.Style);
            Assert.Equal(b.StyleIntensityRoll, a.StyleIntensityRoll);
            Assert.Equal(b.TacticalSense, a.TacticalSense);
            Assert.Equal(b.DistrictId, a.DistrictId);
            if (a.Name != b.Name) changed++;
        }
        Assert.InRange(changed, 47, 47 * NationGenerator.ParodyTopCount);
    }
}
