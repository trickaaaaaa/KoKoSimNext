using System;
using System.IO;
using System.Linq;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>
/// 県内地区数の抽出（issue #585）。Unity は Config 層（YamlDotNet）を持たないので、
/// 新設校スタートの地区選択はこの純パーサで data/pref-formats/ の同じファイルから地区数だけを読む。
/// 正典は YAML のまま＝実ファイルを読んで固定する（テーブルをコードへ写さない）。
/// </summary>
public sealed class PrefFormatDistrictParserTests
{
    [Theory]
    [InlineData("kanagawa.yaml", "kanagawa", 7)]   // 地区予選 group_split / groups:7（issue #725 で districts の7地区どおり）
    [InlineData("hyogo.yaml", "hyogo", 5)]         // 地区予選 group_split / groups:5
    [InlineData("nara.yaml", "nara", 0)]           // district_assignment: none ＝ 県内地区なし
    [InlineData("aichi.yaml", "aichi", 5)]         // 地区予選 group_split / groups:5
    [InlineData("hokkaido.yaml", "hokkaido", 10)]  // 支部予選 group_split / groups:10（夏の南北分割とは別物）
    public void Parse_RealFiles(string file, string pref, int districts)
    {
        var text = File.ReadAllText(FindPrefFormat(file));
        Assert.Equal((pref, districts), PrefFormatDistrictParser.Parse(text));
    }

    /// <summary>県大会へ進む校数と夏代表の推薦も同じファイルから読む（issue #688）。
    /// 地区なしの県（奈良）は規則を持たない＝1校・推薦なし。</summary>
    [Theory]
    [InlineData("kanagawa.yaml", 7, 1, true)]   // 神奈川はブロックごとの進出（下の BlockLeague の項）＝地区単位の数は持たない
    [InlineData("hyogo.yaml", 5, 8, true)]
    [InlineData("aichi.yaml", 5, 6, false)]
    [InlineData("hokkaido.yaml", 10, 3, false)]
    [InlineData("nara.yaml", 0, 1, false)]
    public void ParseRule_RealFiles(string file, int districts, int advance, bool seed)
    {
        var rule = PrefFormatDistrictParser.ParseRule(File.ReadAllText(FindPrefFormat(file)));
        Assert.Equal(districts, rule.Districts);
        Assert.Equal(advance, rule.AdvancePerDistrict);
        Assert.Equal(seed, rule.SeedExemption);
    }

    /// <summary>YAML の進出校数は PrefFormat（完全ロード）と同じ値でなければならない（2経路の乖離防止）。</summary>
    [Theory]
    [InlineData("kanagawa.yaml")]
    [InlineData("hyogo.yaml")]
    [InlineData("aichi.yaml")]
    [InlineData("hokkaido.yaml")]
    public void ParseRule_AdvanceMatchesFullLoad(string file)
    {
        var path = FindPrefFormat(file);
        var full = KokoSim.Config.PrefFormatLoader.LoadFromFile(path);
        var stage = full.Stages.First(s => s.Type == StageType.GroupSplit);
        var rule = PrefFormatDistrictParser.ParseRule(File.ReadAllText(path));
        Assert.Equal(stage.AdvancePerGroup ?? 1, rule.AdvancePerDistrict);
        Assert.Equal(full.SeedExemption, rule.SeedExemption);
    }

