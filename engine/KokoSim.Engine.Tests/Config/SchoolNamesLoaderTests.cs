using System.Text.RegularExpressions;
using KokoSim.Config;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using Xunit;

namespace KokoSim.Engine.Tests.Config;

/// <summary>
/// data/school-names.yaml（県別地名の大規模版）→ 実生成の検証（school-name-vocab-plan.md §検証計画）。
/// ①47県ぶんの県別地名が読める ②各県内で地名が重複しない ③大規模県でも「第N」フォールバックが起きない容量。
/// </summary>
public sealed class SchoolNamesLoaderTests
{
    private static SchoolNameVocab LoadVocab()
        => SchoolNamesLoader.LoadFromFile(
            TestData.Find("school-names.yaml"));

    // UniqueName の連番フォールバックは「第2」等のアラビア数字（public_suffixes の 第一/第二/第三＝漢数字とは別）。
    private static readonly Regex ArabicOrdinalFallback = new(@"第[0-9]");

    [Fact]
    public void RealFile_Provides47PrefecturesWithAmplePlaces()
    {
        var vocab = LoadVocab();
        Assert.Equal(0.30, vocab.PrivateRatio, 6);

        // 47県すべてに県別地名がある（フォールバックに落ちない）。
        for (var id = 0; id < 47; id++)
        {
            Assert.True(vocab.PlacesByPrefecture.ContainsKey(id),
                $"県Id {id} ({PrefectureNames.JisOrder[id]}) の地名が無い");
            var places = vocab.PlacesByPrefecture[id];
            // 容量目安 P≥30（設計計画D）。
            Assert.True(places.Count >= 30,
                $"{PrefectureNames.JisOrder[id]} の地名が {places.Count} 語（30未満）");
            // 県内で地名は一意（同じ母体の乱立を避ける）。
            Assert.Equal(places.Count, places.Distinct().Count());
        }
    }

    /// <summary>ブラウザ版の校名ピッカーの後ろの語（issue #2374）。yaml から読め、1語ごとに短く、地名と同じ字で始まらない。</summary>
    [Fact]
    public void RealFile_ProvidesPickerSuffixes()
    {
        var vocab = LoadVocab();
        Assert.Equal(new[] { "東", "西", "南", "北", "中央", "第一", "商業", "工業", "学園", "学院", "学館" }, vocab.PickerSuffixes);
        Assert.All(vocab.PickerSuffixes, x => Assert.InRange(x.Length, 1, 3));
        Assert.Equal(vocab.PickerSuffixes.Count, vocab.PickerSuffixes.Distinct().Count());
    }

    /// <summary>
    /// 改名の入力上限（<see cref="SchoolNames.MaxStemLength"/>・issue #946）は「全国生成の校名の幹の最長」に揃えてある。
    /// 語彙を足して生成校名がこれより長くなったら、校名の出る欄の幅と上限を見直す合図。
    /// </summary>
    [Fact]
    public void RealFile_GeneratedStemsFitRenameLimit()
    {
        var nation = NationGenerator.Generate(LoadVocab(), new NationCoefficients(), new Xoshiro256Random(2026));
        var longest = nation.Schools.Max(s => SchoolNames.Stem(s.Name).Length);
        Assert.True(longest <= SchoolNames.MaxStemLength,
            $"生成校名の幹の最長 {longest} 字が改名の上限 {SchoolNames.MaxStemLength} 字を超えた");
    }

    [Fact]
    public void RealFile_GeneratesNation_WithoutOrdinalFallback()
    {
        var vocab = LoadVocab();
        var coeff = new NationCoefficients();
        var nation = NationGenerator.Generate(vocab, coeff, new Xoshiro256Random(2026));

        // 全校名が「高校」で終わり、県内一意（既存不変条件の再確認）。
        foreach (var pref in nation.Prefectures)
        {
            var names = nation.InPrefecture(pref.Id).Select(s => s.Name).ToList();
            Assert.Equal(names.Count, names.Distinct().Count());
            Assert.All(names, n => Assert.EndsWith("高校", n));
        }

        // 容量充足の指標: 連番フォールバック（「〇〇第2高校」）が全国で発生しない。
        var fallbackNames = nation.Schools
            .Where(s => ArabicOrdinalFallback.IsMatch(s.Name))
            .Select(s => s.Name)
            .ToList();
        Assert.True(fallbackNames.Count == 0,
            $"連番フォールバックが {fallbackNames.Count} 件発生: {string.Join(", ", fallbackNames.Take(10))}");
    }

    /// <summary>
    /// 素名の重なりの上限。2026-12-26 の実測は 東京12.2%・神奈川11.0%・大阪10.3%・愛知7.7%（固定シード）。
    /// 実測の最大の約1.5倍に置く＝今の語彙は通り、地名を半分にするなど語彙が痩せると赤になる（旧コメントの「1割未満」は成り立っていなかった）。
    /// </summary>
    private const double MaxCollisionRatio = 0.18;

    [Fact]
    public void RealFile_LargePrefectures_HaveHighNameDiversity()
    {
        var vocab = LoadVocab();
        var nation = NationGenerator.Generate(vocab, new NationCoefficients(), new Xoshiro256Random(2026));

        // 東京(12)・神奈川(13)・大阪(26)・愛知(22)＝大規模県で素名の重なり（＝継ぎ足しが要る割合）が小さいこと（単調さの解消）。
        var rows = new List<string>(); var bad = new List<string>();
        foreach (var prefId in new[] { 12, 13, 26, 22 })
        {
            var count = nation.InPrefecture(prefId).Count();
            Assert.True(count > 100, $"{PrefectureNames.JisOrder[prefId]} の校数 {count}");
            // 一意にした後の名前では、継ぎ足し（東・西・第二…）が入るので重なりを測れない。
            // 一意化の前＝校名ジェネレータの素の出力を県の校数ぶん引き、重なって継ぎ足しが要る割合を測る（issue #3068）。
            var rng = new Xoshiro256Random(2026 + (ulong)prefId);
            var bases = Enumerable.Range(0, count).Select(_ => SchoolNameGenerator.Generate(vocab, rng, prefId).Name).ToList();
            var collisionRatio = 1.0 - (double)bases.Distinct().Count() / bases.Count;
            rows.Add($"{PrefectureNames.JisOrder[prefId]} の素名の重なり {collisionRatio:P1}（{bases.Count - bases.Distinct().Count()}/{bases.Count}件）");
            if (collisionRatio >= MaxCollisionRatio) bad.Add(rows[^1]);
        }
        Assert.True(bad.Count == 0, "継ぎ足しが要る割合が上限 " + MaxCollisionRatio.ToString("P0") + " 以上:\n" + string.Join("\n", rows));
    }
}
