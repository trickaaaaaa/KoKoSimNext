using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Pitching;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Pitching;

/// <summary>
/// 打球にだけ効かせる抗力の倍率（issue #2131）。同じ初速・角度での飛距離を MLB の実測（Statcast）に合わせるための軸で、
/// 投球の軌道（三振・変化量の校正）は動かさない。
/// </summary>
public sealed class BattedBallDragScaleTests
{
    private static Vector3D FlyBall(double speedMps, double angleDeg)
    {
        var a = angleDeg * System.Math.PI / 180.0;
        return new Vector3D(0, speedMps * System.Math.Sin(a), speedMps * System.Math.Cos(a));
    }

    [Fact]
    public void ScaleOne_IsBitIdentical()
    {
        var plain = new Aerodynamics { BattedBallDragScale = 1.0 };
        var one = new Aerodynamics() with { BattedBallDragScale = 1.0 };
        Assert.Same(plain, plain.ForBattedBall());

        var contact = new Vector3D(0, 1.0, 0);
        var spin = new Vector3D(-1800 * 2 * System.Math.PI / 60.0, 0, 0);
        var a = BallisticIntegrator.IntegrateToGround(contact, FlyBall(38.0, 30.0), spin, plain);
        var b = BallisticIntegrator.IntegrateToGround(contact, FlyBall(38.0, 30.0), spin, one);
        Assert.Equal(a.LandingPosition.Z, b.LandingPosition.Z);
        Assert.Equal(a.HangTimeSeconds, b.HangTimeSeconds);
    }

    [Fact]
    public void LargerScale_ShortensTheBattedBall()
    {
        var plain = new Aerodynamics { BattedBallDragScale = 1.0 };
        var heavy = plain with { BattedBallDragScale = 1.2 };
        var contact = new Vector3D(0, 1.0, 0);
        var near = BallisticIntegrator.IntegrateToGround(contact, FlyBall(38.0, 30.0), Vector3D.Zero, heavy);
        var far = BallisticIntegrator.IntegrateToGround(contact, FlyBall(38.0, 30.0), Vector3D.Zero, plain);
        Assert.True(near.LandingPosition.Z < far.LandingPosition.Z - 1.0, $"{near.LandingPosition.Z:F1} vs {far.LandingPosition.Z:F1}");

        // 倍率は抗力係数そのものを掛けたのと同じ弾道になる。
        var direct = BallisticIntegrator.IntegrateToGround(contact, FlyBall(38.0, 30.0), Vector3D.Zero, plain with { DragCoefficient = plain.DragCoefficient * 1.2 });
        Assert.Equal(direct.LandingPosition.Z, near.LandingPosition.Z, 9);
    }

    [Fact]
    public void Scale_DoesNotTouchThePitch()
    {
        var plain = new Aerodynamics { BattedBallDragScale = 1.0 };
        var heavy = plain with { BattedBallDragScale = 1.3 };
        var release = new Vector3D(0, 1.8, 0);
        var v0 = new Vector3D(0, 0, 140.0 / 3.6);
        var a = BallisticIntegrator.IntegrateToPlate(release, v0, Vector3D.Zero, plain, 16.74);
        var b = BallisticIntegrator.IntegrateToPlate(release, v0, Vector3D.Zero, heavy, 16.74);
        Assert.Equal(a.FlightTimeSeconds, b.FlightTimeSeconds);
        Assert.Equal(a.CrossingPosition.Y, b.CrossingPosition.Y);
    }
}
