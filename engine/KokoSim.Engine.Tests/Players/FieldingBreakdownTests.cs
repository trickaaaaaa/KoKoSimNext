using System;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Players;

/// <summary>
/// 守備の内訳3つ（一歩目・打球判断・握り替え・issue #2071・2026-12-08 オーナー決定）。見える守備からの差（Lv差）を
/// 3つ持ち、3つの平均は0（見える守備＝内訳の平均）。効く所は内訳ごとに分け、もたつき・お手玉は見える守備のまま。
/// </summary>
public sealed class FieldingBreakdownTests
{
    private static readonly HiddenTraitDefinition[] Parts =
    {
        HiddenTraitCatalog.FieldingFirstStep, HiddenTraitCatalog.FieldingRoute, HiddenTraitCatalog.FieldingTransfer,
    };

    private static Player Fielder(int fielding, double firstStep = 0, double route = 0, double transfer = 0,
        FieldPosition pos = FieldPosition.Shortstop)
    {
        var p = new Player { Position = pos, Fielding = fielding };
        return p.WithHidden(HiddenTraits.Empty
            .With(HiddenTraitCatalog.FieldingFirstStep.Id, firstStep)
            .With(HiddenTraitCatalog.FieldingRoute.Id, route)
            .With(HiddenTraitCatalog.FieldingTransfer.Id, transfer));
    }

    // ===== 生成 =====

    [Fact]
    public void Sample_ThreePartsSumToZero_OnTheGrid_AndSpreadIsAboutSeven()
    {
        var root = new Xoshiro256Random(20712071);
        var values = Enumerable.Range(0, 4000).Select(i =>
        {
            var t = HiddenTraitSampler.Sample(root.Fork((ulong)i), new RosterCoefficients());
            return Parts.Select(d => t.Get(d)).ToArray();
        }).ToList();

        foreach (var v in values)
        {
            Assert.Equal(0.0, v.Sum());
            Assert.All(v, x => Assert.Equal(Math.Round(x), x));
        }
        // σ10・±2σ の打ち切り正規分布（σ×0.88）から平均を引く（×√(2/3)）＝各 約7.2。
        foreach (var i in Enumerable.Range(0, 3))
        {
            var xs = values.Select(v => v[i]).ToArray();
            var sd = Math.Sqrt(xs.Select(x => x * x).Average());
            Assert.InRange(sd, 6.7, 7.7);
            Assert.InRange(xs.Average(), -0.6, 0.6);
        }
    }

    [Fact]
    public void FillMissing_EqualsSample_AndIsDeterministic()
    {
        var c = new RosterCoefficients();
        var a = HiddenTraitSampler.Sample(new Xoshiro256Random(7), c);
        var b = HiddenTraitSampler.FillMissing(HiddenTraits.Empty, new Xoshiro256Random(7), c);
        Assert.Equal(a, b);
        // 内訳だけを後から埋めても（読み込み後の埋めの形）、同じ根なら同じ値。
        var partsOnly = HiddenTraitSampler.FillMissing(HiddenTraits.Empty, new Xoshiro256Random(7), c, Parts);
        Assert.All(Parts, d => Assert.Equal(a.Get(d), partsOnly.Get(d)));
    }

    [Fact]
    public void FillMissing_WithOnePartPresent_KeepsItAndBalancesTheRest()
    {
        var c = new RosterCoefficients();
        var t = HiddenTraits.Empty.With(HiddenTraitCatalog.FieldingRoute.Id, 9);
        var filled = HiddenTraitSampler.FillMissing(t, new Xoshiro256Random(11), c, Parts);
        Assert.Equal(9.0, filled.Get(HiddenTraitCatalog.FieldingRoute));
        Assert.Equal(0.0, Parts.Sum(d => filled.Get(d)));
    }

    // ===== 物理層への投影 =====

    [Fact]
    public void NoDelta_EveryPartEqualsTheVisibleFielding()
    {
        foreach (var pos in new[] { FieldPosition.Shortstop, FieldPosition.CenterField })
        {
            var f = new Player { Position = pos, Fielding = 63 }.ToFielder(new AbilityEffectCoefficients());
            Assert.Equal(f.Fielding, f.FirstStep);
            Assert.Equal(f.Fielding, f.Route);
            Assert.Equal(f.Fielding, f.Transfer);
        }
        var bare = new FielderAttributes { Fielding = 70 };
        Assert.Equal(70, bare.FirstStep);
        Assert.Equal(70, bare.Route);
        Assert.Equal(70, bare.Transfer);
    }

