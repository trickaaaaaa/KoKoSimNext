using System.Collections.Generic;
using System.IO;
using System.Linq;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>春季地区予選（issue #1819）：県の形式ファイルの spring: と、予選免除の控えのセーブ。</summary>
public sealed class SpringDistrictTests
{
    private static IEnumerable<string> PrefFormatTexts()
    {
        var dir = Path.GetDirectoryName(Balance.BalanceRegressionTests.FindDataFile("pref-formats/regional-tournaments.yaml"))!;
        return Directory.GetFiles(dir, "*.yaml").Where(f => !f.EndsWith("regional-tournaments.yaml")).Select(File.ReadAllText);
    }

    private static IReadOnlyDictionary<int, PrefFormatDistrictParser.AutumnDistrictRule> Rules()
        => PrefFormatDistrictParser.BuildRules(PrefFormatTexts());

    private static readonly string[] SpringDistrictPrefs =
    {
        "hokkaido", "iwate", "miyagi", "fukushima", "ibaraki", "saitama", "chiba", "tokyo", "kanagawa",
        "nagano", "shizuoka", "aichi", "gifu", "mie", "kyoto", "hyogo", "okayama", "hiroshima",
    };

    [Fact]
    public void EighteenPrefectures_HoldSpringDistrictQualifiers()
    {
        var rules = Rules();
        var withSpring = rules.Where(kv => kv.Value.SpringDistricts > 0)
            .Select(kv => PrefectureNames.JisOrder[kv.Key]).OrderBy(n => n).ToList();
        Assert.Equal(SpringDistrictPrefs.OrderBy(n => n), withSpring);
    }

    [Theory]
    [InlineData("gifu", 4)]
    [InlineData("mie", 3)]
    [InlineData("kyoto", 1)]
    public void SpringOnlyPrefectures_HaveDistricts_ButNoAutumnQualifier(string pref, int districts)
    {
        var rule = Rules()[PrefectureNames.IdOf(pref)];
        Assert.Equal(0, rule.Districts);              // 秋は地区予選なし
        Assert.Equal(districts, rule.SpringDistricts);
        Assert.Equal(districts, rule.PlanDistricts);  // 学校には地区が付く
    }

    [Theory]
    [InlineData("saitama", 41, 8)]
    [InlineData("chiba", 40, 8)]
    [InlineData("ibaraki", 32, 4)]
    [InlineData("hyogo", 34, 3)]
    [InlineData("okayama", 16, 8)]
    [InlineData("gifu", 20, 4)]
    [InlineData("iwate", 25, 0)]
    public void SpringRule_ReadsTheTotalAndTheAutumnExemption(string pref, int total, int exempt)
    {
        var spring = Rules()[PrefectureNames.IdOf(pref)].Spring!;
        Assert.Equal(total, spring.AdvanceTotal);
        Assert.Equal(exempt, spring.ExemptAutumnTop);
    }

    [Fact]
    public void Kanagawa_SpringUsesTheAutumnBlockLeague()
    {
        var rule = Rules()[PrefectureNames.IdOf("kanagawa")];
        Assert.NotNull(rule.Spring);
        Assert.Null(rule.Spring!.AdvanceTotal);
        Assert.True(rule.IsBlockLeague);
        Assert.Equal(rule.Districts, rule.SpringDistricts);
    }

    [Fact]
    public void SpringAdvance_IsSplitByDistrictSize()
    {
        var rule = Rules()[PrefectureNames.IdOf("okayama")];
        Assert.Equal(16, Enumerable.Range(0, 3).Sum(d => rule.SpringAdvanceOf(d, new[] { 40, 35, 15 })));
        Assert.Equal(20, Enumerable.Range(0, 3).Sum(d => rule.AdvanceOf(d, new[] { 40, 35, 15 })));   // 秋は20
    }

    [Fact]
    public void SpringExempt_RoundTripsThroughTheSave_AndOldSavesReadAsNone()
    {
        var state = new SaveState { SpringExemptIds = new List<int> { -1, 2001, 2002 }, SpringExemptYear = 3 };
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var back, out var err), err);
        Assert.Equal(new[] { -1, 2001, 2002 }, back.SpringExemptIds);
        Assert.Equal(3, back.SpringExemptYear);

        var json = SaveCodec.Serialize(state);
        var stripped = System.Text.RegularExpressions.Regex.Replace(json, "\"springExemptIds\":\\[[^\\]]*\\],?", "");
        stripped = System.Text.RegularExpressions.Regex.Replace(stripped, "\"springExemptYear\":\\d+,?", "").Replace(",}", "}");
        Assert.True(SaveCodec.TryDeserialize(stripped, out var old, out var err2), err2);
        Assert.Empty(old.SpringExemptIds);
        Assert.Equal(0, old.SpringExemptYear);
    }

    [Fact]
    public void SpringDistrict_IsASpringAndPrefecturalKind()
    {
        Assert.True(TournamentKindNames.IsSpring(TournamentKind.SpringDistrict));
        Assert.True(TournamentKindNames.IsPrefectural(TournamentKind.SpringDistrict));
        Assert.Equal("春季地区予選", TournamentKindNames.Of(TournamentKind.SpringDistrict));
        Assert.Equal(TournamentDate.OpeningOf(new TournamentSchedule(), TournamentKind.Spring),
            TournamentDate.OpeningOf(new TournamentSchedule(), TournamentKind.SpringDistrict));
    }
}
