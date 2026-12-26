using System.Linq;
using KokoSim.Config;
using KokoSim.Engine.Match.Field;
using Xunit;

namespace KokoSim.Engine.Tests.Config;

/// <summary>
/// data/stadiums.yaml → Stadium 読込の検証（設計書13-stadiums §1、不変条件#3/#4）。
/// </summary>
public sealed class StadiumLoaderTests
{
    [Fact]
    public void ParsesBothSections_AndAppliesDefaults()
    {
        const string yaml = """
            stadiums:
              - id: municipal_small_01
                name: 市営球場（狭い）
                left: 91
                center: 115
                fence_height: 2.0
                tier: municipal
            prefecture_finals:
              - id: hiroshima_final
                name: 広島市民球場
                left: 101
                right: 100
                center: 122
                fence_height: 3.0
                tier: prefectural
              - id: some_final
                name: どこかの球場
                left: 98
                center: 122
                tier: prefectural
            """;

        var list = StadiumCatalogLoader.Parse(yaml);
        Assert.Equal(3, list.Count);

        var muni = list.Single(s => s.Id == "municipal_small_01");
        Assert.Equal(StadiumTier.Municipal, muni.Tier);
        Assert.Equal(91, muni.LeftM, 6);
        Assert.Equal(91, muni.RightM, 6);   // right 省略 → left フォールバック
        Assert.Equal(2.0, muni.FenceHeightM, 6);

        var hiro = list.Single(s => s.Id == "hiroshima_final");
        Assert.Equal(101, hiro.LeftM, 6);
        Assert.Equal(100, hiro.RightM, 6);  // 非対称

        var some = list.Single(s => s.Id == "some_final");
        Assert.Equal(2.5, some.FenceHeightM, 6);  // fence_height 省略 → 2.5m
    }

    [Fact]
    public void ToFieldGeometry_CarriesDimensions()
    {
        var stadium = new Stadium { Id = "x", LeftM = 91, RightM = 100, CenterM = 115, FenceHeightM = 2.0 };
        var geom = stadium.ToFieldGeometry();
        Assert.Equal(91, geom.LeftFenceM, 6);
        Assert.Equal(100, geom.RightFenceM, 6);
        Assert.Equal(115, geom.CenterFenceM, 6);
        Assert.Equal(2.0, geom.FenceHeightM, 6);
    }

    [Fact]
    public void LoadsRealDataFile_WithUniqueIds()
    {
        var path = TestData.Find("stadiums.yaml");
        var catalog = StadiumCatalogLoader.LoadCatalog(path);

        // 架空タイプ・聖地・47県決勝が揃う
        Assert.True(catalog.ContainsKey("municipal_small_01"));
        Assert.True(catalog.ContainsKey("standard_01"));
        Assert.True(catalog.ContainsKey("pref_large_01"));
        Assert.True(catalog.ContainsKey("koshien"));
        Assert.True(catalog.ContainsKey("kanagawa_final"));
        Assert.True(catalog.Count >= 50);

        // 甲子園は両翼狭め＋中間深めの変則
        var koshien = catalog["koshien"];
        Assert.Equal(StadiumTier.National, koshien.Tier);
        Assert.Equal(95, koshien.LeftM, 6);
        Assert.Equal(118, koshien.CenterM, 6);
    }

    /// <summary>
    /// 甲子園の C#既定（<see cref="Stadium.Koshien"/>）と data/stadiums.yaml が一致すること（不変条件#4）。
    /// 実ゲームは YAML を読まず C#既定で走るので、片方だけ動かすと<b>実ゲームだけ別の球場で試合をする</b>。
    /// </summary>
    [Fact]
    public void KoshienDefault_MatchesTheRepositoryYaml()
    {
        var path = TestData.Find("stadiums.yaml");
        var yaml = StadiumCatalogLoader.LoadCatalog(path)["koshien"];
        var code = Stadium.Koshien;

        Assert.Equal(yaml.Id, code.Id);
        Assert.Equal(yaml.Name, code.Name);
        Assert.Equal(yaml.Tier, code.Tier);
        Assert.Equal(yaml.Model, code.Model);
        Assert.Equal(yaml.LeftM, code.LeftM, 6);
        Assert.Equal(yaml.RightM, code.RightM, 6);
        Assert.Equal(yaml.CenterM, code.CenterM, 6);
        Assert.Equal(yaml.FenceHeightM, code.FenceHeightM, 6);
        // 全項目（風の癖・土の色・屋内・モデルも）。別 id で同じ球場を使うものは id と格だけ YAML 側に合わせて比べる（issue #3090）。
        Assert.Equal(yaml, code with { Id = yaml.Id, Tier = yaml.Tier });
    }

