using KokoSim.Balance;
using KokoSim.Config;
using KokoSim.Engine.Analytics.Metrics;
using Xunit;

namespace KokoSim.Engine.Tests.Balance;

/// <summary>
/// 指標の期待・効いていない能力・段の逆転の判定（設計書25 段階3）。手で組んだセルで判定の式だけを見る（日常ループ）。
/// 実測での判定は Heavy（<see cref="AbilitySensitivityTests"/>・<see cref="AbilityLadderTests"/>）。
/// </summary>
public class AbilityExpectationTests
{
    private const string Yaml = """
        ability_sensitivity:
          abilities:
            discipline:
              metrics:
                C3: { expect: down, min: 0.05 }
                A16: { expect: up, min: 0.02 }
          inert_exempt:
            bunt: 均一チームでは犠打の場面が少ない
          known_defects:
            - { ability: discipline, side: "metric:A16", issue: 1, note: テスト }
        """;

    private static AbilitySweep.Cell Cell(string id, double value, params (string Metric, double V, double Se)[] metrics)
        => new(id, id, value, 1000, new AbilitySweep.Totals(), new AbilitySweep.Totals(), 0, 0,
            new AbilityMetricMatrix.MetricSet(
                metrics.ToDictionary(m => m.Metric, m => new MetricValue(m.Metric, m.V, null, null, MetricState.Normal)),
                metrics.ToDictionary(m => m.Metric, m => m.Se)));

    private static AbilitySweep.Condition Cond(string id) => AbilitySweep.Conditions.Single(c => c.Id == id);

    [Fact]
    public void Loader_ReadsMetricsAndInertExempt()
    {
        var t = BalanceTargetsLoader.ParseAbilitySensitivity(Yaml);
        var d = t.Abilities["discipline"].Metrics;
        Assert.Equal(new MetricExpectation(SensitivityDirection.Down, 0.05), d["C3"]);
        Assert.Equal(new MetricExpectation(SensitivityDirection.Up, 0.02), d["A16"]);
        Assert.Equal("均一チームでは犠打の場面が少ない", t.InertExempt["bunt"]);
    }

    [Fact]
    public void Loader_RejectsUnknownMetric_AndInertExemptWithoutReason()
    {
        Assert.Throws<InvalidDataException>(() => BalanceTargetsLoader.ParseAbilitySensitivity("""
            ability_sensitivity:
              abilities:
                discipline: { metrics: { NOPE: { expect: down, min: 0.05 } } }
            """));
        Assert.Throws<InvalidDataException>(() => BalanceTargetsLoader.ParseAbilitySensitivity("""
            ability_sensitivity:
              inert_exempt:
                bunt: ""
            """));
    }

    [Fact]
    public void Evaluate_JudgesMetricsInTheExpectedDirection()
    {
        var t = BalanceTargetsLoader.ParseAbilitySensitivity(Yaml);
        var low = Cell("discipline", 20, ("C3", 0.40, 0.005), ("A16", 0.050, 0.003));
        var high = Cell("discipline", 80, ("C3", 0.27, 0.005), ("A16", 0.060, 0.003));
        var r = new AbilitySweep.Result(1000, 1, low, new[] { (Cond("discipline"), low, high) },
            Array.Empty<AbilitySweep.Cell>(), Array.Empty<AbilitySweep.Cell>());

        var v = AbilitySweep.Evaluate(r, t).ToDictionary(x => x.Side);
        Assert.True(v["metric:C3"].Pass);                       // 0.40→0.27＝下がる向きに 0.13（最低 0.05）
        Assert.Equal(0.13, v["metric:C3"].Effect, 6);
        Assert.False(v["metric:A16"].Pass);                     // 0.01 しか上がらない（最低 0.02）
        Assert.Equal(1, v["metric:A16"].KnownIssue);
    }

    [Fact]
    public void Evaluate_FailsWhenTheMetricHasNoValue()
    {
        var t = BalanceTargetsLoader.ParseAbilitySensitivity(Yaml);
        var low = Cell("discipline", 20, ("A16", 0.05, 0.003));     // C3 が出ていない
        var high = Cell("discipline", 80, ("A16", 0.11, 0.003));
        var r = new AbilitySweep.Result(1000, 1, low, new[] { (Cond("discipline"), low, high) },
            Array.Empty<AbilitySweep.Cell>(), Array.Empty<AbilitySweep.Cell>());
        var c3 = AbilitySweep.Evaluate(r, t).Single(x => x.Side == "metric:C3");
        Assert.False(c3.Pass);
        Assert.True(double.IsNaN(c3.Effect));
    }

    [Fact]
    public void InertAbilities_SkipsInertExempt_AndFindsTheRest()
    {
        var t = BalanceTargetsLoader.ParseAbilitySensitivity(Yaml);
        var same = Cell("x", 20, ("C3", 0.30, 0.01));
        var r = new AbilitySweep.Result(1000, 1, same,
            new[] { (Cond("bunt"), same, same), (Cond("contact"), same, same) },
            Array.Empty<AbilitySweep.Cell>(), Array.Empty<AbilitySweep.Cell>());
        var inert = AbilitySweep.InertAbilities(r, t).Select(x => x.Ability).ToList();
        Assert.Equal(new[] { "contact" }, inert);
    }

