using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>
/// 47都道府県の対応表（<see cref="PrefectureNames"/>）。ローマ字名と日本語名は同じ JIS順で
/// 並んでいなければ、校名語彙（ローマ字キー）と表示（日本語）が別の県を指す。
/// ズレても例外は出ず「地名は青森なのに県名は岩手」になるだけなので、ここで固定する。
/// </summary>
public sealed class PrefectureNamesTests
{
    /// <summary>テスト側の正解表（ローマ字 → 日本語）。本体の並びとは別に手で書く。</summary>
    private static readonly IReadOnlyList<(string Romaji, string Japanese)> Expected = new[]
    {
        ("hokkaido", "北海道"), ("aomori", "青森県"), ("iwate", "岩手県"), ("miyagi", "宮城県"),
        ("akita", "秋田県"), ("yamagata", "山形県"), ("fukushima", "福島県"),
        ("ibaraki", "茨城県"), ("tochigi", "栃木県"), ("gunma", "群馬県"), ("saitama", "埼玉県"),
        ("chiba", "千葉県"), ("tokyo", "東京都"), ("kanagawa", "神奈川県"),
        ("niigata", "新潟県"), ("toyama", "富山県"), ("ishikawa", "石川県"), ("fukui", "福井県"),
        ("yamanashi", "山梨県"), ("nagano", "長野県"),
        ("gifu", "岐阜県"), ("shizuoka", "静岡県"), ("aichi", "愛知県"), ("mie", "三重県"),
        ("shiga", "滋賀県"), ("kyoto", "京都府"), ("osaka", "大阪府"), ("hyogo", "兵庫県"),
        ("nara", "奈良県"), ("wakayama", "和歌山県"),
        ("tottori", "鳥取県"), ("shimane", "島根県"), ("okayama", "岡山県"), ("hiroshima", "広島県"),
        ("yamaguchi", "山口県"),
        ("tokushima", "徳島県"), ("kagawa", "香川県"), ("ehime", "愛媛県"), ("kochi", "高知県"),
        ("fukuoka", "福岡県"), ("saga", "佐賀県"), ("nagasaki", "長崎県"), ("kumamoto", "熊本県"),
        ("oita", "大分県"), ("miyazaki", "宮崎県"), ("kagoshima", "鹿児島県"), ("okinawa", "沖縄県"),
    };

    [Fact]
    public void JapaneseAndRomaji_HaveSameLengthAndOrder()
    {
        Assert.Equal(47, PrefectureNames.JisOrder.Count);
        Assert.Equal(47, PrefectureNames.Japanese.Count);

        // 47県すべてを突き合わせる（青森と岩手の入れ替わり等を捕まえる）。
        Assert.Equal(Expected.Count, Expected.Select(e => e.Romaji).Distinct().Count());
        Assert.Equal(47, Expected.Count);
        Assert.Equal(PrefectureNames.JisOrder.ToHashSet(), Expected.Select(e => e.Romaji).ToHashSet());
        foreach (var (romaji, japanese) in Expected)
            Assert.Equal(japanese, PrefectureNames.JapaneseOf(PrefectureNames.IdOf(romaji)));
    }

    [Fact]
    public void JapaneseNames_AreDistinct()
        => Assert.Equal(47, PrefectureNames.Japanese.Distinct().Count());

    /// <summary>
    /// data/prefectures.yaml（大会フォーマットの正典）と engine の定数表が同じ並びであること。
    /// ズレると「秋季大会の枠は青森なのに画面の県名は岩手」になり、例外も出ないまま食い違う。
    /// </summary>
    [Fact]
    public void Yaml_AndConstantTable_AreAligned()
    {
        var table = KokoSim.Config.PrefectureTableLoader.LoadFromFile(
            TestData.Find("prefectures.yaml"));

        Assert.Equal(47, table.Prefectures.Count);
        foreach (var info in table.Prefectures)
        {
            Assert.Equal(PrefectureNames.JisOrder[info.Id], info.Name);
            Assert.NotEqual("", PrefectureNames.JapaneseOf(info.Id));
            Assert.Equal(info.Region, PrefectureNames.RegionOf(info.Id));
        }
    }

    /// <summary>10地区（regional-tournaments.yaml の region キー）のいずれかに必ず属し、余分な地区名が無いこと。</summary>
    [Fact]
    public void RegionOf_CoversAllTenRegions_NoStrayNames()
    {
        var known = new HashSet<string>
        {
            "hokkaido", "tohoku", "kanto", "tokyo", "hokushinetsu",
            "tokai", "kinki", "chugoku", "shikoku", "kyushu",
        };
        Assert.Equal(47, PrefectureNames.RegionRomaji.Count);
        Assert.All(PrefectureNames.RegionRomaji, r => Assert.Contains(r, known));
        Assert.Equal(known, PrefectureNames.RegionRomaji.Distinct().ToHashSet());
    }

    [Fact]
    public void JapaneseOf_OutOfRange_ReturnsEmpty()
    {
        Assert.Equal("", PrefectureNames.JapaneseOf(-1));
        Assert.Equal("", PrefectureNames.JapaneseOf(47));
    }

    /// <summary>生成される全国の県が実名を持つこと（旧「第N県」のプレースホルダを残さない）。</summary>
    [Fact]
    public void GeneratedNation_UsesRealPrefectureNames()
    {
        var nation = NationGenerator.Generate(
            new SchoolNameVocab(), new NationCoefficients(), new Xoshiro256Random(2026));

        Assert.Equal(47, nation.Prefectures.Count);
        foreach (var p in nation.Prefectures)
        {
            Assert.Equal(PrefectureNames.JapaneseOf(p.Id), p.Name);
            Assert.DoesNotContain("第", p.Name);
        }
    }

    /// <summary>
    /// 夏の地区名も実名になること。北海道・東京だけ分割名（北北海道／東東京…）を持ち、
    /// それ以外は県名をそのまま使う＝片方だけプレースホルダ、が起きない。
    /// </summary>
    [Fact]
    public void SummerRegions_UseRealNames()
    {
        var prefectures = new List<Prefecture>();
        for (var i = 0; i < 47; i++) prefectures.Add(new Prefecture(i, PrefectureNames.JapaneseOf(i), 80));

        var regions = SummerRegions.Build(prefectures);
        var names = regions.Select(r => r.Name).ToList();

        Assert.Contains("北北海道", names);
        Assert.Contains("南北海道", names);
        Assert.Contains("東東京", names);
        Assert.Contains("西東京", names);
        Assert.Contains("神奈川県", names);
        Assert.DoesNotContain(names, n => n.Contains("第"));
    }
}
