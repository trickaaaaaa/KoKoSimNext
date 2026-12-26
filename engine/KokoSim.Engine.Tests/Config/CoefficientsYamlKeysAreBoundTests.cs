using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using KokoSim.Config;
using Xunit;
using YamlDotNet.RepresentationModel;
using YamlDotNet.Serialization.NamingConventions;

namespace KokoSim.Engine.Tests.Config;

/// <summary>
/// data/coefficients.yaml の鍵が<b>すべてローダの DTO に束縛されている</b>こと。
/// ローダは <c>IgnoreUnmatchedProperties()</c> なので、YAML に鍵を足して DTO への1行を忘れると
/// **黙って C# 既定が使われ**、YAML を編集しても sim/Heavy に効かない（2026-08-18 実害: 4本の新規鍵が未束縛だった。
/// <c>CoefficientsDefaultsConsistencyTests</c> は「YAML=既定」なので素通りする）。
/// 各セクションの直下の鍵（scalar/mapping）を DTO の公開プロパティ名（snake_case）と突き合わせる。
/// </summary>
public sealed class CoefficientsYamlKeysAreBoundTests
{
    [Fact]
    public void EveryYamlKey_HasADtoProperty()
    {
        var path = TestData.Find("coefficients.yaml");
        var yaml = new YamlStream();
        using (var reader = new StreamReader(path)) yaml.Load(reader);
        var root = (YamlMappingNode)yaml.Documents[0].RootNode;

        var loaderType = typeof(CoefficientsLoader);
        var dtoType = loaderType.GetNestedType("CoefficientsDto", BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("CoefficientsDto が見つからない");
        var unbound = new List<string>();
        Walk(root, dtoType, "", unbound);

        Assert.True(unbound.Count == 0,
            "data/coefficients.yaml に DTO 未束縛の鍵（YAML を編集しても効かない）:\n" + string.Join("\n", unbound));
    }

    /// <summary>
    /// data/balance-targets.yaml も同じ罠を踏む（実害 2026-08-18: <c>doubles_per_homerun</c> は規約変換だと
    /// <c>doubles_per_home_run</c> になり束縛されず、帯を YAML でいくら動かしても C# 既定 1.30–2.60 が使われていた）。
    /// <c>version</c> だけは束縛の要らないメタ鍵として除外する。
    /// </summary>
    [Fact]
    public void EveryBalanceTargetsKey_HasADtoProperty()
    {
        var path = TestData.Find("balance-targets.yaml");
        var yaml = new YamlStream();
        using (var reader = new StreamReader(path)) yaml.Load(reader);
        var root = (YamlMappingNode)yaml.Documents[0].RootNode;

        var dtoType = typeof(BalanceTargetsLoader).GetNestedType("RootDto", BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("RootDto が見つからない");
        var unbound = new List<string>();
        Walk(root, dtoType, "", unbound);
        unbound.Remove("version");

        Assert.True(unbound.Count == 0,
            "data/balance-targets.yaml に DTO 未束縛の鍵（YAML を編集しても効かない）:\n" + string.Join("\n", unbound));
    }

    /// <summary>
    /// 係数以外のローダ（ドラフト・陣形・氏名・傷病）も同じ罠を踏む（<c>IgnoreUnmatchedProperties()</c>）。
    /// 数値でない鍵（candidate_min_tier 等）は <c>EveryNumericYamlLeaf_ReachesTheModel</c> に見えない（issue #3068）。
    /// </summary>
    [Theory]
    [InlineData("draft.yaml", typeof(DraftLoader), "FileDto")]
    [InlineData("defensive-formations.yaml", typeof(FormationsLoader), "FileDto")]
    [InlineData("player-names.yaml", typeof(PlayerNamesLoader), "RootDto")]
    [InlineData("injuries.yaml", typeof(InjuryCatalogLoader), "FileDto")]
    public void EveryOtherLoaderYamlKey_HasADtoProperty(string file, Type loader, string dtoName)
    {
        var unbound = UnboundKeys(File.ReadAllText(TestData.Find(file)), loader, dtoName);
        Assert.True(unbound.Count == 0, $"data/{file} に DTO 未束縛の鍵（YAML を編集しても効かない）:\n" + string.Join("\n", unbound));
    }

    [Fact]
    public void MisspelledKeys_AreReportedAsUnbound()
    {
        Assert.Equal(new[] { "draft.candidate_min_tire" },
            UnboundKeys("draft:\n  candidate_min_tire: S\n  ability_weight: 1.0\n", typeof(DraftLoader), "FileDto"));
        Assert.Equal(new[] { "formation" },
            UnboundKeys("formation:\n  - zone: bunt\n", typeof(FormationsLoader), "FileDto"));
        Assert.Equal(new[] { "family_name" },
            UnboundKeys("family_name:\n  - value: 佐藤\n", typeof(PlayerNamesLoader), "RootDto"));
    }

    /// <summary>入れ子（能力の期待・指標・組み合わせ・既知の不具合・育成の型）の中の知らない鍵も拾う（issue #3090・元 #2612）。</summary>
    [Theory]
    [InlineData("ability_sensitivity:\n  abilities:\n    contact:\n      offense: { expect: up, min: 2.0 }\n", "ability_sensitivity.abilities.contact.offense.min")]
    [InlineData("ability_sensitivity:\n  abilities:\n    contact:\n      metrics:\n        PC7: { expect: up, min_runs: 1 }\n", "ability_sensitivity.abilities.contact.metrics.PC7.min_runs")]
    [InlineData("ability_sensitivity:\n  abilities:\n    contact:\n      gamez: 3\n", "ability_sensitivity.abilities.contact.gamez")]
    [InlineData("ability_sensitivity:\n  pairs:\n    - { a: contact, b: power, gamez: 3 }\n", "ability_sensitivity.pairs[0].gamez")]
    [InlineData("ability_sensitivity:\n  known_defects:\n    - { ability: contact, side: offense, issue: 1, noet: x }\n", "ability_sensitivity.known_defects[0].noet")]
    [InlineData("growth_shape:\n  archetypes:\n    - { id: a, lable: x }\n", "growth_shape.archetypes[0].lable")]
    public void NestedBalanceTargetsKeys_AreChecked(string yamlText, string expectedPath)
        => Assert.Equal(new[] { expectedPath }, UnboundKeys(yamlText, typeof(BalanceTargetsLoader), "RootDto"));

    /// <summary>下限を書き忘れた／鍵を取り違えた up／down は、0（向きさえ合えば合格）に落とさず読み込みで落とす。</summary>
    [Theory]
    [InlineData("ability_sensitivity:\n  abilities:\n    contact:\n      offense: { expect: up }\n", "min_runs")]
    [InlineData("ability_sensitivity:\n  abilities:\n    contact:\n      offense: { expect: up, min: 2.0 }\n", "min_runs")]
    [InlineData("ability_sensitivity:\n  abilities:\n    contact:\n      metrics:\n        PC7: { expect: down }\n", "min")]
    [InlineData("ability_sensitivity:\n  abilities:\n    contact:\n      metrics:\n        PC7: { expect: down, min_runs: 1 }\n", "min")]
    public void UpDownWithoutLowerBound_Throws(string yamlText, string expectedKey)
    {
        var e = Assert.Throws<InvalidDataException>(() => BalanceTargetsLoader.ParseAbilitySensitivity(yamlText));
        Assert.Contains(expectedKey, e.Message);
    }

    [Fact]
    public void ZeroOrNegativeLowerBound_StillLoads()
    {
        var t = BalanceTargetsLoader.ParseAbilitySensitivity(
            "ability_sensitivity:\n  abilities:\n    contact:\n      offense: { expect: up, min_runs: 0.0 }\n      defense: { expect: down, min_runs: -0.26 }\n");
        Assert.NotNull(t.Abilities["contact"].Offense);
    }

    [Fact]
    public void FormationsLoader_ThrowsWhenNoFormations()
        => Assert.Throws<InvalidDataException>(() => FormationsLoader.Parse("formation:\n  - zone: bunt\n"));

    private static List<string> UnboundKeys(string yamlText, Type loader, string dtoName)
    {
        var yaml = new YamlStream();
        yaml.Load(new StringReader(yamlText));
        var root = (YamlMappingNode)yaml.Documents[0].RootNode;
        var dtoType = loader.GetNestedType(dtoName, BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"{loader.Name}.{dtoName} が見つからない");
        var unbound = new List<string>();
        Walk(root, dtoType, "", unbound);
        return unbound;
    }

    private static bool IsDto(Type t)
        => t.IsClass && t != typeof(string) && !typeof(System.Collections.IEnumerable).IsAssignableFrom(t);

    private static Type? DictionaryValueType(Type t)
        => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Dictionary<,>) && t.GetGenericArguments()[0] == typeof(string)
            ? t.GetGenericArguments()[1] : null;

    private static Type? ListElementType(Type t)
        => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>) ? t.GetGenericArguments()[0] : null;

