using KokoSim.Balance;
using KokoSim.Config;
using KokoSim.Engine.Analytics.Metrics;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Balance;

/// <summary>
/// 能力ごとの試合数（issue #2216・2026-12-09 オーナー決定）。yaml の <c>games:</c> を読むこと、掃引がその試合数で測ること
/// （少ない試合数は多い試合数の先頭と同じ試合）、段の逆転のある能力が段の試合数を下回らないこと、余裕の表の計算（日常ループ）。
/// </summary>
public sealed class AbilityGamesTests
{
    private static AbilitySensitivityTargets LoadTargets()
        => BalanceTargetsLoader.LoadAbilitySensitivityFromFile(BalanceRegressionTests.FindDataFile("balance-targets.yaml"));

    [Fact]
    public void Loader_ReadsGamesForAbilitiesPairsAndExtremes()
    {
        var t = BalanceTargetsLoader.ParseAbilitySensitivity("""
            ability_sensitivity:
              abilities:
                contact: { games: 500, offense: { expect: up, min_runs: 1.0 } }
                power: { offense: { expect: up, min_runs: 1.0 } }
              pairs:
                - { a: contact, b: power, games: 250 }
                - { a: power, b: launch }
              extremes:
                games: 100
                games_by_ability: { power: 200 }
            """);
        Assert.Equal(500, t.Abilities["contact"].Games);
        Assert.Null(t.Abilities["power"].Games);
        Assert.Equal(new Dictionary<string, int> { ["contact"] = 500 }, AbilitySweep.GamesByAbility(t));
        Assert.Equal(250, t.Pairs[0].Games);
        Assert.Null(t.Pairs[1].Games);
        Assert.Equal(100, t.ExtremeGames);
        Assert.Equal(200, t.ExtremeGamesByAbility["power"]);
    }

    [Theory]
    [InlineData("""
        ability_sensitivity:
          abilities:
            contact: { games: 0, offense: { expect: up, min_runs: 1.0 } }
        """)]
    [InlineData("""
        ability_sensitivity:
          pairs:
            - { a: contact, b: power, games: -1 }
        """)]
    [InlineData("""
        ability_sensitivity:
          extremes:
            all:
              games: 50
        """)]
    public void Loader_RejectsNonPositiveGames_AndGamesUnderAll(string yaml)
        => Assert.Throws<InvalidDataException>(() => BalanceTargetsLoader.ParseAbilitySensitivity(yaml));

    /// <summary>yaml の試合数は段（<see cref="AbilityMargins.GameSteps"/>）のどれかで、段の逆転のある能力（指標の期待あり）は段の試合数以上。</summary>
    [Fact]
    public void YamlGames_AreOnTheStepsAndKeepTheLadderPrefix()
    {
        var t = LoadTargets();
        foreach (var (id, exp) in t.Abilities)
        {
            if (exp.Games is not { } g) continue;
            Assert.Contains(g, AbilityMargins.GameSteps);
            if (exp.Metrics.Count > 0)
                Assert.True(g >= AbilitySweepHeavy.LadderGames, $"{id}: 段の逆転がある能力は {AbilitySweepHeavy.LadderGames} 試合以上（{g}）");
        }
        foreach (var p in t.Pairs)
            if (p.Games is { } g) Assert.Contains(g, AbilityMargins.GameSteps);
        var catalog = AbilityCatalog.All.Select(a => a.Id).ToHashSet();
        foreach (var id in t.ExtremeGamesByAbility.Keys)
            Assert.True(catalog.Contains(id) || id == AbilityExtremes.AllId, $"extremes.games_by_ability.{id}: 台帳に無い能力");
    }

    /// <summary>能力ごとの試合数で測った両端は、その試合数だけ測ったものとビット単位で同じ（＝既定の試合数の先頭）。</summary>
    [Fact]
    public void RunShared_MeasuresEachAbilityWithItsOwnGames()
    {
        var only = new HashSet<string> { "contact", "pitcher_sense" };
        var ladderOnly = new HashSet<string> { "contact" };
        var (sens, _) = AbilitySweep.RunShared(6, 3, 5UL, only, ladderOnly, includeSeries: false,
            gamesByAbility: new Dictionary<string, int> { ["contact"] = 4 });

        var contact = sens.Abilities.Single(a => a.Condition.Id == "contact");
        var sense = sens.Abilities.Single(a => a.Condition.Id == "pitcher_sense");
        Assert.Equal(4, contact.Low.Games);
        Assert.Equal(6, sense.Low.Games);
        var alone = AbilitySweep.Run(4, 5UL, only: new HashSet<string> { "contact" }, metrics: true, steps: 2, includeSeries: false)
            .Abilities.Single();
        Assert.Equal(alone.Low.RunsFor, contact.Low.RunsFor);
        Assert.Equal(alone.High.RunsAgainst, contact.High.RunsAgainst);
    }