    [Fact]
    public void Delta_GoesThroughTheSameEffectEntry_AsTheVisibleFielding()
    {
        var e = new AbilityEffectCoefficients();
        var f = Fielder(55, firstStep: 10, route: -4, transfer: -6).ToFielder(e);
        Assert.Equal(e.Fielding(65), f.FirstStep);
        Assert.Equal(e.Fielding(51), f.Route);
        Assert.Equal(e.Fielding(49), f.Transfer);
        Assert.Equal(e.Fielding(55), f.Fielding);

        var of = Fielder(55, firstStep: 10, pos: FieldPosition.LeftField).ToFielder(e);
        Assert.Equal(e.OutfieldFielding(65), of.FirstStep);   // 外野の頭打ちも同じ入口
    }

    [Fact]
    public void Delta_StaysWithinTheDisplayScale()
    {
        // 既定 Δ=7: 後段で Δ が足されるので 表示1〜99 で切る（issue #2534）。
        var d = new AbilityEffectCoefficients().DeltaInt;
        var hi = Fielder(95, firstStep: 8).FieldingPart(HiddenTraitCatalog.FieldingFirstStep, d);
        Assert.Equal(AbilityScale.PhysMax99 - d, hi);
        Assert.Equal(99, hi);
        var lo = Fielder(5, transfer: -8).FieldingPart(HiddenTraitCatalog.FieldingTransfer, d);
        Assert.Equal(1, lo);
        // 内訳の平均が見える守備より上がらない形（一歩目−12・判断+4・握り替え+8）
        var p = Fielder(10, firstStep: -12, route: 4, transfer: 8);
        Assert.Equal(1, p.FieldingPart(HiddenTraitCatalog.FieldingFirstStep, d));
        Assert.Equal(14, p.FieldingPart(HiddenTraitCatalog.FieldingRoute, d));
        Assert.Equal(18, p.FieldingPart(HiddenTraitCatalog.FieldingTransfer, d));
    }

    [Fact]
    public void Delta_ZeroWorld_ClampsAtPhysicalBounds()
    {
        var hi = Fielder(95, firstStep: 15).FieldingPart(HiddenTraitCatalog.FieldingFirstStep, 0);
        Assert.Equal(AbilityScale.PhysMax99, hi);
        var lo = Fielder(10, transfer: -8).FieldingPart(HiddenTraitCatalog.FieldingTransfer, 0);
        Assert.Equal(AbilityScale.Phys(AbilityScale.DisplayMin), lo);
    }

    // ===== 効く所の振り分け =====

    [Fact]
    public void FirstStep_DrivesReaction_Route_DrivesRadius_Transfer_DrivesTransfer()
    {
        var c = new FieldingCoefficients();
        var avg = new FielderAttributes { Fielding = 50 };

        var fast = avg with { FirstStep = 70 };
        Assert.True(fast.ReactionDelaySeconds < avg.ReactionDelaySeconds);
        Assert.Equal(avg.TransferFactor(0.01, 0.5), fast.TransferFactor(0.01, 0.5));

        var reader = avg with { Route = 70 };
        Assert.True(Radius(reader, c) > Radius(avg, c));
        Assert.Equal(avg.ReactionDelaySeconds, reader.ReactionDelaySeconds);

        var quick = avg with { Transfer = 70 };
        Assert.True(quick.TransferFactor(0.01, 0.5) < 1.0);
        Assert.Equal(Radius(avg, c), Radius(quick, c));
        // もたつき・お手玉（見える守備）は内訳では動かない。
        Assert.Equal(1.0, quick.FieldingFactor(0.01, 0.5));
        Assert.True((avg with { Fielding = 70 }).FieldingFactor(0.01, 0.5) < 1.0);
    }

    private static double Radius(FielderAttributes a, FieldingCoefficients c)
        => a.InfielderFieldingRadiusM(c.InfielderFieldingRadiusM, c.InfielderFieldingRadiusSlopeMPerPoint,
            c.InfielderFieldingRadiusFloorM, c.InfielderFieldingRadiusCapM);

    /// <summary>打球判断は下にも効く（#740 の見直し）: 50未満で走れる時間が縮む。50で×1.0。</summary>
    [Fact]
    public void RouteFactor_ShrinksBelowFifty_AndGrowsAbove()
    {
        var c = new FieldingCoefficients();
        Assert.Equal(1.0, FieldingResolver.RouteFactor(new FielderAttributes { Fielding = 50 }, c));
        Assert.True(FieldingResolver.RouteFactor(new FielderAttributes { Fielding = 50, Route = 30 }, c) < 1.0);
        Assert.True(FieldingResolver.RouteFactor(new FielderAttributes { Fielding = 50, Route = 70 }, c) > 1.0);
        // 見える守備は走路に効かない（打球判断だけ）。
        Assert.Equal(1.0, FieldingResolver.RouteFactor(new FielderAttributes { Fielding = 20, Route = 50 }, c));
    }
}