    /// <summary>
    /// 神奈川の秋季地区予選は「地区の中の4校ブロックのリーグ戦・各ブロック上位2校が県大会へ」（issue #772）。
    /// ほかの地区予選の県は地区ごとの1トーナメントのまま（ブロックを持たない）。
    /// </summary>
    [Theory]
    [InlineData("kanagawa.yaml", 4, 2)]
    [InlineData("hyogo.yaml", 0, 0)]
    [InlineData("aichi.yaml", 0, 0)]
    [InlineData("hokkaido.yaml", 0, 0)]
    public void ParseRule_BlockLeague(string file, int teamsPerBlock, int advancePerBlock)
    {
        var path = FindPrefFormat(file);
        var rule = PrefFormatDistrictParser.ParseRule(File.ReadAllText(path));
        Assert.Equal(teamsPerBlock, rule.TeamsPerBlock);
        Assert.Equal(advancePerBlock, rule.AdvancePerBlock);
        Assert.Equal(teamsPerBlock >= 2, rule.IsBlockLeague);

        // 完全ロード（Config 層）と同じ値＝2経路の乖離防止
        var full = KokoSim.Config.PrefFormatLoader.LoadFromFile(path);
        var child = full.Stages.First(st => st.Type == StageType.GroupSplit).Child;
        Assert.Equal(teamsPerBlock >= 2, child?.IsBlockLeague ?? false);
        if (teamsPerBlock >= 2)
        {
            Assert.Equal(teamsPerBlock, child!.TeamsPerGroup);
            Assert.Equal(advancePerBlock, child.Advance);
        }
    }

    /// <summary>入れ子（child: の type）をステージ自身の type と取り違えない。</summary>
    [Fact]
    public void Parse_IgnoresNestedChildKeys()
    {
        const string yaml = @"
pref: kanagawa
district_assignment: geographic
stages:
  - name: 地区予選
    type: group_split
    groups: 4
    grouping: geographic
    child:
      type: round_robin
      teams_per_group: 4
      groups: 99
  - name: 県大会
    type: knockout
";
        Assert.Equal(("kanagawa", 4), PrefFormatDistrictParser.Parse(yaml));
    }

    /// <summary>
    /// 地区の実名（issue #725）。districts: の並び＝地区Id順。数が地区数と一致する県だけ名前を持つ。
    /// </summary>
    [Theory]
    [InlineData("kanagawa.yaml", 0, "川崎")]
    [InlineData("kanagawa.yaml", 4, "湘南")]
    [InlineData("kanagawa.yaml", 6, "北相")]
    [InlineData("hyogo.yaml", 0, "神戸")]
    [InlineData("aichi.yaml", 4, "尾張")]
    [InlineData("hokkaido.yaml", 9, "釧根")]
    public void ParseRule_DistrictNames(string file, int districtId, string expected)
    {
        var rule = PrefFormatDistrictParser.ParseRule(File.ReadAllText(FindPrefFormat(file)));
        Assert.Equal(expected, rule.NameOf(districtId));
    }

    /// <summary>名前の数が地区数と食い違う県は名前を持たない（番号で出す）。範囲外も null。</summary>
    [Fact]
    public void NameOf_MismatchedCount_IsNull()
    {
        const string yaml = @"
pref: kanagawa
districts: [川崎, 横浜北, 横浜南]
district_assignment: geographic
stages:
  - name: 地区予選
    type: group_split
    groups: 4
    grouping: geographic
";
        var rule = PrefFormatDistrictParser.ParseRule(yaml);
        Assert.Null(rule.NameOf(0));
        var ok = PrefFormatDistrictParser.ParseRule(yaml.Replace("groups: 4", "groups: 3"));
        Assert.Equal("横浜南", ok.NameOf(2));
        Assert.Null(ok.NameOf(3));
    }

    /// <summary>geographic でない割当（抽選など）は地区を持たない扱い＝0。</summary>
    [Fact]
    public void Parse_NonGeographicAssignment_HasNoDistricts()
    {
        const string yaml = @"
pref: nara
district_assignment: none
stages:
  - name: 県大会
    type: group_split
    groups: 3
    grouping: random
";
        Assert.Equal(("nara", 0), PrefFormatDistrictParser.Parse(yaml));
    }

