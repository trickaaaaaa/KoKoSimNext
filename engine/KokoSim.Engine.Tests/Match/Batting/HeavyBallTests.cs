using System;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Batting;

/// <summary>
/// 球の重さ（issue #2055・投手の隠し能力・設計書25 §4.7）。当てられた打球の初速だけを (1−値/100) 倍する。
/// 平均（0%）で今と1ビットも同じ・＋＝重い＝遅い・満初速と角度・方向・乱数の消費は変えない、を固定する。
/// </summary>
public sealed class HeavyBallTests
{
    private static readonly HiddenTraitDefinition Def = HiddenTraitCatalog.HeavyBall;

    private static PitchPlan Plan() => new()
    {
        Type = PitchType.Fastball,
        AimX = 0.0,
        AimY = 0.5,
        VelocityKmh = 140.0,
        Stuff = 0.0,
    };

    [Fact]
    public void Definition_IsAPhysicalPitcherTrait_WithSigmaFromRoster()
    {
        Assert.Equal("pitcher_heavy_ball", Def.Id);
        Assert.Equal(HiddenTraitRole.Pitcher, Def.Role);
        Assert.Equal(HiddenTraitKind.Physical, Def.Kind);
        Assert.Equal(AbilityEntry.None, Def.Entry);
        Assert.Equal(0x2055UL, Def.StreamSalt);
        Assert.Equal(new RosterCoefficients().PitcherHeavyBallSigmaPct, Def.Sigma(RosterCoefficients.Default));
        Assert.Equal(new RosterCoefficients().PitcherHeavyBallClipPct, Def.Clip(RosterCoefficients.Default));
        Assert.Contains(HiddenTraitCatalog.All, d => ReferenceEquals(d, Def));
    }

    [Fact]
    public void ExitFactor_IsOneAtAverage_AndHeavierIsSlower()
    {
        Assert.Equal(1.0, ContactModel.HeavyBallExitFactor(0.0));
        Assert.Equal(0.975, ContactModel.HeavyBallExitFactor(2.5), 12);
        Assert.Equal(1.025, ContactModel.HeavyBallExitFactor(-2.5), 12);
    }

    /// <summary>
    /// 同じ乱数で解くと、結果の種類・打球角度・方向・満初速・質は同じで、初速だけが倍率ぶん変わる
    /// （ポップフライは専用の分布で初速を引き直すので外して見る）。平均は既定の引数と1ビットも同じ。
    /// </summary>
    [Theory]
    [InlineData(2.5)]
    [InlineData(-2.5)]
    public void Resolve_ScalesOnlyTheExitVelocity_WithTheSameRandomStream(double pct)
    {
        var batter = BatterAttributes.LeagueAverage;
        var coeff = new BattingCoefficients { PopupShare = 0.0 };
        var features = new PitchTrajectoryFeatures(0.0, 0.0, 0.45);
        var inPlay = 0;
        for (var i = 0; i < 2000; i++)
        {
            var (o0, b0) = ContactModel.Resolve(batter, Plan(), features, true, coeff, new Xoshiro256Random((ulong)(i + 1)));
            var (oz, bz) = ContactModel.Resolve(batter, Plan(), features, true, coeff, new Xoshiro256Random((ulong)(i + 1)),
                heavyBallPct: 0.0);
            var (oh, bh) = ContactModel.Resolve(batter, Plan(), features, true, coeff, new Xoshiro256Random((ulong)(i + 1)),
                heavyBallPct: pct);
            Assert.Equal(o0, oz);
            Assert.Equal(o0, oh);
            if (b0 is null) { Assert.Null(bh); continue; }
            inPlay++;
            Assert.Equal(b0.ExitVelocityMps, bz!.ExitVelocityMps);
            Assert.Equal(b0.ExitVelocityMps * (1.0 - pct / 100.0), bh!.ExitVelocityMps, 9);
            Assert.Equal(b0.LaunchAngleDeg, bh.LaunchAngleDeg);
            Assert.Equal(b0.BearingDeg, bh.BearingDeg);
            Assert.Equal(b0.MaxExitVelocityKmh, bh.MaxExitVelocityKmh);   // Hard/Med/Soft の物差しは動かない
            Assert.Equal(b0.ContactQuality, bh.ContactQuality);
        }
        Assert.True(inPlay > 200, $"打球が少なすぎる（{inPlay}）");
    }

    /// <summary>打席の解決が投手の隠し能力を読む（配線）。同じ乱数で、最初の打球の初速が倍率ぶんだけ違う。</summary>
    [Fact]
    public void AtBatSession_ReadsThePitchersHeavyBall_AndTracesIt()
    {
        var field = new FieldGeometry();
        var scaled = 0;
        for (var seed = 1UL; seed <= 60UL; seed++)
        {
            var neutral = FirstContact(field, 0.0, seed);
            var heavy = FirstContact(field, 2.5, seed);
            if (neutral is null) { Assert.Null(heavy); continue; }
            Assert.NotNull(heavy);
            Assert.Equal(0.0, neutral.Inputs.GetValue("pitcher_heavy_ball"));
            Assert.Equal(2.5 / Def.Sigma(RosterCoefficients.Default), heavy!.Inputs.GetValue("pitcher_heavy_ball"), 12);   // 台帳の物差し（生成のσ）
            Assert.Equal(1.0, neutral.Mids.GetValue("heavy_ball_exit_factor"));
            Assert.Equal(0.975, heavy.Mids.GetValue("heavy_ball_exit_factor"), 12);
            Assert.Equal(neutral.LaunchAngleDeg, heavy.LaunchAngleDeg);
            Assert.Equal(neutral.Mids.GetValue("max_exit_kmh"), heavy.Mids.GetValue("max_exit_kmh"));
            var ratio = heavy.ExitVelocityKmh!.Value / neutral.ExitVelocityKmh!.Value;
            if (Math.Abs(ratio - 0.975) < 1e-9) scaled++;
            else Assert.Equal(1.0, ratio, 12);   // ポップフライだけは初速を引き直す
        }
        Assert.True(scaled > 10, $"重い球の初速が落ちた打球が少ない（{scaled}）");
    }

    private static KokoSim.Engine.Debugging.PitchTrace? FirstContact(FieldGeometry field, double heavyPct, ulong seed)
    {
        var ctx = new AtBatContext { Fielders = field.StandardAlignment(), CaptureTrace = true };
        var pitcher = new PitcherAttributes
        {
            MaxVelocityKmh = 140,
            Control = 50,
            Repertoire = new[] { PitchSlot.FastballOf(50) },
            Hidden = HiddenTraits.Empty.With(HiddenTraitCatalog.HeavyBall.Id, heavyPct),
        };
        var session = AtBatSession.Begin(BatterAttributes.LeagueAverage, pitcher, ctx);
        var rng = new Xoshiro256Random(seed);
        while (!session.IsComplete) session.ThrowNextPitch(rng);
        foreach (var t in session.PitchTraces)
            if (t.Mids.TryGet("contact_quality", out _)) return t;
        return null;
    }
}
