using System;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Match.Fielding;

/// <summary>
/// 風で横へ流れた打球は、打ち出した方位でなく実際に横切る方位の柵の高さで本塁打かを決める（issue #2575）。
/// 無風は従来の半径比較のまま1ビットも変わらない。
/// </summary>
public sealed class WindFenceBearingTests
{
    private readonly ITestOutputHelper _out;
    public WindFenceBearingTests(ITestOutputHelper o) => _out = o;

    private static readonly Aerodynamics Aero = new();
    private static readonly FieldingCoefficients C = new();

    private static FieldGeometry Koshien(Vector3D wind) => new()
    {
        LeftFenceM = 95, RightFenceM = 95, CenterFenceM = 118, FenceHeightM = 2.6, Wind = wind,
    };

    private static BattedBall Ball(double kmh, double angle, double bearing)
        => new() { ExitVelocityMps = kmh / 3.6, LaunchAngleDeg = angle, BearingDeg = bearing };

    private static BallisticIntegrator.GroundResult Fly(BattedBall b, FieldGeometry f)
        => BallisticIntegrator.IntegrateToGround(b.ContactPoint(), b.InitialVelocity(), b.SpinVector(), Aero,
            fenceDistanceM: f.FenceDistance(b.BearingDeg * Math.PI / 180.0), wind: f.Wind,
            fenceDistanceAtBearing: f.FenceDistanceClamped);

    [Fact]
    public void NoWind_BearingFenceIsNotUsed_SameAsRadiusComparison()
    {
        var f = Koshien(Vector3D.Zero);
        for (var bearing = -40.0; bearing <= 40.0; bearing += 10)
            for (var kmh = 140.0; kmh <= 185.0; kmh += 5)
            {
                var b = Ball(kmh, 24, bearing);
                var fence = f.FenceDistance(bearing * Math.PI / 180.0);
                var old = BallisticIntegrator.IntegrateToGround(b.ContactPoint(), b.InitialVelocity(), b.SpinVector(), Aero, fenceDistanceM: fence);
                var now = Fly(b, f);
                Assert.Equal(old.CrossedFence, now.CrossedFence);
                Assert.Equal(old.FenceCrossPosition, now.FenceCrossPosition);
                Assert.Equal(old.LandingPosition, now.LandingPosition);
            }
    }

    [Fact]
    public void CrossWind_JudgesByTheFenceActuallyCrossed()
    {
        // 右翼→左翼へ 2m/s（+X=右翼側なので風は −X 向き）。右中間 30° へ打つと左へ流れ、
        // 打ち出し方位より中堅寄り（柵が遠い側）を横切る。
        var f = Koshien(new Vector3D(-2, 0, 0));
        var b = Ball(165, 24, 30);
        var g = Fly(b, f);
        Assert.True(g.CrossedFence);
        var p = g.FenceCrossPosition;
        var crossBearing = Math.Atan2(p.X, p.Z);
        var r = Math.Sqrt(p.X * p.X + p.Z * p.Z);
        _out.WriteLine($"cross bearing={crossBearing * 180 / Math.PI:F2} r={r:F2} y={p.Y:F2}");
        Assert.True(crossBearing < 30.0 * Math.PI / 180.0);
        Assert.Equal(f.FenceDistance(crossBearing), r, 1);
    }

    [Fact]
    public void WindyLeftSide_BallThatClearsTheRealFence_IsHomeRun()
    {
        var f = Koshien(new Vector3D(-4, 0, 0));
        var found = false;
        for (var kmh = 130.0; kmh <= 180.0 && !found; kmh += 1)
        {
            var b = Ball(kmh, 24, -38);
            var g = Fly(b, f);
            if (!g.CrossedFence) continue;
            var p = g.FenceCrossPosition;
            var real = f.FenceDistance(Math.Atan2(p.X, p.Z));
            Assert.Equal(real, Math.Sqrt(p.X * p.X + p.Z * p.Z), 1);
            var play = FieldingResolver.ResolveDetailed(b, f, Aero, BatterAttributes.LeagueAverage, f.StandardAlignment(), C, new Xoshiro256Random(1));
            if (p.Y >= f.FenceHeightM) { Assert.Equal(BattedBallResult.HomeRun, play.Result); found = true; }
            else Assert.NotEqual(BattedBallResult.HomeRun, play.Result);
        }
        Assert.True(found);
    }
}
