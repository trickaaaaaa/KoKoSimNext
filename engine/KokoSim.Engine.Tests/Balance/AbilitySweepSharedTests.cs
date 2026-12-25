using System.Globalization;
using System.Text;
using KokoSim.Balance;
using Xunit;

namespace KokoSim.Engine.Tests.Balance;

/// <summary>
/// 能力感度と段の逆転の共有の掃引（issue #2174 案2）。<see cref="AbilitySweep.RunShared"/> の2つの結果が、別々に回した
/// <see cref="AbilitySweep.Run"/> と<b>ビット単位で同じ</b>こと（合否も揺れの見積もりも変わらない）を、小さな試合数で確かめる。
/// </summary>
public sealed class AbilitySweepSharedTests
{
    private static string Dump(AbilitySweep.Cell c)
    {
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"{c.Id}|{c.Value:R}|{c.Games}|{c.DoublePlays}|{c.WildPitches}|{c.CappedGames}|");
        foreach (var t in new[] { c.Focus, c.Opponent })
            sb.Append(CultureInfo.InvariantCulture,
                $"{t.Runs},{t.Hits},{t.PlateAppearances},{t.AtBats},{t.Strikeouts},{t.Walks},{t.HomeRuns},{t.Errors},{t.StealAttempts},{t.StealSuccesses},{t.SacrificeBunts},{t.PitcherChanges}|");
        if (c.Metrics is { } m)
        {
            foreach (var kv in m.Values.OrderBy(k => k.Key, StringComparer.Ordinal))
                sb.Append(CultureInfo.InvariantCulture, $"{kv.Key}={kv.Value}|");
            foreach (var kv in m.StdErr.OrderBy(k => k.Key, StringComparer.Ordinal))
                sb.Append(CultureInfo.InvariantCulture, $"{kv.Key}~{kv.Value:R}|");
        }
        return sb.ToString();
    }

    private static string Dump(AbilitySweep.Result r)
    {
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"{r.Games}|{r.Seed}");
        sb.AppendLine(Dump(r.Baseline));
        foreach (var (c, lo, hi) in r.Abilities) sb.AppendLine(c.Id + ":" + Dump(lo) + "/" + Dump(hi));
        foreach (var cell in r.VelocityLadder) sb.AppendLine("v:" + Dump(cell));
        foreach (var cell in r.Repertoire) sb.AppendLine("r:" + Dump(cell));
        foreach (var (c, cells) in r.MetricLadders ?? Array.Empty<(AbilitySweep.Condition, IReadOnlyList<AbilitySweep.Cell>)>())
            sb.AppendLine(c.Id + ":" + string.Join("/", cells.Select(Dump)));
        return sb.ToString();
    }

    [Fact]
    public void MeasureWithPrefix_PrefixEqualsMeasuringOnlyThePrefix()
    {
        var team = AbilitySweep.UniformTeam("自校");
        var opp = AbilitySweep.UniformTeam("相手校");
        var (_, prefix) = AbilitySweep.MeasureWithPrefix("x", "x", 50, team, opp, 6, 3, 9UL, metrics: true);
        var alone = AbilitySweep.Measure("x", "x", 50, team, opp, 3, 9UL, metrics: true);
        Assert.Equal(Dump(alone), Dump(prefix!));
    }

    [Fact]
    public void RunShared_EqualsTheTwoSeparateRuns()
    {
        // 能力感度だけの能力（pitcher_sense）・両方の能力（contact）・特殊能力の有無（2段）が混ざる形で比べる。
        var only = new HashSet<string> { "contact", "pitcher_sense" };
        var ladderOnly = new HashSet<string> { "contact" };
        var (sens, ladder) = AbilitySweep.RunShared(6, 3, 5UL, only, ladderOnly);

        var sensAlone = AbilitySweep.Run(6, 5UL, only: only, metrics: true, steps: 2);
        var ladderAlone = AbilitySweep.Run(3, 5UL, only: ladderOnly, metrics: true, steps: AbilitySweep.LadderSteps, includeSeries: false);
        Assert.Equal(Dump(sensAlone), Dump(sens));
        Assert.Equal(Dump(ladderAlone), Dump(ladder));
    }

    [Fact]
    public void RunShared_RejectsLadderAbilitiesOutsideTheSensitivitySet()
        => Assert.ThrowsAny<ArgumentException>(() => AbilitySweep.RunShared(2, 1, 1UL,
            new HashSet<string> { "contact" }, new HashSet<string> { "power" }));
}