    [Fact]
    public void LadderReversals_FlagAStepAgainstTheExpectation_BeyondTheNoise()
    {
        var t = BalanceTargetsLoader.ParseAbilitySensitivity(Yaml);
        // 期待は C3 が下がる。35→50 で 0.03 上がる（揺れ√2×0.005≈0.007 の4倍）＝逆転。65→80 の +0.005 は揺れの中。
        var ladder = new[] { 20.0, 35, 50, 65, 80 }.Zip(new[] { 0.40, 0.36, 0.39, 0.30, 0.305 },
            (lv, v) => Cell("discipline", lv, ("C3", v, 0.005))).ToList();
        var r = new AbilitySweep.Result(1000, 1, ladder[2], new[] { (Cond("discipline"), ladder[0], ladder[^1]) },
            Array.Empty<AbilitySweep.Cell>(), Array.Empty<AbilitySweep.Cell>(),
            new[] { (Cond("discipline"), (IReadOnlyList<AbilitySweep.Cell>)ladder) });
        var rev = Assert.Single(AbilitySweep.LadderReversals(r, t));
        Assert.Equal(("C3", 35.0, 50.0), (rev.MetricId, rev.From, rev.To));
    }

    [Fact]
    public void LadderReversals_DoNotFlagAStepBetween2And3Sigma()
    {
        var t = BalanceTargetsLoader.ParseAbilitySensitivity(Yaml);
        // 35→50 で +0.025・揺れ √2×0.01≈0.0141 の約1.8σ（2σ未満）、65→80 で +0.04＝約2.8σ（2σ超・3σ未満）。3σ では見ない。
        var v = new[] { 0.40, 0.36, 0.385, 0.30, 0.34 };
        var ladder = new[] { 20.0, 35, 50, 65, 80 }.Zip(v, (lv, x) => Cell("discipline", lv, ("C3", x, 0.01))).ToList();
        var r = new AbilitySweep.Result(1000, 1, ladder[2], new[] { (Cond("discipline"), ladder[0], ladder[^1]) },
            Array.Empty<AbilitySweep.Cell>(), Array.Empty<AbilitySweep.Cell>(),
            new[] { (Cond("discipline"), (IReadOnlyList<AbilitySweep.Cell>)ladder) });
        Assert.Empty(AbilitySweep.LadderReversals(r, t));
        Assert.Equal(2, AbilitySweep.LadderReversals(r, t, noiseZ: 1.5).Count);
    }

    [Fact]
    public void LadderReversals_SkipAStepWhoseNoiseIsUnknown()
    {
        var t = BalanceTargetsLoader.ParseAbilitySensitivity(Yaml);
        // 35→50 は大きく逆向きだが、50 の段に揺れが無い（値が出た組が足りない）ので比べない。
        var v = new[] { 0.40, 0.36, 0.45, 0.30, 0.30 };
        var ladder = new[] { 20.0, 35, 50, 65, 80 }.Zip(v, (lv, x) => Cell("discipline", lv, ("C3", x, 0.005))).ToList();
        ladder[2] = ladder[2] with { Metrics = new AbilityMetricMatrix.MetricSet(
            new Dictionary<string, MetricValue> { ["C3"] = new MetricValue("C3", 0.45, null, null, MetricState.Normal) },
            new Dictionary<string, double>()) };
        var r = new AbilitySweep.Result(1000, 1, ladder[2], new[] { (Cond("discipline"), ladder[0], ladder[^1]) },
            Array.Empty<AbilitySweep.Cell>(), Array.Empty<AbilitySweep.Cell>(),
            new[] { (Cond("discipline"), (IReadOnlyList<AbilitySweep.Cell>)ladder) });
        Assert.Empty(AbilitySweep.LadderReversals(r, t));
    }

    [Fact]
    public void KnownDefectProblems_FlagsASideThatNothingCanMatch()
    {
        string Problems(string defect) => string.Join("|", AbilitySweep.KnownDefectProblems(
            BalanceTargetsLoader.ParseAbilitySensitivity($$"""
                ability_sensitivity:
                  abilities:
                    discipline:
                      offense: { expect: up, min_runs: 0.1 }
                      metrics: { C3: { expect: down, min: 0.05 } }
                  known_defects:
                    - { ability: {{defect}}, issue: 1, note: テスト }
                """)));

        Assert.Empty(Problems("discipline, side: offense"));
        Assert.Empty(Problems("discipline, side: \"metric:C3\""));
        Assert.Empty(Problems("discipline, side: \"ladder:C3\""));
        Assert.Empty(Problems("discipline, side: inert"));
        Assert.Empty(Problems("velocity_ladder, side: x"));
        Assert.NotEmpty(Problems("discipline, side: \"metric:C33\""));    // Id の書き間違い
        Assert.NotEmpty(Problems("discipline, side: \"ladder:A16\""));    // 期待に無い指標
        Assert.NotEmpty(Problems("discipline, side: defense"));           // 守備側の期待が無い
        Assert.NotEmpty(Problems("discipline, side: metrik"));            // 書き方が違う
        Assert.NotEmpty(Problems("no_such_ability, side: offense"));
    }
}