    /// <summary>
    /// 明治神宮野球場の C#既定（<see cref="Stadium.Jingu"/>）と data/stadiums.yaml が一致すること（不変条件#4・issue #904）。
    /// 実ゲームは YAML を読まず C#既定で神宮大会・東京の準決勝/決勝を戦う。3Dモデル名（model）も揃える。
    /// 東西東京の決勝（同じ球場）も寸法とモデルが同じであること。
    /// </summary>
    [Theory]
    [InlineData("jingu")]
    [InlineData("higashi_tokyo_final")]
    [InlineData("nishi_tokyo_final")]
    public void JinguDefault_MatchesTheRepositoryYaml(string id)
    {
        var path = TestData.Find("stadiums.yaml");
        var yaml = StadiumCatalogLoader.LoadCatalog(path)[id];
        var code = Stadium.Jingu;

        if (id == "jingu")
        {
            Assert.Equal(yaml.Id, code.Id);
            Assert.Equal(yaml.Tier, code.Tier);
        }
        Assert.Equal(yaml.Name, code.Name);
        Assert.Equal(yaml.Model, code.Model);
        Assert.Equal(yaml.LeftM, code.LeftM, 6);
        Assert.Equal(yaml.RightM, code.RightM, 6);
        Assert.Equal(yaml.CenterM, code.CenterM, 6);
        Assert.Equal(yaml.FenceHeightM, code.FenceHeightM, 6);
        // 全項目（風の癖・土の色・屋内・モデルも）。別 id で同じ球場を使うものは id と格だけ YAML 側に合わせて比べる（issue #3090）。
        Assert.Equal(yaml, code with { Id = yaml.Id, Tier = yaml.Tier });
    }

    /// <summary>
    /// 横浜スタジアムの C#既定（<see cref="Stadium.Yokohama"/>）と data/stadiums.yaml の <c>kanagawa_final</c> が
    /// 一致すること（不変条件#4・issue #956）。3Dモデル名（model）の実体 data/stadiums/yokohama.obj も在ること。
    /// </summary>
    [Fact]
    public void YokohamaDefault_MatchesTheRepositoryYaml()
    {
        var path = TestData.Find("stadiums.yaml");
        var yaml = StadiumCatalogLoader.LoadCatalog(path)["kanagawa_final"];
        var code = Stadium.Yokohama;

        Assert.Equal(yaml.Id, code.Id);
        Assert.Equal(yaml.Name, code.Name);
        Assert.Equal(yaml.Tier, code.Tier);
        Assert.Equal(yaml.Model, code.Model);
        Assert.Equal("yokohama", code.Model);
        Assert.Equal(yaml.LeftM, code.LeftM, 6);
        Assert.Equal(yaml.RightM, code.RightM, 6);
        Assert.Equal(yaml.CenterM, code.CenterM, 6);
        Assert.Equal(yaml.FenceHeightM, code.FenceHeightM, 6);
        // 全項目（風の癖・土の色・屋内・モデルも）。別 id で同じ球場を使うものは id と格だけ YAML 側に合わせて比べる（issue #3090）。
        Assert.Equal(yaml, code with { Id = yaml.Id, Tier = yaml.Tier });

        var dataDir = System.IO.Path.GetDirectoryName(path)!;
        Assert.True(System.IO.File.Exists(System.IO.Path.Combine(dataDir, "stadiums", "yokohama.obj")));
    }

    /// <summary>
    /// 北海道ボールパークの C#既定（<see cref="Stadium.HokkaidoBallpark"/>）と data/stadiums.yaml の
    /// 北北海道・南北海道の決勝が一致すること（不変条件#4・issue #959）。左右非対称（97/99）。
    /// 3Dモデル（model）の実体 data/stadiums/hokkaido_ballpark.obj が在り、焼いた寸法も判定と同じであること。
    /// </summary>
    [Theory]
    [InlineData("kita_hokkaido_final")]
    [InlineData("minami_hokkaido_final")]
    public void HokkaidoBallparkDefault_MatchesTheRepositoryYaml(string id)
    {
        var path = TestData.Find("stadiums.yaml");
        var yaml = StadiumCatalogLoader.LoadCatalog(path)[id];
        var code = Stadium.HokkaidoBallpark;

        Assert.Equal(yaml.Name, code.Name);
        Assert.Equal(yaml.Tier, code.Tier);
        Assert.Equal(yaml.Model, code.Model);
        Assert.Equal("hokkaido_ballpark", code.Model);
        Assert.Equal(yaml.LeftM, code.LeftM, 6);
        Assert.Equal(yaml.RightM, code.RightM, 6);
        Assert.Equal(yaml.CenterM, code.CenterM, 6);
        Assert.Equal(yaml.FenceHeightM, code.FenceHeightM, 6);
        // 全項目（風の癖・土の色・屋内・モデルも）。別 id で同じ球場を使うものは id と格だけ YAML 側に合わせて比べる（issue #3090）。
        Assert.Equal(yaml, code with { Id = yaml.Id, Tier = yaml.Tier });
        Assert.NotEqual(code.LeftM, code.RightM);

        var dataDir = System.IO.Path.GetDirectoryName(path)!;
        var obj = System.IO.Path.Combine(dataDir, "stadiums", "hokkaido_ballpark.obj");
        Assert.True(System.IO.File.Exists(obj));
        Assert.Contains(System.IO.File.ReadLines(obj).Take(3), l => l.StartsWith("# kokosim: left=97 right=99 center=121 "));
    }

