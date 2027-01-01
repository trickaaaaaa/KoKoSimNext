using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests;

/// <summary>選手ごとのグラブの色（issue #3622）。高校野球の規定の範囲内で、同じ選手はいつも同じ色。</summary>
public class GloveLeatherTests
{
    private static readonly GloveLeather[] All = Enum.GetValues<GloveLeather>();

    [Fact]
    public void EveryColorIsAllowedByTheRules()
    {
        foreach (var l in All) Assert.True(Enum.IsDefined(GloveLeathers.FamilyOf(l)));   // 系統の無い色は例外になる
        Assert.Equal(Enum.GetValues<GloveColorFamily>().OrderBy(f => f), All.Select(GloveLeathers.FamilyOf).Distinct().OrderBy(f => f));
        Assert.Equal(100, All.Sum(GloveLeathers.PercentOf));
    }

    [Fact]
    public void SamePlayerAlwaysGetsTheSameColor()
    {
        for (var id = 0; id < 200; id++) Assert.Equal(GloveLeathers.For(id, "x"), GloveLeathers.For(id, "y"));
        Assert.Equal(GloveLeathers.For(null, "山田太郎"), GloveLeathers.For(null, "山田太郎"));
        var p = new Player { Name = "山田太郎", SourceId = 77 };
        Assert.Equal(GloveLeathers.For(77, null), DuelPlayerIdentity.Of(p)!.Value.Glove);
        Assert.Equal(GloveLeathers.For(null, "山田太郎"), DuelPlayerIdentity.Of(p with { SourceId = null })!.Value.Glove);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ColorsAppearInTheChosenShares(bool byId)
    {
        const int n = 20000;
        var counts = new Dictionary<GloveLeather, int>();
        for (var i = 1; i <= n; i++)
        {
            var l = byId ? GloveLeathers.For(i, null) : GloveLeathers.For(null, "選手" + i);
            counts[l] = counts.GetValueOrDefault(l) + 1;
        }
        foreach (var l in All) Assert.InRange(100.0 * counts.GetValueOrDefault(l) / n, GloveLeathers.PercentOf(l) - 1.5, GloveLeathers.PercentOf(l) + 1.5);
    }

    /// <summary>バットの色とそろわない（黒いバットの選手だけを見ても、グラブの割合は変わらない）。</summary>
    [Fact]
    public void GloveDoesNotFollowTheBat()
    {
        foreach (var bat in Enum.GetValues<BatFinish>())
        {
            var ids = Enumerable.Range(1, 30000).Where(i => BatFinishes.For(i, null) == bat).ToList();
            foreach (var l in All)
                Assert.InRange(100.0 * ids.Count(i => GloveLeathers.For(i, null) == l) / ids.Count, GloveLeathers.PercentOf(l) - 2.0, GloveLeathers.PercentOf(l) + 2.0);
        }
    }

    /// <summary>1チーム9人が、ほとんど同じ色にならない（番号が続く選手でも散らばる）。</summary>
    [Fact]
    public void ATeamShowsSeveralColors()
    {
        for (var start = 1; start < 2000; start += 9)
            Assert.True(Enumerable.Range(start, 9).Select(i => GloveLeathers.For(i, null)).Distinct().Count() >= 2, $"ID {start} からの9人が全員同じ色");
        Assert.True(Enumerable.Range(0, 200).Average(t => Enumerable.Range(1 + t * 9, 9).Select(i => GloveLeathers.For(i, null)).Distinct().Count()) > 4.0);
    }
}
