using KokoSim.Balance;
using KokoSim.Config;
using Xunit;

namespace KokoSim.Engine.Tests.Balance;

/// <summary>
/// 段の逆転（設計書25 §2.4・段階3）。指標の期待を書いた能力を5段（20/35/50/65/80）で測り、隣り合う段で期待と逆向きに
/// 揺れの3倍を超えて動くところが無いことを見張る（途中で効きが逆になる・頭打ちの先で戻る、を見つける）。
///
/// <para>向きと最小幅は <see cref="AbilitySensitivityTests"/>（20/80・1000試合）。こちらは段を増やすぶん試合数を減らす。
/// CI は <c>KOKOSIM_ABILITY_SHARD=k/3</c> で3つに割る（ability-ladder-1〜3）。手元で環境変数なしなら全能力（<see cref="AbilityShard"/>・issue #2165）。既知の逆転は known_defects に <c>side: "ladder:指標Id"</c> で載せる
/// （直ったのに外し忘れると赤）。</para>
/// </summary>
public sealed class AbilityLadderTests
{
    private const int Games = 500;
    private const ulong Seed = 42UL;

    private static readonly Lazy<(AbilitySensitivityTargets Targets, AbilityShard Shard, AbilitySweep.Result Result)> Sweep = new(() =>
    {
        var targets = BalanceTargetsLoader.LoadAbilitySensitivityFromFile(
            BalanceRegressionTests.FindDataFile("balance-targets.yaml"));
        var only = targets.Abilities.Where(a => a.Value.Metrics.Count > 0).Select(a => a.Key).ToHashSet();
        var shard = AbilityShard.FromEnvironment(only);
        // 最速の梯子・球種構成はこのテストでは使わない＝測らない（能力の結果は変わらない）。
        return (targets, shard, AbilitySweep.Run(Games, Seed, coefficientsPath: null, shard.Owned, metrics: true, steps: AbilitySweep.LadderSteps,
            stdErrIds: AbilitySweep.ExpectedMetricIds(targets), includeSeries: false));
    });

    [Trait("Category", "Heavy")]   // 指標の期待がある能力 × 5段 × 500試合
    [Fact]
    public void ExpectedMetrics_DoNotReverseBetweenSteps()
    {
        var (targets, shard, result) = Sweep.Value;
        Assert.NotEmpty(result.Ladders);
        var reversals = AbilitySweep.LadderReversals(result, targets);

        var newOnes = reversals.Where(x => x.KnownIssue is null)
            .Select(x => $"{x.Ability}/{x.MetricId}: {x.From:0}→{x.To:0} で {x.Step:+0.000;-0.000}（揺れ {x.Noise:0.000}）")
            .ToList();
        Assert.True(newOnes.Count == 0,
            "期待と逆向きに動いた段（新しい穴）:\n" + string.Join("\n", newOnes)
            + "\n既知の不具合なら known_defects に side: \"ladder:指標Id\" で issue 番号付きで載せる。");

        var stale = targets.KnownDefects
            .Where(d => d.Side.StartsWith("ladder:", StringComparison.Ordinal) && shard.Judges(d.Ability)
                        && !reversals.Any(x => x.Ability == d.Ability && AbilitySweep.LadderSide(x.MetricId) == d.Side))
            .Select(d => $"{d.Ability}/{d.Side}（#{d.Issue}）").ToList();
        Assert.True(stale.Count == 0, "known_defects の段の逆転がもう起きていない。外す:\n" + string.Join("\n", stale));
    }
}
