using KokoSim.Balance;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Balance;

/// <summary>能力×指標の表（設計書25 段階2・<see cref="AbilityMetricMatrix"/>）の土台。日常ループ（少ない試合数）。</summary>
public class AbilityMetricMatrixTests
{
    private const int Games = 24;
    private const ulong Seed = 11UL;

    private static readonly Lazy<(AbilitySweep.Cell Plain, AbilitySweep.Cell WithMetrics)> Pair = new(() =>
    {
        var focus = AbilitySweep.Mutate(AbilitySweep.UniformTeam("自校"), AbilityScope.AllPlayers, p => p with { Contact = 60 });
        var opp = AbilitySweep.UniformTeam("相手校");
        return (AbilitySweep.Measure("x", "x", 0, focus, opp, Games, Seed),
                AbilitySweep.Measure("x", "x", 0, focus, opp, Games, Seed, metrics: true));
    });

    [Fact]
    public void CollectingMetrics_DoesNotChangeTheGames()
    {
        var (plain, with) = Pair.Value;
        Assert.Null(plain.Metrics);
        Assert.NotNull(with.Metrics);
        foreach (var (a, b) in new[] { (plain.Focus, with.Focus), (plain.Opponent, with.Opponent) })
        {
            Assert.Equal(a.Runs, b.Runs);
            Assert.Equal(a.Hits, b.Hits);
            Assert.Equal(a.PlateAppearances, b.PlateAppearances);
            Assert.Equal(a.Strikeouts, b.Strikeouts);
            Assert.Equal(a.Walks, b.Walks);
        }
        Assert.Equal(plain.DoublePlays, with.DoublePlays);
        Assert.Equal(plain.WildPitches, with.WildPitches);
    }

    /// <summary>チームを1人として数えた指標の分子・分母が、箱スコアの集計と一致する（打撃側も投球側も）。</summary>
    [Fact]
    public void TeamMetrics_MatchTheBoxScore()
    {
        var (_, cell) = Pair.Value;
        var v = cell.Metrics!.Values;

        // 打者の K%（A17）＝能力を変えたチームの三振÷打席
        Assert.Equal(cell.Focus.Strikeouts, v["A17"].Numerator);
        Assert.Equal(cell.Focus.PlateAppearances, v["A17"].Denominator);
        // 投手の K%（D9）＝相手の三振÷相手の打席
        Assert.Equal(cell.Opponent.Strikeouts, v["D9"].Numerator);
        Assert.Equal(cell.Opponent.PlateAppearances, v["D9"].Denominator);
        // 揺れが見積もれている（組ごとの値がそろった指標）
        Assert.True(cell.Metrics.StdErr.ContainsKey("A17"));
        Assert.True(cell.Metrics.StdErr["A17"] > 0);
    }

    /// <summary>どの組にも先攻・後攻が半々で入る（組が先攻だけ／後攻だけに偏ると σ が過大になる・issue #1998）。</summary>
    [Theory]
    [InlineData(20)]
    [InlineData(300)]
    [InlineData(2000)]
    public void EveryBlock_HasHomeAndAwayInEqualNumbers(int games)
    {
        var away = new int[AbilityMetricMatrix.Blocks];
        var home = new int[AbilityMetricMatrix.Blocks];
        for (var i = 0; i < games; i++)
        {
            var k = AbilityMetricMatrix.BlockOf(i);
            if (AbilityMetricMatrix.FocusIsAway(i)) away[k]++; else home[k]++;
        }
        for (var k = 0; k < AbilityMetricMatrix.Blocks; k++)
        {
            Assert.True(away[k] > 0, $"組{k}に先攻が無い");
            Assert.Equal(away[k], home[k]);
        }
    }

    [Fact]
    public void Collect_IsDeterministic()
    {
        var focus = AbilitySweep.UniformTeam("自校");
        var opp = AbilitySweep.UniformTeam("相手校");
        var a = AbilitySweep.Measure("x", "x", 0, focus, opp, 12, Seed, metrics: true).Metrics!;
        var b = AbilitySweep.Measure("x", "x", 0, focus, opp, 12, Seed, metrics: true).Metrics!;
        Assert.Equal(a.Values.Keys.OrderBy(k => k), b.Values.Keys.OrderBy(k => k));
        foreach (var (id, va) in a.Values) Assert.Equal(va.Value, b.Values[id].Value);
        foreach (var (id, se) in a.StdErr) Assert.Equal(se, b.StdErr[id]);
    }

