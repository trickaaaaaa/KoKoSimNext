using System;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Pitching;

/// <summary>
/// 制球の形（隠し能力・issue #2057・2026-12-06 オーナー承認）: 縦÷横の散らばりの比 r を ln r で持つ。
/// 入口は <see cref="ControlScatter.Sample(double, double, int, int, PitchingCoefficients, IRandomSource, double)"/> の1か所。
/// 平均（r＝1）は1ビットも変わらない・縦÷横の比が r になる・広さの補正 g は側ごとの α・生成は対数正規で 0.67〜1.5。
/// </summary>
public sealed class ControlShapeTests
{
    private static readonly PitchingCoefficients Coeff = new();
    private static readonly HiddenTraitDefinition Def = HiddenTraitCatalog.ControlShape;

    [Fact]
    public void Catalog_Row_IsAPhysicalPitcherTrait_InLogRatio_WithSigmaFromTheRoster()
    {
        Assert.Same(Def, HiddenTraitCatalog.Find("pitcher_control_shape"));
        Assert.Equal(HiddenTraitRole.Pitcher, Def.Role);
        Assert.Equal(HiddenTraitKind.Physical, Def.Kind);
        Assert.Equal(0x2057UL, Def.StreamSalt);
        Assert.Equal(1.25, new RosterCoefficients().PitcherControlShapeSigmaRatio);
        Assert.Equal(1.5, new RosterCoefficients().PitcherControlShapeClipRatio);
        Assert.Equal(Math.Log(1.25), Def.Sigma(RosterCoefficients.Default), 12);
        Assert.Equal(Math.Log(1.5), Def.Clip(RosterCoefficients.Default), 12);
        Assert.Equal(0.0, Def.Neutral);
    }

    [Fact]
    public void ShapeRatio_OfNeutral_IsExactlyOne()
    {
        Assert.Equal(1.0, ControlScatter.ShapeRatio(0.0));
        Assert.Equal(1.5, ControlScatter.ShapeRatio(Math.Log(1.5)), 12);
    }

    /// <summary>r＝1.0 は今までの式（横→縦に N(0,σ) を1回ずつ）と1ビットも同じ。</summary>
    [Fact]
    public void RatioOne_IsBitIdentical_ToTheOldScatter()
    {
        foreach (var control in new[] { 1, 20, 50, 80, 100 })
        {
            var a = new Xoshiro256Random(99);
            var b = new Xoshiro256Random(99);
            var sigma = Coeff.ControlSigmaMeters(control, control);
            for (var i = 0; i < 200; i++)
            {
                var loc = ControlScatter.Sample(0.1, 0.8, control, control, Coeff, a, 1.0);
                var dx = b.NextGaussian(0.0, sigma);
                var dy = b.NextGaussian(0.0, sigma);
                Assert.Equal(0.1 + dx, loc.X);
                Assert.Equal(0.8 + dy, loc.Y);
            }
        }
    }

    /// <summary>持っていない投手と平均（0）の投手は、試合の1球目が1ビットも同じ。</summary>
    [Fact]
    public void Neutral_IsBitIdentical_ToAPitcherWithoutTheTrait()
    {
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var none = FirstPitch(null, seed);
            var zero = FirstPitch(0.0, seed);
            Assert.Equal(none.LocationX, zero.LocationX);
            Assert.Equal(none.LocationY, zero.LocationY);
            Assert.Equal(none.Kind, zero.Kind);
        }
    }

    /// <summary>散らばりの縦÷横が r になり、広さ（縦σ×横σ の平方根）は σ×g(r)＝σ×r^α（側ごとの α）。乱数を引く数は変わらない。</summary>
    [Theory]
    [InlineData(0.67)]
    [InlineData(0.8)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    public void Spread_HasTheRatio_AndTheWalkCorrection(double r)
    {
        const int control = 50;
        var sigma = Coeff.ControlSigmaMeters(control, control);
        var alpha = r < 1.0 ? Coeff.ControlShapeWideExponent : Coeff.ControlShapeTallExponent;
        var g = Math.Pow(r, alpha);

        // 同じ乱数列なら、横は σ÷√r×g・縦は σ×√r×g 倍の同じ正規乱数（引く数・順番が同じ）。
        var a = new Xoshiro256Random(5);
        var b = new Xoshiro256Random(5);
        for (var i = 0; i < 100; i++)
        {
            var loc = ControlScatter.Sample(0.0, 0.0, control, control, Coeff, a, r);
            var zx = b.NextGaussian(0.0, 1.0);
            var zy = b.NextGaussian(0.0, 1.0);
            Assert.Equal(zx * sigma / Math.Sqrt(r) * g, loc.X, 12);
            Assert.Equal(zy * sigma * Math.Sqrt(r) * g, loc.Y, 12);
        }
    }

    [Fact]
    public void WalkCorrection_ShrinksTheWideSide_AndWidensTheTallSide()
    {
        // 横に散る投手ほど四球が増える（ゾーンが縦長）のを打ち消す向き。
        Assert.InRange(Coeff.ControlShapeWideExponent, 0.0, 0.5);
        Assert.InRange(Coeff.ControlShapeTallExponent, 0.0, 0.5);
        Assert.True(Coeff.ControlShapeWideExponent > Coeff.ControlShapeTallExponent);
    }

    /// <summary>生成: ln r ~ N(0, ln1.25) を ±ln1.5 で打ち切り（r 0.67〜1.5）。平均は1.0のまわり。</summary>
    [Fact]
    public void Generation_IsLogNormal_AroundOne_ClippedTo067To15()
    {
        var c = new RosterCoefficients();
        var root = new Xoshiro256Random(2057);
        const int n = 20000;
        double sum = 0, sumSq = 0;
        for (var i = 0; i < n; i++)
        {
            var v = HiddenTraitSampler.Draw(Def, root.Fork((ulong)i), c);
            var r = ControlScatter.ShapeRatio(v);
            Assert.InRange(r, 1 / 1.5 - 1e-9, 1.5 + 1e-9);
            sum += v;
            sumSq += v * v;
        }
        var mean = sum / n;
        var sd = Math.Sqrt(sumSq / n - mean * mean);
        Assert.InRange(mean, -0.01, 0.01);
        // 打ち切り（±1.82σ）で σ は約 0.86 倍に縮む。
        Assert.InRange(sd, Math.Log(1.25) * 0.80, Math.Log(1.25) * 0.92);
    }

    [Fact]
    public void EffectivePitcher_KeepsTheTrait()
    {
        var p = new Player { Pitching = PitcherAttributes.LeagueAverage }.WithHidden(HiddenTraits.Empty.With(Def.Id, 0.2));
        Assert.Equal(0.2, new AbilityEffectCoefficients().Pitcher(p.Pitching).Hidden.Get(Def));
    }

    private static PitchRecord FirstPitch(double? lnRatio, ulong seed)
    {
        var p = PitcherAttributes.LeagueAverage;
        if (lnRatio is { } v) p = p with { Hidden = HiddenTraits.Empty.With(Def.Id, v) };
        var ctx = new AtBatContext { Fielders = new FieldGeometry().StandardAlignment() };
        var session = AtBatSession.Begin(BatterAttributes.LeagueAverage, p, ctx);
        session.ThrowNextPitch(new Xoshiro256Random(seed));
        return session.PitchLog[0];
    }
}
