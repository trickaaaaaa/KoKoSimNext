using System;
using System.IO;
using System.Linq;
using System.Reflection;
using KokoSim.Config;
using KokoSim.Engine.Analytics;
using KokoSim.Engine.Nation.Tournaments;
using Xunit;

namespace KokoSim.Engine.Tests.Config;

/// <summary>
/// 設定読み込みの片付け（issue #3024）。帯の書き忘れ・既定値の二重管理・名前の書き間違いを、読み込み時に止める／C# 既定に揃える。
/// </summary>
public sealed class ConfigStrictLoadingTests
{
    private const string GoodAtbat = """
        atbat_10k:
          batting_average: { min: 0.2, max: 0.3 }
          strikeout_rate: { min: 0.1, max: 0.2 }
          walk_rate: { min: 0.05, max: 0.1 }
          home_run_rate: { min: 0.005, max: 0.02 }
        """;

    private static string Games(string runs)
        => "games_10k:\n  " + runs + "\n  pitches_per_game: { min: 100, max: 200 }\n"
           + "  minutes_per_game: { min: 80, max: 150 }\n  innings_per_game: { min: 8, max: 10 }\n";

    [Fact]
    public void Band_MinOnly_ThrowsWithKey()
    {
        var e = Assert.Throws<InvalidDataException>(() =>
            BalanceTargetsLoader.ParseGame(Games("runs_per_team: { max: 6.7 }")));
        Assert.Contains("games_10k.runs_per_team", e.Message);
        Assert.Contains("min", e.Message);
    }

    [Fact]
    public void Band_MaxOnly_ThrowsWithKey()
    {
        var e = Assert.Throws<InvalidDataException>(() =>
            BalanceTargetsLoader.ParseGame(Games("runs_per_team: { min: 3 }")));
        Assert.Contains("games_10k.runs_per_team", e.Message);
    }

    [Fact]
    public void Band_MinGreaterThanMax_ThrowsWithKey()
    {
        var e = Assert.Throws<InvalidDataException>(() =>
            BalanceTargetsLoader.ParseGame(Games("runs_per_team: { min: 7, max: 3 }")));
        Assert.Contains("games_10k.runs_per_team", e.Message);
    }

    [Fact]
    public void RequiredBand_Missing_ThrowsWithKey()
    {
        var e = Assert.Throws<InvalidDataException>(() => BalanceTargetsLoader.ParseGame(Games("")));
        Assert.Contains("games_10k.runs_per_team がありません", e.Message);
        var yaml = GoodAtbat.Replace("  home_run_rate: { min: 0.005, max: 0.02 }", "");
        e = Assert.Throws<InvalidDataException>(() => BalanceTargetsLoader.Parse(yaml));
        Assert.Contains("atbat_10k.home_run_rate がありません", e.Message);
    }

    [Fact]
    public void Band_BadExtremes_ThrowsWithNestedKey()
    {
        const string yaml = """
            ability_sensitivity:
              extremes:
                batting_average: { max: 0.3 }
            """;
        var e = Assert.Throws<InvalidDataException>(() => BalanceTargetsLoader.ParseAbilitySensitivity(yaml));
        Assert.Contains("ability_sensitivity.extremes.batting_average", e.Message);
    }

    [Fact]
    public void RepositoryBalanceTargets_StillLoad()
    {
        var yaml = File.ReadAllText(TestData.Find("balance-targets.yaml"));
        BalanceTargetsLoader.Parse(yaml);
        BalanceTargetsLoader.ParseGame(yaml);
        BalanceTargetsLoader.ParseGameSummer(yaml);
        BalanceTargetsLoader.ParseGameTactics(yaml);
        BalanceTargetsLoader.ParseAbilitySensitivity(yaml);
    }

    // ===== 項目2: 中身の無いセクションは C# 既定 =====

    [Fact]
    public void EmptySections_EqualCSharpDefaults()
    {
        var empty = CoefficientsLoader.Parse("version: 1\n");
        foreach (var prop in typeof(CoefficientsBundle).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var name = YamlName(prop.Name);
            if (name == "version" || name == "weather") continue; // weather は無ければ null＝無効（意図した仕様）
            var yaml = $"version: 1\n{name}: {{}}\n";
            CoefficientsBundle bundle;
            try { bundle = CoefficientsLoader.Parse(yaml); }
            catch (Exception) { continue; } // セクション名が YAML 上の別名のものは別の検査（CoefficientsYamlKeysAreBoundTests）が見る
            Assert.True(CoefficientsEqual(prop.GetValue(empty), prop.GetValue(bundle)), $"{prop.Name}: 空セクションが空ファイルと違う");
        }
        // 3つの DTO は直書きでなく C# 既定を引く
        var aero = CoefficientsLoader.Parse("version: 1\naerodynamics: {}\nmound: {}\npitching: {}\n");
        Assert.Equal(new KokoSim.Engine.Match.Pitching.Aerodynamics(), aero.Aerodynamics);
        Assert.Equal(new KokoSim.Engine.Match.Pitching.MoundGeometry(), aero.Mound);
        Assert.Equal(new KokoSim.Engine.Match.Pitching.PitchingCoefficients().ControlSigmaInterceptCm, aero.Pitching.ControlSigmaInterceptCm);
    }