    /// <summary>
    /// games_10k_summer で上書きできるのは得点・球数・イニングの3つだけ（issue #3065）。
    /// ほかの指標を書くと DTO 未束縛として赤になる（前は GamesDto を共有していたので束縛が通り、値が黙って捨てられた）。
    /// </summary>
    [Fact]
    public void GamesSummer_OnlyRunsPitchesInnings_AreBound()
    {
        var dtoType = typeof(BalanceTargetsLoader).GetNestedType("RootDto", BindingFlags.NonPublic)!;
        var yaml = new YamlStream();
        yaml.Load(new StringReader("""
            games_10k_summer:
              runs_per_team: { min: 1, max: 2 }
              pitches_per_game: { min: 1, max: 2 }
              innings_per_game: { min: 1, max: 2 }
              errors_per_game: { min: 1, max: 2 }
            """));
        var unbound = new List<string>();
        Walk((YamlMappingNode)yaml.Documents[0].RootNode, dtoType, "", unbound);
        Assert.Equal(new[] { "games_10k_summer.errors_per_game" }, unbound);
    }

    private static void Walk(YamlMappingNode node, Type dtoType, string path, List<string> unbound)
    {
        // [YamlMember(Alias=…)] が付いていればその名前、無ければ規約変換（snake_case）で束縛される。
        var props = dtoType.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .ToDictionary(
                p => p.GetCustomAttribute<YamlDotNet.Serialization.YamlMemberAttribute>()?.Alias
                     ?? UnderscoredNamingConvention.Instance.Apply(p.Name),
                p => p, StringComparer.Ordinal);
        foreach (var (k, v) in node.Children)
        {
            var key = ((YamlScalarNode)k).Value ?? "";
            if (!props.TryGetValue(key, out var prop))
            {
                unbound.Add($"{path}{key}");
                continue;
            }
            // 入れ子は DTO（プロパティを持つクラス）の型へ潜る。Dictionary<string,T> は鍵の名前を見ず値だけ、
            // List<T> は要素ごとに潜る（T が DTO のとき。issue #3090: 能力の期待56行ぶんの中の取り違えを拾う）。
            var t = Nullable.GetUnderlyingType(prop.PropertyType) ?? prop.PropertyType;
            if (v is YamlMappingNode child)
            {
                if (IsDto(t)) Walk(child, t, $"{path}{key}.", unbound);
                else if (DictionaryValueType(t) is { } dv && IsDto(dv))
                    foreach (var (ck, cv) in child.Children)
                        if (cv is YamlMappingNode cm) Walk(cm, dv, $"{path}{key}.{((YamlScalarNode)ck).Value}.", unbound);
            }
            else if (v is YamlSequenceNode seq && ListElementType(t) is { } et && IsDto(et))
            {
                var i = 0;
                foreach (var item in seq.Children)
                {
                    if (item is YamlMappingNode im) Walk(im, et, $"{path}{key}[{i}].", unbound);
                    i++;
                }
            }
        }
    }

}