    /// <summary>揺れを出す指標を絞っても、値は全指標ぶん・絞った指標の揺れは全指標のときと同じ（Heavy の判定が変わらない・issue #1994）。</summary>
    [Fact]
    public void StdErrIds_KeepValues_AndGiveTheSameStdErrForThoseIds()
    {
        var focus = AbilitySweep.Mutate(AbilitySweep.UniformTeam("自校"), AbilityScope.AllPlayers, p => p with { Contact = 60 });
        var opp = AbilitySweep.UniformTeam("相手校");
        var ids = new HashSet<string> { "A17", "D9", "no-such-metric" };
        var all = AbilitySweep.Measure("x", "x", 0, focus, opp, 40, Seed, metrics: true).Metrics!;
        var some = AbilitySweep.Measure("x", "x", 0, focus, opp, 40, Seed, metrics: true, stdErrIds: ids).Metrics!;

        Assert.Equal(all.Values.Keys.OrderBy(k => k), some.Values.Keys.OrderBy(k => k));
        foreach (var (id, v) in all.Values) Assert.Equal(v, some.Values[id]);
        Assert.Equal(new[] { "A17", "D9" }, some.StdErr.Keys.OrderBy(k => k));
        foreach (var (id, se) in some.StdErr) Assert.Equal(all.StdErr[id], se);
    }

    /// <summary>
    /// 「指標×切り口」のキー（PC7@G16 など・#2043）は、渡したものだけ足す（全部の切り口は出さない）。ほかの指標の値は変わらない。
    /// Heavy は期待の Id（stdErrIds）にキーが入っていれば、それだけで足す。
    /// </summary>
    [Fact]
    public void SplitKeys_AddOnlyTheRequestedKeys()
    {
        var focus = AbilitySweep.UniformTeam("自校");
        var opp = AbilitySweep.UniformTeam("相手校");
        var keys = new[] { "PC7@G16", "B13@G18.High" };
        var plain = AbilitySweep.Measure("x", "x", 0, focus, opp, 20, Seed, metrics: true).Metrics!;
        var split = AbilitySweep.Measure("x", "x", 0, focus, opp, 20, Seed, metrics: true, splitKeys: keys).Metrics!;
        var viaStdErr = AbilitySweep.Measure("x", "x", 0, focus, opp, 20, Seed, metrics: true,
            stdErrIds: new HashSet<string>(keys) { "PC7" }).Metrics!;

        Assert.DoesNotContain(plain.Values.Keys, Engine.Analytics.Metrics.MetricKeys.HasSplit);
        Assert.Equal(plain.Values.Keys.Concat(keys).OrderBy(k => k), split.Values.Keys.OrderBy(k => k));
        foreach (var (id, v) in plain.Values) Assert.Equal(v, split.Values[id]);
        foreach (var k in keys)
        {
            Assert.True(split.StdErr.ContainsKey(k), k);
            Assert.Equal(split.Values[k], viaStdErr.Values[k]);
            Assert.Equal(split.StdErr[k], viaStdErr.StdErr[k]);
        }
        // 変化球の空振り率は、全球の空振り率と別の値（切り口が効いている）。
        Assert.NotEqual(split.Values["PC7"].Value, split.Values["PC7@G16"].Value);
    }

    [Fact]
    public void Levels_AreEvenSteps_AndSkillsAreTwo()
    {
        var contact = AbilitySweep.Conditions.Single(c => c.Id == "contact");
        Assert.Equal(new double[] { 20, 35, 50, 65, 80 }, AbilitySweep.Levels(contact));
        var velocity = AbilitySweep.Conditions.Single(c => c.Id == "pitcher_velocity");
        Assert.Equal(new double[] { 110, 120, 130, 140, 150 }, AbilitySweep.Levels(velocity));
        var skill = AbilitySweep.Conditions.First(c => c.Unit == AbilitySweep.SkillUnit);
        Assert.Equal(new double[] { 0, 1 }, AbilitySweep.Levels(skill));
    }

    [Fact]
    public void SameCellTwice_LooksInert_AndHasNoMoves()
    {
        var (_, cell) = Pair.Value;
        Assert.True(AbilityMetricMatrix.LooksInert(cell, cell));
        Assert.All(AbilityMetricMatrix.Moves(cell, cell), m => Assert.Equal(0.0, m.Z));
    }

    [Fact]
    public void SampleToRead_ShrinksAsTheEffectGrows()
    {
        var small = new AbilityMetricMatrix.Move("C3", 0.3, 0.29, 2.0, 1000);
        var large = new AbilityMetricMatrix.Move("C3", 0.3, 0.20, 20.0, 1000);
        Assert.Equal(1000.0, AbilityMetricMatrix.SampleToRead(small));
        Assert.Equal(10.0, AbilityMetricMatrix.SampleToRead(large)!.Value, 6);
    }
}