    private static string YamlName(string pascal)
        => string.Concat(pascal.Select((c, i) => i > 0 && char.IsUpper(c) ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));

    private static bool CoefficientsEqual(object? a, object? b)
        => Equals(a, b) || System.Text.Json.JsonSerializer.Serialize(a, a?.GetType() ?? typeof(object))
            == System.Text.Json.JsonSerializer.Serialize(b, b?.GetType() ?? typeof(object));

    // ===== 項目3: analytics.quantiles =====

    [Fact]
    public void Analytics_WithoutQuantiles_UsesCSharpDefault()
    {
        var b = CoefficientsLoader.Parse("version: 1\nanalytics:\n  min_pitches: 33\n");
        Assert.Equal(33, b.Analytics.MinPitches);
        Assert.Equal(new AnalyticsCoefficients().Quantiles.Keys.OrderBy(k => k), b.Analytics.Quantiles.Keys.OrderBy(k => k));
        Assert.NotEmpty(b.Analytics.Quantiles);
    }

    // ===== 項目4: 名前の書き間違い =====

    [Fact]
    public void UnknownPitchType_Throws()
        => Assert.Throws<InvalidDataException>(() => CoefficientsLoader.Parse(
            "version: 1\npitching:\n  pitch_axis:\n    - type: two_sem\n"));

    [Fact]
    public void UnknownPersonalityType_Throws()
        => Assert.Throws<InvalidDataException>(() => CoefficientsLoader.Parse(
            "version: 1\npersonalities:\n  profiles:\n    - type: HotBlod\n"));

    [Fact]
    public void PrefFormat_UnknownNames_Throw()
    {
        const string head = "pref: x\nsnapshot_year: 2020\nregion: r\n";
        Assert.Throws<InvalidDataException>(() => PrefFormatLoader.Parse(head + "district_assignment: geografic\n"));
        Assert.Throws<InvalidDataException>(() => PrefFormatLoader.Parse(
            head + "stages:\n  - name: a\n    type: group_split\n    groups: 2\n    grouping: geografic\n"));
        // 省略は既定
        PrefFormatLoader.Parse(head + "stages:\n  - name: a\n    type: knockout\n");
        Assert.Equal(DistrictAssignment.None, PrefFormatLoader.Parse(head).DistrictAssignment);
    }

    [Fact]
    public void PrefFormat_GroupSplitWithoutGrouping_ThrowsInBothLoaders()
    {
        const string yaml = "pref: x\nsnapshot_year: 2020\nregion: r\ndistrict_assignment: geographic\nstages:\n  - name: a\n    type: group_split\n    groups: 2\n";
        Assert.Throws<InvalidDataException>(() => PrefFormatLoader.Parse(yaml));
        Assert.Throws<InvalidDataException>(() => PrefFormatDistrictParser.ParseRule(yaml));
    }

    [Fact]
    public void DistrictParser_UnknownNames_Throw()
    {
        Assert.Throws<InvalidDataException>(() => PrefFormatDistrictParser.ParseRule("pref: x\ndistrict_assignment: geografic\n"));
        Assert.Throws<InvalidDataException>(() => PrefFormatDistrictParser.ParseRule(
            "pref: x\ndistrict_assignment: geographic\nstages:\n  - name: a\n    type: group_split\n    groups: 2\n    grouping: random\n"));
        PrefFormatDistrictParser.ParseRule("pref: x\ndistrict_assignment: draw\n");
        PrefFormatDistrictParser.ParseRule("pref: x\n");
    }

    [Fact]
    public void RepositoryYaml_StillLoads()
    {
        CoefficientsLoader.LoadFromFile(TestData.Find("coefficients.yaml"));
        var dir = Path.GetDirectoryName(TestData.Find("pref-formats/nara.yaml"))!;
        foreach (var f in Directory.GetFiles(dir, "*.yaml").Where(f => !f.EndsWith("regional-tournaments.yaml")))
        {
            var text = File.ReadAllText(f);
            PrefFormatLoader.Parse(text);
            PrefFormatDistrictParser.ParseRule(text);
        }
    }
}
