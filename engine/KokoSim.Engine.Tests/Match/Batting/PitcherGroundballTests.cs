using System.Linq;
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
/// ゴロ・フライを打たせる（投手の隠し能力・issue #2056・設計書25 §4.7）。打たれた打球の角度の中心から投手の値[deg]を引く。
/// 平均の投手（0°）で恒等・＋でゴロ寄り（角度が下がる）・大きさは値そのもの・新しい乱数を引かない、を固定する。
/// </summary>
public sealed class PitcherGroundballTests
{
    private static readonly HiddenTraitDefinition Def = HiddenTraitCatalog.PitcherGroundball;

    private static PitchPlan Plan() => new()
    {
        Type = PitchType.Fastball, AimX = 0.0, AimY = 0.5, VelocityKmh = 140.0, Stuff = 0.0,
    };

    /// <summary>空振り・ファウル・ポップフライを消した係数＝毎回フェアの打球が出て、角度は中心＋同じ乱数のずれだけ。
    /// ゴロの初速の割引（#2151）も消して角度の効きだけを見る。</summary>
    private static readonly BattingCoefficients AlwaysInPlay = new()
    {
        WhiffIntercept = -30.0, FoulShare = 0.0, PopupShare = 0.0, PitcherGroundballExitPerDeg = 0.0,
    };

    /// <summary>上の係数にゴロの初速の割引（#2151）を入れたもの。</summary>
    private static readonly BattingCoefficients WithExit = AlwaysInPlay with { PitcherGroundballExitPerDeg = 0.02 };

    private static BattedBall Ball(ulong seed, double groundballDeg, BattingCoefficients coeff)
    {
        var (outcome, ball) = ContactModel.Resolve(
            BatterAttributes.LeagueAverage, Plan(), new PitchTrajectoryFeatures(0.2, 0.1, 0.45), inZone: true, coeff,
            new Xoshiro256Random(seed), pitcherGroundballDeg: groundballDeg);
        Assert.Equal(ContactOutcome.InPlay, outcome);
        return ball!;
    }

    [Fact]
    public void Row_IsAPhysicalPitcherTrait_InDegrees_WithTheApprovedSigma()
    {
        Assert.Equal("pitcher_groundball", Def.Id);
        Assert.Equal(HiddenTraitRole.Pitcher, Def.Role);
        Assert.Equal(HiddenTraitKind.Physical, Def.Kind);
        Assert.Equal(AbilityEntry.None, Def.Entry);
        Assert.Equal(0x2056UL, Def.StreamSalt);
        Assert.Equal(0.0, Def.Neutral);
        Assert.Equal(RosterCoefficients.Default.PitcherGroundballSigmaDeg, Def.Sigma(RosterCoefficients.Default));
        Assert.Contains(HiddenTraitCatalog.All, d => d.Id == Def.Id);
    }

    [Fact]
    public void NeutralPitcher_IsIdentity_ToTheDefaultCall()
    {
        // 平均の投手（0°）は呼び出し側の既定（引数なし）と1ビットも同じ。持っていない投手も平均の値（0°）で読む。
        var coeff = new BattingCoefficients();
        for (ulong seed = 1; seed <= 300; seed++)
        {
            var a = ContactModel.Resolve(BatterAttributes.LeagueAverage, Plan(), new PitchTrajectoryFeatures(0.2, 0.1, 0.45), true, coeff, new Xoshiro256Random(seed));
            var b = ContactModel.Resolve(BatterAttributes.LeagueAverage, Plan(), new PitchTrajectoryFeatures(0.2, 0.1, 0.45), true, coeff, new Xoshiro256Random(seed), pitcherGroundballDeg: 0.0);
            Assert.Equal(a.Outcome, b.Outcome);
            Assert.Equal(a.Ball?.LaunchAngleDeg, b.Ball?.LaunchAngleDeg);
            Assert.Equal(a.Ball?.ExitVelocityMps, b.Ball?.ExitVelocityMps);
            Assert.Equal(a.Ball?.BearingDeg, b.Ball?.BearingDeg);
        }
        Assert.Equal(0.0, PitcherAttributes.LeagueAverage.Hidden.Get(Def));
    }

    [Theory]
    [InlineData(3.0)]
    [InlineData(-3.0)]
    [InlineData(1.5)]
    public void Value_MovesTheLaunchAngleDown_ByExactlyItself_WithTheSameRandomStream(double deg)
    {
        // ＋＝ゴロ（角度が下がる）。同じ乱数で同じ打球の角度が値だけずれ、初速は変わらない＝新しい乱数を引かない。
        for (ulong seed = 1; seed <= 200; seed++)
        {
            var neutral = Ball(seed, 0.0, AlwaysInPlay);
            var shifted = Ball(seed, deg, AlwaysInPlay);
            Assert.Equal(neutral.LaunchAngleDeg - deg, shifted.LaunchAngleDeg, 9);
            Assert.Equal(neutral.ExitVelocityMps, shifted.ExitVelocityMps);
            Assert.Equal(neutral.ContactQuality, shifted.ContactQuality);
        }
    }

