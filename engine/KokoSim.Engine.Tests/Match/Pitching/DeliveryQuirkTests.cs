using System;
using System.Linq;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Pitching;

/// <summary>
/// 投げ方の癖（issue #1975 の1本目＝物理の入口）: 回転軸の癖・リリースの高さ／横位置・エクステンションの物理の突き合わせと、
/// 癖0で従来と1ビットも変わらないこと。
/// </summary>
public sealed class DeliveryQuirkTests
{
    private static readonly Aerodynamics Aero = new();
    private static readonly MoundGeometry Mound = new();
    private static readonly PitchingCoefficients Coeff = new();
    private static readonly double[] Extensions = { -0.30, -0.15, 0.0, 0.15, 0.30 };

    // ── エクステンション ──

    [Fact]
    public void LongerExtension_ArrivesSooner()
    {
        var spin = PitchSpinModel.FastballSpin(Coeff, 145.0, 50);
        var times = Extensions.Select(e =>
        {
            var pitcher = new PitcherAttributes { ExtensionOffsetM = e };
            var mound = Mound with { ReleaseToPlateDistanceM = PitchReaction.ReleaseToPlateM(pitcher, Mound.ReleaseToPlateDistanceM) };
            return PitchSimulator.Simulate(new PitchSpec { SpeedKmh = 140, SpinRadPerSec = spin }, Aero, mound).FlightTimeSeconds;
        }).ToArray();
        for (var i = 1; i < times.Length; i++)
            Assert.True(times[i] < times[i - 1], $"エクステンション {Extensions[i]}m の到達時間 {times[i]:F4}s が {Extensions[i - 1]}m の {times[i - 1]:F4}s より短くない");
    }

    [Fact]
    public void ReactionKmh_IsScaledByD0OverD0MinusE_AndMonotonic()
    {
        const double raw = 140.0;
        const double offset = -3.0;
        var d0 = PitchReaction.DefaultReleaseToPlateM;
        Assert.Equal(16.74, d0);
        var prev = double.NegativeInfinity;
        foreach (var e in Extensions)
        {
            var p = new PitcherAttributes { ReactionVelocityOffsetKmh = offset, ExtensionOffsetM = e };
            var kmh = PitchReaction.Kmh(raw, p);
            Assert.Equal((raw + offset) * d0 / (d0 - e), kmh, 9);
            Assert.True(kmh > prev);
            prev = kmh;
        }
        // e=0 は従来の式（実球速＋反応オフセット）と1ビットも変わらない
        Assert.Equal(raw + offset, PitchReaction.Kmh(raw, new PitcherAttributes { ReactionVelocityOffsetKmh = offset }));
        // 0.30m ≒ 1.8% 速く見える（140km/h で約2.5km/h）
        Assert.Equal(raw * d0 / (d0 - 0.30), PitchReaction.Kmh(raw, new PitcherAttributes { ExtensionOffsetM = 0.30 }), 9);
    }