    /// <summary>
    /// 県Id への解決。<see cref="DistrictPlan.Build"/>（Config 層の完全ロード版）と同じ意味の表を返す。
    /// </summary>
    [Fact]
    public void BuildPlan_MapsToPrefectureIds()
    {
        var texts = Directory.GetFiles(PrefFormatDir(), "*.yaml")
            .Where(p => Path.GetFileName(p) != "regional-tournaments.yaml")
            .Select(File.ReadAllText);
        var plan = PrefFormatDistrictParser.BuildPlan(texts);

        Assert.Equal(7, plan[PrefectureNames.IdOf("kanagawa")]);
        Assert.Equal(5, plan[PrefectureNames.IdOf("hyogo")]);
        Assert.Equal(5, plan[PrefectureNames.IdOf("aichi")]);
        Assert.Equal(10, plan[PrefectureNames.IdOf("hokkaido")]);
        Assert.False(plan.ContainsKey(PrefectureNames.IdOf("nara")));   // 地区なしの県は載せない
    }

    /// <summary>
    /// 県の形式の読み込み2本（Config の完全ロード→<see cref="DistrictPlan"/>・Unity の純パーサ）が、全ファイルで同じ地区数・同じ重みを返す
    /// （春だけ地区予選がある岐阜・三重・京都を含む。issue #2363）。
    /// </summary>
    [Fact]
    public void FullLoad_AndParser_AgreeOnDistrictPlan_ForEveryPrefecture()
    {
        var files = Directory.GetFiles(PrefFormatDir(), "*.yaml").Where(p => Path.GetFileName(p) != "regional-tournaments.yaml").ToList();
        var table = KokoSim.Config.PrefectureTableLoader.LoadFromFile(Path.Combine(PrefFormatDir(), "..", "prefectures.yaml"));
        var formats = files.Select(KokoSim.Config.PrefFormatLoader.LoadFromFile).ToDictionary(f => f.Pref);
        var texts = files.Select(File.ReadAllText).ToList();

        Assert.Equal(PrefFormatDistrictParser.BuildPlan(texts).OrderBy(kv => kv.Key), DistrictPlan.Build(table, formats).OrderBy(kv => kv.Key));
        var viaParser = PrefFormatDistrictParser.BuildWeights(texts);
        var viaConfig = DistrictPlan.BuildWeights(table, formats);
        Assert.Equal(viaParser.Keys.OrderBy(k => k), viaConfig.Keys.OrderBy(k => k));
        foreach (var (id, w) in viaParser) Assert.Equal(w, viaConfig[id]);

        var plan = DistrictPlan.Build(table, formats);
        foreach (var pref in new[] { "gifu", "mie", "kyoto" })
            Assert.True(plan.ContainsKey(PrefectureNames.IdOf(pref)), pref);
    }

    /// <summary>地区ごとの規模比率（district_weights）。Config の完全ロードと同じ値で、数が地区数と合わなければ読まない。</summary>
    [Fact]
    public void BuildWeights_MatchesFullLoad_AndRejectsMismatch()
    {
        var texts = new[] { "aichi.yaml", "hokkaido.yaml", "hyogo.yaml" }.Select(f => File.ReadAllText(FindPrefFormat(f))).ToList();
        var w = PrefFormatDistrictParser.BuildWeights(texts);
        foreach (var f in new[] { "aichi", "hokkaido" })
        {
            var full = KokoSim.Config.PrefFormatLoader.LoadFromFile(FindPrefFormat(f + ".yaml"));
            Assert.Equal(full.DistrictWeights, w[PrefectureNames.IdOf(f)]);
        }
        Assert.False(w.ContainsKey(PrefectureNames.IdOf("hyogo")));   // 重み無し＝均等

        var bad = File.ReadAllText(FindPrefFormat("aichi.yaml")).Replace("[16, 6, 11, 5, 10]", "[16, 6, 11]");
        Assert.Empty(PrefFormatDistrictParser.BuildWeights(new[] { bad }));
    }

    private static string PrefFormatDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "data", "pref-formats");
            if (Directory.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("data/pref-formats がリポジトリ内に見つかりません。");
    }

    private static string FindPrefFormat(string fileName) => Path.Combine(PrefFormatDir(), fileName);
}
