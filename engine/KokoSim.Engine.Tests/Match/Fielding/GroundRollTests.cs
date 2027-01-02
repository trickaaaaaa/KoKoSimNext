using System;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Pitching;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Fielding;

/// <summary>地面を転がる・弾む球の減速（issue #3680）: 芝・土の抵抗（一定）＋空気抵抗（速さの2乗）。</summary>
public sealed class GroundRollTests
{
    private static readonly FieldingCoefficients C = new();

    /// <summary>空気抵抗が0なら、従来の等減速の式と同じ。</summary>
    [Fact]
    public void WithoutDrag_IsConstantDeceleration()
    {
        var r = new GroundRoll(20.0, 2.5, 0.0);
        Assert.Equal(8.0, r.StopSeconds, 9); Assert.Equal(80.0, r.StopDistanceM, 9);
        Assert.Equal(20.0 * 3 - 0.5 * 2.5 * 9, r.DistanceAt(3.0), 9); Assert.Equal(12.5, r.SpeedAt(3.0), 9);
        Assert.Equal(3.0, r.SecondsTo(r.DistanceAt(3.0)), 9); Assert.Equal(12.5, r.SpeedAfter(r.DistanceAt(3.0)), 9);
        Assert.Equal(80.0, r.DistanceAt(99.0), 9); Assert.Equal(0.0, r.SpeedAt(99.0), 9);
    }

    /// <summary>解析解が、0.1ミリ秒刻みで積み上げた計算と合う。</summary>
    [Theory]
    [InlineData(38.0)]
    [InlineData(27.0)]
    [InlineData(8.0)]
    public void WithDrag_MatchesNumericalIntegration(double v0)
    {
        var r = new GroundRoll(v0, C.RollDecelMps2, C.OutfieldRollAirDragPerM);
        double v = v0, x = 0.0, t = 0.0; const double dt = 1e-4; double v15 = 0, x15 = 0;
        while (v > 0) { var mid = v - 0.5 * dt * (C.RollDecelMps2 + C.OutfieldRollAirDragPerM * v * v); x += mid * dt; v -= dt * (C.RollDecelMps2 + C.OutfieldRollAirDragPerM * mid * mid); t += dt; if (Math.Abs(t - 1.5) < dt / 2) { v15 = v; x15 = x; } }
        Assert.Equal(t, r.StopSeconds, 2); Assert.Equal(x, r.StopDistanceM, 2);
        Assert.Equal(x15, r.DistanceAt(1.5), 2); Assert.Equal(v15, r.SpeedAt(1.5), 2);
        Assert.Equal(1.5, r.SecondsTo(r.DistanceAt(1.5)), 6); Assert.Equal(r.SpeedAt(1.5), r.SpeedAfter(r.DistanceAt(1.5)), 6);
    }

    /// <summary>飛んでいる打球と同じ球・同じ空気＝弾道の係数から出る値と同じ。</summary>
    [Fact]
    public void Drag_MatchesTheFlightOfABattedBall()
    {
        var a = new Aerodynamics().ForBattedBall();
        var k = 0.5 * a.AirDensity * a.DragCoefficient * Math.PI * a.BallRadiusM * a.BallRadiusM / a.BallMassKg;
        Assert.Equal(k, C.OutfieldRollAirDragPerM, 4);
    }

    /// <summary>内野を抜けた強いゴロ（秒速26m）は、空気抵抗の分だけ外野手へ遅く・ゆっくり着く。内野の中のゴロは変わらない。</summary>
    [Fact]
    public void HardGrounder_IsSlowerAndLater_InTheOutfield()
    {
        ExtraBaseResolver.RollPath Path(FieldingCoefficients c) => ExtraBaseResolver.RollFrom(new Vector3D(0, 0, 46), new Vector3D(0, 0, 1), 26.0, 1.7, 400.0, c);
        var with = Path(C); var without = Path(C with { OutfieldRollAirDragPerM = 0.0 });
        var late = with.Roll.SecondsTo(25) - without.Roll.SecondsTo(25);
        Assert.InRange(late, 0.05, 0.3); Assert.True(with.Roll.SpeedAfter(25) < without.Roll.SpeedAfter(25) - 2.5);
        Assert.True(with.StopPosition.Z < without.StopPosition.Z);
        for (var t = 1.7; t < 6.0; t += 0.1) Assert.True(with.PositionAt(t + 0.1).Z >= with.PositionAt(t).Z - 1e-9 && with.SpeedAt(t + 0.1, C) <= with.SpeedAt(t, C) + 1e-9);
        BouncePath In(FieldingCoefficients c) => BouncePath.Compute(new Vector3D(0, 0, 8), new Vector3D(0, -3, 37.8), 0.25, c, IrregularBounce.None);
        Assert.Equal(In(C with { OutfieldRollAirDragPerM = 0.0 }).SettleAtSeconds, In(C).SettleAtSeconds, 12);
    }
}
