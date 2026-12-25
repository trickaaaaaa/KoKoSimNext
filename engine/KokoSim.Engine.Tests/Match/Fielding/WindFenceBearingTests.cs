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

    [Fact]
    public void Issue_RightCenter30_WindTwo_IsFenceHit_NotHomeRun()
    {
        var f = Koshien(new Vector3D(-2, 0, 0));
        var b = Ball(165, 24, 30);
        var g = Fly(b, f);
        var p = g.FenceCrossPosition;
        Assert.InRange(Math.Atan2(p.X, p.Z) * 180 / Math.PI, 27.5, 29.5);
        Assert.InRange(Math.Sqrt(p.X * p.X + p.Z * p.Z), 106.5, 108.5);
        Assert.InRange(p.Y, 1.5, 2.5);
        var play = FieldingResolver.ResolveDetailed(b, f, Aero, BatterAttributes.LeagueAverage, f.StandardAlignment(), C, new Xoshiro256Random(1));
        Assert.NotEqual(BattedBallResult.HomeRun, play.Result);
    }

    [Fact]
    public void WindCarriesBallOverFoulPole_IsFoul_NotFairHit()
    {
        // 左ポール際（−43°）から風 −X 向き(4m/s)でさらに左へ流れ、ファウル側で柵を越える。
        var f = Koshien(new Vector3D(-4, 0, 0));
        var any = false;
        for (var kmh = 150.0; kmh <= 185.0; kmh += 5)
        {
            var b = Ball(kmh, 30, -43);
            var g = Fly(b, f);
            if (!g.CrossedFence) continue;
            var p = g.FenceCrossPosition;
            if (Math.Abs(Math.Atan2(p.X, p.Z)) <= Math.PI / 4) continue;
            any = true;
            var play = FieldingResolver.ResolveDetailed(b, f, Aero, BatterAttributes.LeagueAverage, f.StandardAlignment(), C, new Xoshiro256Random(1));
            Assert.Equal(BattedBallResult.Foul, play.Result);
        }
        Assert.True(any);
    }

    [Fact]
    public void Hamakaze_LeftRightHomeRunCounts_BeforeAfter()
    {
        // 甲子園の浜風（右翼→左翼 3m/s）。同じ打球格子を、打ち出し方位の柵（変更前）と横切る方位の柵（変更後）で数える。
        var f = Koshien(new Vector3D(-3, 0, 0));
        int oldL = 0, oldR = 0, newL = 0, newR = 0;
        for (var bearing = -44.0; bearing <= 44.0; bearing += 2)
            for (var kmh = 140.0; kmh <= 185.0; kmh += 5)
                for (var angle = 18.0; angle <= 34.0; angle += 4)
                {
                    var b = Ball(kmh, angle, bearing);
                    var fence = f.FenceDistance(bearing * Math.PI / 180.0);
                    var old = BallisticIntegrator.IntegrateToGround(b.ContactPoint(), b.InitialVelocity(), b.SpinVector(), Aero, fenceDistanceM: fence, wind: f.Wind);
                    var now = Fly(b, f);
                    var oldHr = old.CrossedFence && old.FenceCrossPosition.Y >= f.FenceHeightM;
                    var newHr = now.CrossedFence && now.FenceCrossPosition.Y >= f.FenceHeightM
                        && Math.Abs(Math.Atan2(now.FenceCrossPosition.X, now.FenceCrossPosition.Z)) <= Math.PI / 4;
                    if (bearing < 0) { if (oldHr) oldL++; if (newHr) newL++; }
                    else { if (oldHr) oldR++; if (newHr) newR++; }
                }
        _out.WriteLine($"左翼側 HR: 変更前 {oldL} → 変更後 {newL} / 右翼側 HR: 変更前 {oldR} → 変更後 {newR}");
        Assert.True(newR <= oldR);
        Assert.True(newL >= oldL - 20);   // 左は増える側（ポール外で落とす分だけ少し減りうる）
    }

    // ---- issue #2952: 柵の手前に落ちた飛球も、落ちた場所でフェア／ファウルを決める ----

    private static FieldingPlay Play(BattedBall b, FieldGeometry f)
        => FieldingResolver.ResolveDetailed(b, f, Aero, BatterAttributes.LeagueAverage, f.StandardAlignment(), C, new Xoshiro256Random(1));

    private static bool IsFoulOutcome(FieldingPlay p) => p.Result == BattedBallResult.Foul || p.FoulFly;

    [Theory]
    [InlineData(-43.0)]
    [InlineData(-44.0)]
    public void Hamakaze_FlyDriftingOutsideLeftLine_IsFoul_NotHit(double bearing)
    {
        var f = Koshien(new Vector3D(-4, 0, 0));
        var b = Ball(125, 35, bearing);
        var g = Fly(b, f);
        Assert.False(g.CrossedFence);
        Assert.True(Math.Atan2(g.LandingPosition.X, g.LandingPosition.Z) < -Math.PI / 4);
        Assert.True(IsFoulOutcome(Play(b, f)));
    }

    [Fact]
    public void Hamakaze_FlyDriftingInsideRightLine_IsNotFoul()
    {
        var f = Koshien(new Vector3D(-4, 0, 0));
        var b = Ball(125, 35, 46);
        var g = Fly(b, f);
        Assert.InRange(Math.Atan2(g.LandingPosition.X, g.LandingPosition.Z) * 180 / Math.PI, 40, 45);
        Assert.False(IsFoulOutcome(Play(b, f)));
    }

    [Fact]
    public void WindDriftedFoulFly_CaughtByFielder_IsFoulFlyOut()
    {
        var f = Koshien(new Vector3D(-4, 0, 0));
        var found = false;
        for (var kmh = 80.0; kmh <= 130.0 && !found; kmh += 2)
            for (var bearing = -45.0; bearing <= -40.0; bearing += 1)
            {
                var b = Ball(kmh, 55, bearing);
                var g = Fly(b, f);
                if (g.CrossedFence || Math.Atan2(g.LandingPosition.X, g.LandingPosition.Z) >= -Math.PI / 4) continue;
                var p = Play(b, f);
                _out.WriteLine($"{kmh} {bearing} land=({g.LandingPosition.X:F1},{g.LandingPosition.Z:F1}) apex={g.ApexHeightM:F1} {p.Result} ff={p.FoulFly}");
                Assert.True(IsFoulOutcome(p));
                if (p.FoulFly) { Assert.Equal(BattedBallResult.Out, p.Result); found = true; break; }
            }
        Assert.True(found);
    }

    [Fact]
    public void NoWind_BearingOnlyDecidesFoul()
    {
        var f = Koshien(Vector3D.Zero);
        Assert.True(IsFoulOutcome(Play(Ball(125, 35, -46), f)));
        Assert.False(IsFoulOutcome(Play(Ball(125, 35, -44), f)));
    }
}