    [Fact]
    public void PitchSelection_ReactionVelocity_GoesThroughTheExtension_AndRealVelocityDoesNot()
    {
        var zone = new StrikeZone();
        var batting = new BattingCoefficients();
        var basePitcher = new PitcherAttributes { MaxVelocityKmh = 140 };
        var longPitcher = basePitcher with { ExtensionOffsetM = 0.30 };
        var d0 = PitchReaction.DefaultReleaseToPlateM;
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var a = PitchSelection.Select(basePitcher, zone, batting, Coeff, new Xoshiro256Random(seed));
            var b = PitchSelection.Select(longPitcher, zone, batting, Coeff, new Xoshiro256Random(seed));
            Assert.Equal(a.Type, b.Type);
            Assert.Equal(a.VelocityKmh, b.VelocityKmh);   // 実球速（表示・実況）は変わらない
            Assert.Equal(a.ReactionKmh * d0 / (d0 - 0.30), b.ReactionKmh, 9);
            Assert.True(b.Stuff > a.Stuff);               // 腕の振りの球威も反応球速から
        }
    }

    [Fact]
    public void Bunt_IsHarder_AgainstLongerExtension()
    {
        var c = new BaserunningCoefficients();
        var batter = new Player();
        var shortP = new PitcherAttributes { MaxVelocityKmh = 145, ExtensionOffsetM = -0.30 };
        var longP = shortP with { ExtensionOffsetM = 0.30 };
        Assert.True(BuntResolver.SuccessRate(batter, longP, 0.0, c) < BuntResolver.SuccessRate(batter, shortP, 0.0, c));
    }

    // ── リリースの高さ・横位置 ──

    /// <summary>着弾の高さを <paramref name="targetY"/> に合わせたときの入射角[deg]（下向きを正）。</summary>
    private static double EntryAngleAtHeight(Vector3D release, Vector3D spin, double targetY)
    {
        double lo = -10, hi = 10;
        PitchTrajectory t = null!;
        for (var i = 0; i < 60; i++)
        {
            var mid = (lo + hi) / 2;
            t = PitchSimulator.Simulate(new PitchSpec { SpeedKmh = 140, SpinRadPerSec = spin, ReleasePosition = release, LaunchAngleDeg = mid }, Aero, Mound);
            if (t.PlateCrossing.Y < targetY) lo = mid; else hi = mid;
        }
        Assert.Equal(targetY, t.PlateCrossing.Y, 3);
        return Math.Atan2(-t.FinalVelocity.Y, Math.Abs(t.FinalVelocity.Z)) * 180.0 / Math.PI;
    }

    [Fact]
    public void LowerRelease_GivesAShallowerEntryAngle_ForTheSameFastball()
    {
        var spin = PitchSpinModel.FastballSpin(Coeff, 145.0, 50);
        double[] offsets = { 0.23, 0.0, -0.23 };
        var angles = offsets.Select(h =>
            EntryAngleAtHeight(PitchSpinModel.ReleasePositionFor(Coeff, ThrowingStyle.Overhand, Handedness.Right, heightOffsetM: h), spin, 0.75)).ToArray();
        Assert.True(angles[0] > angles[1] && angles[1] > angles[2],
            $"入射角（高い→低い）{string.Join(" / ", angles.Select(a => a.ToString("F3")))} が浅くなっていない");
    }

    [Theory]
    [InlineData(ThrowingStyle.Overhand, Handedness.Left, 1)]
    [InlineData(ThrowingStyle.Overhand, Handedness.Right, -1)]
    [InlineData(ThrowingStyle.Sidearm, Handedness.Left, 1)]
    [InlineData(ThrowingStyle.Sidearm, Handedness.Right, -1)]
    public void ReleaseOffsets_MoveUpAndTowardTheArmSide(ThrowingStyle style, Handedness throws, int armSign)
    {
        var center = PitchSpinModel.ReleasePositionFor(Coeff, style, throws);
        var moved = PitchSpinModel.ReleasePositionFor(Coeff, style, throws, heightOffsetM: 0.1, sideOffsetM: 0.2);
        Assert.Equal(center.Y + 0.1, moved.Y, 12);
        Assert.Equal(center.X + armSign * 0.2, moved.X, 12);
        Assert.Equal(center.Z, moved.Z);
        // 投手から作る形と同じ
        var p = new PitcherAttributes { Style = style, ReleaseHeightOffsetM = 0.1, ReleaseSideOffsetM = 0.2 };
        Assert.Equal(moved, PitchSpinModel.ReleasePositionFor(Coeff, p, throws));
    }

    // ── 回転軸の癖 ──

    [Theory]
    [InlineData(PitchType.Fastball, ThrowingStyle.Overhand, 5.0)]
    [InlineData(PitchType.Fastball, ThrowingStyle.Sidearm, -8.3)]
    [InlineData(PitchType.Slider, ThrowingStyle.Overhand, 8.3)]
    [InlineData(PitchType.Curve, ThrowingStyle.Sidearm, -4.2)]
    [InlineData(PitchType.Fork, ThrowingStyle.Overhand, 3.0)]
    public void TiltQuirk_AddsExactlyQ_AfterTheStyleShift_OnTheArmSideForBothHands(PitchType type, ThrowingStyle style, double q)
    {
        var baseTilt = PitchSpinModel.ToRpmAndTilt(PitchSpinModel.NominalSpin(Coeff, 145.0, type, style)).TiltDeg;
        var quirk = new PitchDelivery(style, q);
        Assert.Equal(PitchSpinModel.TiltForStyle(Coeff.AxisFor(type).TiltDeg, style, Coeff) + q,
            PitchSpinModel.TiltForStyle(Coeff.AxisFor(type).TiltDeg, quirk, Coeff), 9);

        // 左投手（反転なし）: 軸がちょうど +q
        var left = PitchSpinModel.ToRpmAndTilt(PitchSpinModel.ForThrower(PitchSpinModel.NominalSpin(Coeff, 145.0, type, quirk), Handedness.Left)).TiltDeg;
        Assert.Equal(baseTilt + q, left, 6);
        // 右投手（横を反転）: 物理層では −(基準+q)＝投げ腕の側へ同じだけ
        var rightBase = PitchSpinModel.ToRpmAndTilt(PitchSpinModel.ForThrower(PitchSpinModel.NominalSpin(Coeff, 145.0, type, style), Handedness.Right)).TiltDeg;
        var right = PitchSpinModel.ToRpmAndTilt(PitchSpinModel.ForThrower(PitchSpinModel.NominalSpin(Coeff, 145.0, type, quirk), Handedness.Right)).TiltDeg;
        Assert.Equal(rightBase - q, right, 6);

        // 回転数は変わらない（向きだけ）
        Assert.Equal(PitchSpinModel.ToRpmAndTilt(PitchSpinModel.NominalSpin(Coeff, 145.0, type, style)).Rpm,
            PitchSpinModel.ToRpmAndTilt(PitchSpinModel.NominalSpin(Coeff, 145.0, type, quirk)).Rpm, 6);
    }

    [Fact]
    public void TiltQuirk_ArmSide_TailsTheFastballTowardTheArm()
    {
        // 左投手の腕側＝物理層の +x。腕側へ傾けたストレートは横変化が腕側へ増える。
        var plain = PitchSimulator.Simulate(new PitchSpec { SpeedKmh = 140, SpinRadPerSec = PitchSpinModel.FastballSpin(Coeff, 145.0, 50) }, Aero, Mound);
        var tilted = PitchSimulator.Simulate(new PitchSpec
        {
            SpeedKmh = 140, SpinRadPerSec = PitchSpinModel.FastballSpin(Coeff, 145.0, 50, new PitchDelivery(ThrowingStyle.Overhand, 8.3)),
        }, Aero, Mound);
        Assert.True(tilted.InducedHorizontalBreakM > plain.InducedHorizontalBreakM);
    }

    [Theory]
    [InlineData(ThrowingStyle.Overhand)]
    [InlineData(ThrowingStyle.Sidearm)]
    public void ZeroQuirk_IsBitIdenticalToTheStyleAlone(ThrowingStyle style)
    {
        var zero = PitchDelivery.Of(new PitcherAttributes { Style = style });
        foreach (var type in Enum.GetValues<PitchType>())
        {
            Assert.Equal(PitchSpinModel.SpinFor(Coeff, 145.0, type, 63, 41, style), PitchSpinModel.SpinFor(Coeff, 145.0, type, 63, 41, zero));
            Assert.Equal(PitchSpinModel.NominalSpin(Coeff, 145.0, type, style), PitchSpinModel.NominalSpin(Coeff, 145.0, type, zero));
        }
        Assert.Equal(PitchSpinModel.FastballSpin(Coeff, 145.0, 50), PitchSpinModel.FastballSpin(Coeff, 145.0, 50, default));
    }

    [Fact]
    public void Catalog_Extension_IsAHiddenPitcherAbility_InSigmaOfTheGeneration()
    {
        var a = AbilityCatalog.Get("pitcher_extension");
        Assert.Equal((AbilityVisibility.Hidden, AbilityScope.Pitchers, AbilityCatalog.SigmaUnit), (a.Visibility, a.Scope, a.Unit));
        Assert.Equal(new RosterCoefficients().QuirkExtensionSigmaM, AbilityCatalog.ExtensionSigmaM);
        var p = a.Apply(new Player { Position = FieldPosition.Pitcher }, a.High);
        Assert.Equal(a.High * AbilityCatalog.ExtensionSigmaM, p.Pitching.ExtensionOffsetM, 12);
        // ±2σ は生成の打ち切りと同じ
        Assert.Equal(new RosterCoefficients().QuirkExtensionClipM, a.High * AbilityCatalog.ExtensionSigmaM, 12);
    }

    // ── 投影・記録 ──

    [Fact]
    public void RosterProjection_CopiesTheQuirks()
    {
        var dp = new DevelopingPlayer
        {
            ThrowingStyle = ThrowingStyle.Sidearm,
            SpinTiltQuirkDeg = 4.0, ReleaseHeightOffsetM = -0.1, ReleaseSideOffsetM = 0.05, ExtensionOffsetM = 0.2,
        };
        PitcherRoleResolver.SeedAptitudeForRole(dp, true);
        var p = RosterTeamBuilder.ToPlayer(dp, FieldPosition.Pitcher).Pitching;
        Assert.Equal((4.0, -0.1, 0.05, 0.2), (p.SpinTiltQuirkDeg, p.ReleaseHeightOffsetM, p.ReleaseSideOffsetM, p.ExtensionOffsetM));
        var clone = dp.Clone();
        Assert.Equal((4.0, -0.1, 0.05, 0.2), (clone.SpinTiltQuirkDeg, clone.ReleaseHeightOffsetM, clone.ReleaseSideOffsetM, clone.ExtensionOffsetM));
        // 効きの入口（ability_effect）を通しても癖は残る
        var effective = new AbilityEffectCoefficients().Pitcher(p);
        Assert.Equal(0.2, effective.ExtensionOffsetM);
        Assert.Equal(4.0, effective.SpinTiltQuirkDeg);
    }

    [Fact]
    public void SpinLines_UseTheThrowingStyle_SidearmSliderSpinsMore()
    {
        var ctx = new GameContext();
        Player Pitcher(int id, ThrowingStyle style) => new()
        {
            SourceId = id, Position = FieldPosition.Pitcher,
            Pitching = new PitcherAttributes
            {
                Style = style,
                Repertoire = new[] { PitchSlot.FastballOf(45), new PitchSlot { Type = PitchType.Slider, Power = 45, Sharpness = 45 } },
            },
        };
        var team = new Team { Name = "t", BattingOrder = new[] { Pitcher(1, ThrowingStyle.Overhand), Pitcher(2, ThrowingStyle.Sidearm) }, PitcherSlot = 0 };
        var lines = PitchSpinLines.Of(team, true, ctx.Pitching, ctx.Batting.AbilityEffect);
        var over = lines.Single(l => l.PlayerId == 1 && l.Type == PitchType.Slider).Rpm;
        var side = lines.Single(l => l.PlayerId == 2 && l.Type == PitchType.Slider).Rpm;
        Assert.True(side > over * 1.05, $"横手のスライダー {side:F0}rpm が上手 {over:F0}rpm より多く回っていない");
    }
}