    /// <summary>
    /// 宮城球場の C#既定（<see cref="Stadium.Miyagi"/>）と data/stadiums.yaml の <c>miyagi_final</c> が
    /// 一致すること（不変条件#4・issue #961）。3Dモデル（model）の実体 data/stadiums/miyagi.obj が在り、
    /// 焼いた寸法も判定と同じであること。
    /// </summary>
    [Fact]
    public void MiyagiDefault_MatchesTheRepositoryYaml()
    {
        var path = TestData.Find("stadiums.yaml");
        var yaml = StadiumCatalogLoader.LoadCatalog(path)["miyagi_final"];
        var code = Stadium.Miyagi;

        Assert.Equal(yaml.Id, code.Id);
        Assert.Equal(yaml.Name, code.Name);
        Assert.Equal(yaml.Tier, code.Tier);
        Assert.Equal(yaml.Model, code.Model);
        Assert.Equal("miyagi", code.Model);
        Assert.Equal(yaml.LeftM, code.LeftM, 6);
        Assert.Equal(yaml.RightM, code.RightM, 6);
        Assert.Equal(yaml.CenterM, code.CenterM, 6);
        Assert.Equal(yaml.FenceHeightM, code.FenceHeightM, 6);
        // 全項目（風の癖・土の色・屋内・モデルも）。別 id で同じ球場を使うものは id と格だけ YAML 側に合わせて比べる（issue #3090）。
        Assert.Equal(yaml, code with { Id = yaml.Id, Tier = yaml.Tier });

        var dataDir = System.IO.Path.GetDirectoryName(path)!;
        var obj = System.IO.Path.Combine(dataDir, "stadiums", "miyagi.obj");
        Assert.True(System.IO.File.Exists(obj));
        Assert.Contains(System.IO.File.ReadLines(obj).Take(3), l => l.StartsWith("# kokosim: wing=100.1 center=122 "));
    }

    /// <summary>
    /// 広島市民球場の C#既定（<see cref="Stadium.Hiroshima"/>）と data/stadiums.yaml の <c>hiroshima_final</c> が
    /// 一致すること（不変条件#4・issue #963）。3Dモデルの実体 data/stadiums/hiroshima.obj が在り、焼いた寸法も判定と同じであること。
    /// </summary>
    [Fact]
    public void HiroshimaDefault_MatchesTheRepositoryYaml()
    {
        var path = TestData.Find("stadiums.yaml");
        var yaml = StadiumCatalogLoader.LoadCatalog(path)["hiroshima_final"];
        var code = Stadium.Hiroshima;

        Assert.Equal(yaml.Id, code.Id);
        Assert.Equal(yaml.Name, code.Name);
        Assert.Equal(yaml.Tier, code.Tier);
        Assert.Equal(yaml.Model, code.Model);
        Assert.Equal("hiroshima", code.Model);
        Assert.Equal(yaml.LeftM, code.LeftM, 6);
        Assert.Equal(yaml.RightM, code.RightM, 6);
        Assert.Equal(yaml.CenterM, code.CenterM, 6);
        Assert.Equal(yaml.FenceHeightM, code.FenceHeightM, 6);
        // 全項目（風の癖・土の色・屋内・モデルも）。別 id で同じ球場を使うものは id と格だけ YAML 側に合わせて比べる（issue #3090）。
        Assert.Equal(yaml, code with { Id = yaml.Id, Tier = yaml.Tier });

        var dataDir = System.IO.Path.GetDirectoryName(path)!;
        var obj = System.IO.Path.Combine(dataDir, "stadiums", "hiroshima.obj");
        Assert.True(System.IO.File.Exists(obj));
        Assert.Contains(System.IO.File.ReadLines(obj).Take(3), l => l.StartsWith("# kokosim: left=101 right=100 center=122 "));
    }