    [Fact]
    public void SumsWithTheBattersLaunchTendency()
    {
        // 打者の弾道と和になる形: 弾道を上げた打者に同じだけ下げる投手を当てると、角度の中心は弾道50の打者と同じ。
        var coeff = AlwaysInPlay;
        var perPoint = coeff.MeanLaunchAngle(51) - coeff.MeanLaunchAngle(50);
        var high = BatterAttributes.LeagueAverage with { LaunchTendency = 70 };
        var offset = 20 * perPoint;
        for (ulong seed = 1; seed <= 50; seed++)
        {
            var avg = Ball(seed, 0.0, coeff);
            var (_, b) = ContactModel.Resolve(high, Plan(), new PitchTrajectoryFeatures(0.2, 0.1, 0.45), true, coeff,
                new Xoshiro256Random(seed), pitcherGroundballDeg: offset);
            Assert.Equal(avg.LaunchAngleDeg, b!.LaunchAngleDeg, 9);
        }
    }

    [Fact]
    public void AtBatSession_ReadsThePitchersHiddenValue_AndTracesIt()
    {
        // 試合の経路: 投手能力の写し（Player.WithHidden が書く PitcherAttributes.Hidden）から読む。
        // 最初に打球が出た球までは乱数も結果も同じ＝その球の角度がちょうど値だけ下がる。
        const double deg = 2.5;
        var ctx = new AtBatContext
        {
            Fielders = new FieldGeometry().StandardAlignment(), CaptureTrace = true,
            Batting = new BattingCoefficients { PopupShare = 0.0 },
        };
        var neutralPitcher = PitcherAttributes.LeagueAverage;
        var player = new Player { Pitching = neutralPitcher }.WithHidden(HiddenTraits.Empty.With(Def.Id, deg));
        var groundballPitcher = player.Pitching;

        var compared = 0;
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var a = Run(neutralPitcher, seed);
            var b = Run(groundballPitcher, seed);
            foreach (var t in b)
            {
                Assert.Equal(deg, t.Mids.GetValue("pitcher_groundball_deg"));
                Assert.Equal(deg / Def.Sigma(RosterCoefficients.Default), t.Inputs.GetValue(Def.Id), 12);
            }
            var i = a.FindIndex(t => t.Mids.TryGet("contact_quality", out _));
            if (i < 0) continue;
            Assert.True(b.Count > i && b[i].Mids.TryGet("contact_quality", out _));
            Assert.Equal(a[i].LaunchAngleDeg!.Value - deg, b[i].LaunchAngleDeg!.Value, 9);
            Assert.Equal(1.0, a[i].Mids.GetValue("pitcher_groundball_exit_factor"));
            Assert.Equal(ContactModel.PitcherGroundballExitFactor(deg, ctx.Batting), b[i].Mids.GetValue("pitcher_groundball_exit_factor"), 12);
            compared++;
        }
        Assert.True(compared >= 10, $"打球が出た打席が少ない: {compared}");

        System.Collections.Generic.List<KokoSim.Engine.Debugging.PitchTrace> Run(PitcherAttributes pitcher, ulong seed)
        {
            var session = AtBatSession.Begin(BatterAttributes.LeagueAverage, pitcher, ctx);
            var rng = new Xoshiro256Random(seed);
            while (!session.IsComplete) session.ThrowNextPitch(rng);
            return session.PitchTraces.ToList();
        }
    }

    [Theory]
    [InlineData(3.0)]
    [InlineData(-3.0)]
    [InlineData(1.5)]
    public void GroundBallsOnly_LoseExitVelocity_ByTheFactor_AirBallsAreUntouched(double deg)
    {
        // issue #2151（案1）: 角度が上限（10°）未満になった打球だけ、初速が (1 − 係数×値) 倍。それ以外の打球の初速は変わらない。
        // 角度・品質は割引なしと1ビットも同じ＝新しい乱数を引かない。−（フライを打たせる）は割り引かない（倍率1）。
        var factor = ContactModel.PitcherGroundballExitFactor(deg, WithExit);
        Assert.Equal(deg > 0 ? 1.0 - 0.02 * deg : 1.0, factor, 12);
        int grounders = 0, air = 0;
        for (ulong seed = 1; seed <= 300; seed++)
        {
            var angleOnly = Ball(seed, deg, AlwaysInPlay);
            var b = Ball(seed, deg, WithExit);
            Assert.Equal(angleOnly.LaunchAngleDeg, b.LaunchAngleDeg);
            Assert.Equal(angleOnly.ContactQuality, b.ContactQuality);
            if (b.LaunchAngleDeg < WithExit.PitcherGroundballExitMaxLaunchDeg)
            {
                Assert.Equal(angleOnly.ExitVelocityMps * factor, b.ExitVelocityMps, 9);
                grounders++;
            }
            else
            {
                Assert.Equal(angleOnly.ExitVelocityMps, b.ExitVelocityMps);
                air++;
            }
        }
        Assert.True(grounders >= 30 && air >= 30, $"ゴロ {grounders}・それ以外 {air}");
    }

    [Fact]
    public void NeutralPitcher_GetsNoExitDiscount_EvenWithTheCoefficientOn()
    {
        Assert.Equal(1.0, ContactModel.PitcherGroundballExitFactor(0.0, WithExit));
        for (ulong seed = 1; seed <= 100; seed++)
            Assert.Equal(Ball(seed, 0.0, AlwaysInPlay).ExitVelocityMps, Ball(seed, 0.0, WithExit).ExitVelocityMps);
    }
}
