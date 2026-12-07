using KokoSim.Balance;
using KokoSim.Config;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Balance;

/// <summary>能力感度・段の逆転の Heavy を分ける割り方（<see cref="AbilityShard"/>・issue #2165）。</summary>
public sealed class AbilityShardTests
{
    private static IReadOnlySet<string> SensitivityUniverse()
    {
        var targets = BalanceTargetsLoader.LoadAbilitySensitivityFromFile(
            BalanceRegressionTests.FindDataFile("balance-targets.yaml"));
        var only = new HashSet<string>(targets.Abilities.Keys);
        only.UnionWith(AbilityCatalog.All.Select(a => a.Id).Where(id => !targets.InertExempt.ContainsKey(id)));
        return only;
    }

    [Fact]
    public void Parse_UnsetMeansWhole_AndRejectsBadForms()
    {
        Assert.Equal((1, 1), AbilityShard.Parse(null));
        Assert.Equal((1, 1), AbilityShard.Parse(""));
        Assert.Equal((2, 3), AbilityShard.Parse("2/3"));
        foreach (var bad in new[] { "0/3", "4/3", "1/0", "a/b", "1", "1/2/3", "-1/3" })
            Assert.Throws<ArgumentException>(() => AbilityShard.Parse(bad));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void Shards_PartitionTheUniverse_ExactlyOnce(int count)
    {
        var universe = SensitivityUniverse();
        var seen = new List<string>();
        for (var k = 1; k <= count; k++)
        {
            var shard = AbilityShard.Create($"{k}/{count}", universe);
            seen.AddRange(shard.Owned);
            // 全シャードで、台帳の能力の判定は1回ずつ（どのシャードも持たない・二重に持つ、が無い）。
            Assert.All(shard.Owned, id => Assert.True(shard.Judges(id)));
        }
        Assert.Equal(universe.Count, seen.Count);
        Assert.Equal(universe.OrderBy(x => x, StringComparer.Ordinal), seen.OrderBy(x => x, StringComparer.Ordinal));

        foreach (var id in universe.Concat(new[] { "not_in_universe" }))
        {
            var judges = Enumerable.Range(1, count)
                .Count(k => AbilityShard.Create($"{k}/{count}", universe).Judges(id));
            Assert.Equal(1, judges);
        }
    }

    [Fact]
    public void Whole_OwnsEverything_AndSeries()
    {
        var universe = SensitivityUniverse();
        var whole = AbilityShard.Create(null, universe);
        Assert.True(whole.IsWhole);
        Assert.True(whole.OwnsSeries);
        Assert.Equal(universe.Count, whole.Owned.Count);
    }

    [Fact]
    public void OnlyTheFirstShard_OwnsSeries()
    {
        var universe = SensitivityUniverse();
        Assert.True(AbilityShard.Create("1/3", universe).OwnsSeries);
        Assert.False(AbilityShard.Create("2/3", universe).OwnsSeries);
        Assert.False(AbilityShard.Create("3/3", universe).OwnsSeries);
    }

    [Fact]
    public void ExcludingSeries_DoesNotChangeTheAbilityCells()
    {
        // 能力の測定は系列を測るかどうかと無関係（同じシード・同じ試合）＝分けても結果は同じ。
        var only = new HashSet<string> { "contact" };
        var with = AbilitySweep.Run(8, 5UL, only: only, metrics: true, steps: 2);
        var without = AbilitySweep.Run(8, 5UL, only: only, metrics: true, steps: 2, includeSeries: false);

        Assert.NotEmpty(with.VelocityLadder);
        Assert.Empty(without.VelocityLadder);
        Assert.Empty(without.Repertoire);
        Assert.Equal(with.Abilities[0].Low.RunsFor, without.Abilities[0].Low.RunsFor);
        Assert.Equal(with.Abilities[0].High.RunsAgainst, without.Abilities[0].High.RunsAgainst);
    }
}