    /// <summary>
    /// 秋季県大会の準決勝・決勝の会場の C#既定（<see cref="Stadium.AutumnFinals"/>）と data/stadiums.yaml の
    /// <c>&lt;県&gt;_autumn_final</c> が全件一致すること（不変条件#4・issue #1020）。実ゲームは YAML を読まず C#既定で走る。
    /// 屋内（<c>indoor</c>）も揃える＝片方だけ屋内だと実ゲームだけ札幌ドームに気温が効く。
    /// </summary>
    [Fact]
    public void AutumnFinalDefaults_MatchTheRepositoryYaml()
    {
        var path = TestData.Find("stadiums.yaml");
        var catalog = StadiumCatalogLoader.LoadCatalog(path);
        var yamlIds = catalog.Keys.Where(k => k.EndsWith("_autumn_final")).OrderBy(k => k).ToList();
        var codeIds = Stadium.AutumnFinals.Values.Select(s => s.Id).OrderBy(k => k).ToList();
        Assert.Equal(yamlIds, codeIds);   // YAML に足した秋の会場を C# が取りこぼさない（逆も）

        foreach (var code in Stadium.AutumnFinals.Values)
        {
            var yaml = catalog[code.Id];
            Assert.Equal(yaml, code);   // record の値等価＝id・名前・tier・寸法・風・モデル・屋内の全部
        }
        Assert.True(catalog["hokkaido_autumn_final"].Indoor);
        Assert.Single(catalog.Values, s => s.Indoor);
    }

    /// <summary>
    /// 秋の会場の県（<see cref="Stadium.AutumnFinals"/> のキー）が YAML の id の県名と一致すること。
    /// 県IDは data/prefectures.yaml の JIS 順（0基点）。北海道は秋季全道大会＝<c>hokkaido_autumn_final</c>。
    /// </summary>
    [Fact]
    public void AutumnFinals_AreKeyedByTheMatchingPrefecture()
    {
        var path = TestData.Find("prefectures.yaml");
        var names = System.IO.File.ReadLines(path)
            .Select(l => System.Text.RegularExpressions.Regex.Match(l, @"id:\s*(\d+),\s*name:\s*(\w+)"))
            .Where(m => m.Success)
            .ToDictionary(m => int.Parse(m.Groups[1].Value), m => m.Groups[2].Value);
        Assert.Equal(47, names.Count);
        foreach (var (pref, st) in Stadium.AutumnFinals)
            Assert.Equal(names[pref] + "_autumn_final", st.Id);
    }

    /// <summary>
    /// 夏の会場の県（<see cref="Stadium.SummerFinals"/> のキー）が YAML の id の県名と一致すること（issue #3090）。
    /// 県を取り違えて登録すると別の県の球場（柵の距離も違う）で試合をするが、期待値を同じ表から作るテストでは見つからない。
    /// あわせて、個別のプロパティを持つ5県（北海道・宮城・東京・神奈川・広島）と合わせて47県を過不足なく覆うこと。
    /// </summary>
    [Fact]
    public void SummerFinals_AreKeyedByTheMatchingPrefecture_AndCoverAll47()
    {
        var path = TestData.Find("prefectures.yaml");
        var names = System.IO.File.ReadLines(path)
            .Select(l => System.Text.RegularExpressions.Regex.Match(l, @"id:\s*(\d+),\s*name:\s*(\w+)"))
            .Where(m => m.Success)
            .ToDictionary(m => int.Parse(m.Groups[1].Value), m => m.Groups[2].Value);
        Assert.Equal(47, names.Count);
        foreach (var (pref, st) in Stadium.SummerFinals)
            Assert.Equal(names[pref] + "_final", st.Id);

        var individual = new[] { 0, 3, 12, 13, 33 };   // 北海道（南北で別）・宮城・東京・神奈川・広島
        Assert.All(individual, k => Assert.False(Stadium.SummerFinals.ContainsKey(k)));
        Assert.Equal(Enumerable.Range(0, 47), Stadium.SummerFinals.Keys.Concat(individual).OrderBy(x => x));
    }