    [Fact]
    public void RunShared_RejectsLadderAbilitiesBelowTheLadderGames()
        => Assert.ThrowsAny<ArgumentException>(() => AbilitySweep.RunShared(6, 3, 1UL,
            new HashSet<string> { "contact" }, new HashSet<string> { "contact" },
            gamesByAbility: new Dictionary<string, int> { ["contact"] = 2 }));

    [Fact]
    public void Extremes_MeasureEachCaseWithItsOwnGames()
    {
        var r = AbilityExtremes.Run(games: 2, seed: 3UL, only: new HashSet<string> { "contact", "power" },
            gamesById: new Dictionary<string, int> { ["power"] = 1 });
        Assert.All(r.Rows.Where(x => x.Id == "contact"), x => Assert.Equal(2, x.Cell!.Games));
        Assert.All(r.Rows.Where(x => x.Id == "power"), x => Assert.Equal(1, x.Cell!.Games));
    }

    // ── 余裕の表 ──

    private static AbilitySweep.Cell Cell(string id, int games, double runsFor, double runsAgainst, params (string Metric, double V, double Se)[] metrics)
        => new(id, id, 0, games,
            new AbilitySweep.Totals { Runs = (long)Math.Round(runsFor * games) },
            new AbilitySweep.Totals { Runs = (long)Math.Round(runsAgainst * games) }, 0, 0,
            new AbilityMetricMatrix.MetricSet(
                metrics.ToDictionary(m => m.Metric, m => new MetricValue(m.Metric, m.V, null, null, MetricState.Normal)),
                metrics.ToDictionary(m => m.Metric, m => m.Se)));

    private static AbilitySweep.Result Result(int games, params (string Id, AbilitySweep.Cell Low, AbilitySweep.Cell High)[] abilities)
        => new(games, 1UL, Cell("baseline", games, 5, 5),
            abilities.Select(a => (AbilitySweep.Conditions.Single(c => c.Id == a.Id), a.Low, a.High)).ToList(),
            Array.Empty<AbilitySweep.Cell>(), Array.Empty<AbilitySweep.Cell>());

    [Fact]
    public void Margins_UseTheRunsNoiseAndTheMetricStdErr_AndScaleWithGames()
    {
        var t = BalanceTargetsLoader.ParseAbilitySensitivity("""
            ability_sensitivity:
              abilities:
                contact: { games: 250, offense: { expect: up, min_runs: 1.0 }, metrics: { C4: { expect: up, min: 0.01 } } }
            """);
        // 得点の効き +2.0（下限 1.0）・揺れ √2×3.2/√1000＝0.1431 → 余裕 6.99σ。C4 は +0.02（下限 0.01）・揺れ √(0.003²+0.004²)＝0.005 → 2σ
        var r = Result(1000, ("contact",
            Cell("contact", 1000, 4.0, 5.0, ("C4", 0.20, 0.003)),
            Cell("contact", 1000, 6.0, 5.0, ("C4", 0.22, 0.004))));
        var rows = AbilityMargins.Compute(r, t);
        var runs = rows.Single(x => x.Side == "offense");
        Assert.Equal(AbilityMetricMatrix.RunsDiffStdErr(1000), runs.Sigma, 12);
        Assert.Equal(1.0 / AbilityMetricMatrix.RunsDiffStdErr(1000), runs.Z, 6);
        var metric = rows.Single(x => x.Side == "metric:C4");
        Assert.Equal(0.005, metric.Sigma, 12);
        Assert.Equal(2.0, metric.Z, 6);
        // 一番きわどいのは指標。3σ に要る試合数＝1000×(3/2)²＝2250 → 段は 3000
        var tight = AbilityMargins.Tightest(rows).Single();
        Assert.Equal("metric:C4", tight.Side);
        Assert.Equal(2250, tight.GamesForTarget!.Value, 6);
        Assert.Equal(3000, AbilityMargins.SufficientStep(tight));
        Assert.Null(AbilityMargins.SufficientStep(tight with { Sigma = 0.01 }));   // 1000×(3/1)²＝9000 → どの段でも足りない
        // 250試合での余裕は 2σ×√(250/1000)＝1σ
        Assert.Equal(1.0, tight.ZAt(250), 6);
        Assert.Contains("⚠", AbilityMargins.Report(r, t, 1000));
    }

    [Fact]
    public void Margins_OfAnInvariant_IsTheRoomUnderTheCap()
    {
        var row = new AbilityMargins.Row("x", "metric:C4", -0.01, 0.04, Invariant: true, Games: 500, Sigma: 0.01);
        Assert.Equal(0.03, row.Slack, 12);
        Assert.Equal(3.0, row.Z, 6);
        Assert.Equal(500, AbilityMargins.SufficientStep(row));
        // 段の逆転のある能力は下限より少なくしない（余裕が 250 で足りても 500）
        var roomy = row with { Sigma = 0.001 };
        Assert.Equal(250, AbilityMargins.SufficientStep(roomy));
        Assert.Equal(AbilityMargins.LadderFloor, AbilityMargins.SufficientStep(roomy, AbilityMargins.LadderFloor));
    }
}