    /// <summary>
    /// 専用の3Dモデルを持つ夏の会場（<see cref="Stadium.SummerFinals"/>）の C#既定と data/stadiums.yaml が全件一致し（不変条件#4）、
    /// 3Dモデルの実体（obj・mtl・座席の列）が在り、焼いた寸法も判定と同じであること。
    /// </summary>
    [Fact]
    public void SummerFinalDefaults_MatchTheRepositoryYaml()
    {
        var path = TestData.Find("stadiums.yaml");
        var catalog = StadiumCatalogLoader.LoadCatalog(path);
        var dir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path)!, "stadiums");
        Assert.NotEmpty(Stadium.SummerFinals);
        foreach (var code in Stadium.SummerFinals.Values)
        {
            Assert.Equal(catalog[code.Id], code);
            foreach (var ext in new[] { ".obj", ".mtl", ".seats.tsv" })
                Assert.True(System.IO.File.Exists(System.IO.Path.Combine(dir, code.Model + ext)), code.Model + ext);
            var size = code.LeftM == code.RightM ? $"wing={code.LeftM}" : $"left={code.LeftM} right={code.RightM}";
            Assert.Contains(System.IO.File.ReadLines(System.IO.Path.Combine(dir, code.Model + ".obj")).Take(3),
                l => l.StartsWith($"# kokosim: {size} center={code.CenterM} "));
        }
    }

    /// <summary>
    /// 汎用ティア球場（<see cref="Stadium.MunicipalSmall01"/>/<see cref="Stadium.MunicipalSmall02"/>/
    /// <see cref="Stadium.PrefLarge"/>）の C#既定と data/stadiums.yaml が一致すること（不変条件#4）。
    /// 実ゲーム（<c>RegionalStadiumTier</c> 経由）は YAML を読まず C#既定で走るので、片方だけ動かすと
    /// 実ゲームだけ別の寸法で試合をする。
    /// </summary>
    [Theory]
    [InlineData("municipal_small_01")]
    [InlineData("municipal_small_02")]
    [InlineData("pref_large_01")]
    public void RegionalTierDefaults_MatchTheRepositoryYaml(string id)
    {
        var path = TestData.Find("stadiums.yaml");
        var yaml = StadiumCatalogLoader.LoadCatalog(path)[id];
        var code = id switch
        {
            "municipal_small_01" => Stadium.MunicipalSmall01,
            "municipal_small_02" => Stadium.MunicipalSmall02,
            "pref_large_01" => Stadium.PrefLarge,
            _ => throw new System.ArgumentException(id),
        };

        Assert.Equal(yaml.Id, code.Id);
        Assert.Equal(yaml.Name, code.Name);
        Assert.Equal(yaml.Tier, code.Tier);
        Assert.Equal(yaml.LeftM, code.LeftM, 6);
        Assert.Equal(yaml.RightM, code.RightM, 6);
        Assert.Equal(yaml.CenterM, code.CenterM, 6);
        Assert.Equal(yaml.FenceHeightM, code.FenceHeightM, 6);
        // 全項目（風の癖・土の色・屋内・モデルも）。別 id で同じ球場を使うものは id と格だけ YAML 側に合わせて比べる（issue #3090）。
        Assert.Equal(yaml, code with { Id = yaml.Id, Tier = yaml.Tier });
        Assert.Equal(yaml.Soil, code.Soil);   // 表示専用の土の色も揃える（実ゲームは C#既定で走る）
    }

    /// <summary>
    /// 甲子園と既定の球場（<see cref="FieldGeometry"/> の初期値）の関係を固定する。
    ///
    /// <para><b>距離は既に同じ</b>（95/95/118）＝既定の球場がもともと甲子園の寸法で書かれている。
    /// 違うのは<b>フェンス高だけ</b>（既定4.0m に対し甲子園2.6m）で、実ゲームで甲子園の寸法を使うと
    /// 効くのはこの1.4mである。夏・秋の県大会は <c>RegionalStadiumTier</c> 配線後は既定を離れて
    /// 汎用ティア球場（<see cref="RegionalTierDefaults_MatchTheRepositoryYaml"/>）を使うが、
    /// 地区大会・神宮大会・大会外の試合はまだこの既定のまま（<c>MatchStadium.Default</c>）。</para>
    /// </summary>
    [Fact]
    public void Koshien_DiffersFromTheDefaultField_OnlyInFenceHeight()
    {
        var koshien = Stadium.Koshien.ToFieldGeometry();
        var standard = new FieldGeometry();

        Assert.Equal(standard.LeftFenceM, koshien.LeftFenceM, 6);
        Assert.Equal(standard.RightFenceM, koshien.RightFenceM, 6);
        Assert.Equal(standard.CenterFenceM, koshien.CenterFenceM, 6);
        Assert.True(koshien.FenceHeightM < standard.FenceHeightM,
            $"甲子園のフェンス({koshien.FenceHeightM}m)が既定({standard.FenceHeightM}m)より低くない");
    }
}
