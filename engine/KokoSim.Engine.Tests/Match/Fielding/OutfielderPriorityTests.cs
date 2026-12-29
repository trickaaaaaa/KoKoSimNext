using System;
using System.Collections.Generic;
using System.Linq;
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
/// 内野と外野の間の飛球は、前へ出てくる外野手が優先（オーナー承認 2026-12-30）。捕り手を到達の早い順だけで選ぶと、反応と出足の速い
/// 内野手が25m背走して、すぐ後ろの外野手より先に捕っていた。
/// </summary>
public sealed class OutfielderPriorityTests
{
    private readonly ITestOutputHelper _out;
    public OutfielderPriorityTests(ITestOutputHelper output) => _out = output;

    private static readonly FieldGeometry Field = new();
    private static readonly FieldingCoefficients On = new() { ErrorBaseProb = 0, FlyErrorBaseProb = 0 };
    private static readonly FieldingCoefficients Off = On with { OutfielderPriorityBackM = 0.0 };

    private static FieldingPlay Resolve(double evKmh, double laDeg, double bearingDeg, FieldingCoefficients coeff)
        => FieldingResolver.ResolveDetailed(
            new BattedBall { ExitVelocityMps = evKmh / 3.6, LaunchAngleDeg = laDeg, BearingDeg = bearingDeg },
            Field, new Aerodynamics(), BatterAttributes.LeagueAverage, Field.StandardAlignment(), coeff, new Xoshiro256Random(7));

    private static double Depth(double x, double z) => Math.Sqrt(x * x + z * z);
    private static bool IsOutfielder(FieldPosition? p) => p is FieldPosition.LeftField or FieldPosition.CenterField or FieldPosition.RightField;
    private static double StandDepth(FieldPosition? p) { var f = Field.StandardAlignment().First(x => x.Position == p); return Depth(f.Location.X, f.Location.Z); }

    /// <summary>高く上がった飛球を、方位と強さを変えて並べる。</summary>
    private static IEnumerable<(double Ev, double La, double Bearing)> HighFlies()
    {
        for (var bearing = -40.0; bearing <= 40.0; bearing += 4.0)
            for (var la = 50.0; la <= 70.0; la += 5.0)
                for (var ev = 85.0; ev <= 135.0; ev += 5.0)
                    yield return (ev, la, bearing);
    }

    [Fact]
    public void DeepFlyBehindTheInfield_GoesToTheOutfielderComingIn()
    {
        int moved = 0, runnersBack = 0;
        foreach (var (ev, la, bearing) in HighFlies())
        {
            var before = Resolve(ev, la, bearing, Off);
            var after = Resolve(ev, la, bearing, On);
            // アウトになるかどうかは変えない（どちらも届く飛球だけ、捕る人が替わる）
            Assert.Equal(before.Result == BattedBallResult.Out, after.Result == BattedBallResult.Out);
            if (before.Result != BattedBallResult.Out || IsOutfielder(before.FielderRole)) { Assert.Equal(before.FielderRole, after.FielderRole); continue; }

            var back = Depth(before.LandingX, before.LandingZ) - StandDepth(before.FielderRole);
            if (IsOutfielder(after.FielderRole)) { moved++; Assert.True(back >= On.OutfielderPriorityBackM - 1.0, $"浅い飛球まで外野手が捕った（内野手の後ろ {back:F1}m・{ev}km/h {la}° {bearing}°）"); }
            else
            {
                Assert.Equal(before.FielderRole, after.FielderRole);
                if (back >= On.OutfielderPriorityBackM + 1.0) runnersBack++;   // 外野手が間に合わない飛球だけが残る
            }
        }
        _out.WriteLine($"外野手に替わった {moved} 本・外野手が間に合わず内野手が深く下がって捕る {runnersBack} 本");
        Assert.True(moved >= 10, $"外野手に替わった飛球が {moved} 本しか無い");
    }

    /// <summary>外野手が捕るときも、人の足で間に合っている（絵で瞬間移動しない）。</summary>
    [Fact]
    public void OutfielderWhoTakesIt_ArrivesInTime()
    {
        foreach (var (ev, la, bearing) in HighFlies())
        {
            var play = Resolve(ev, la, bearing, On);
            if (play.Result != BattedBallResult.Out || !IsOutfielder(play.FielderRole)) continue;
            var f = Field.StandardAlignment().First(x => x.Position == play.FielderRole);
            var dist = Depth(play.LandingX - f.Location.X, play.LandingZ - f.Location.Z);
            var run = play.HangTimeSeconds - f.Attributes.ReactionDelaySeconds;
            Assert.True(dist <= run * f.Attributes.SprintSpeedMps + 1e-6, $"{play.FielderRole} が {dist:F1}m を {run:F2}秒で走る");
        }
    }

    /// <summary>内野の定位置の近くの飛球は、外野手が間に合っても内野手が捕る。</summary>
    [Theory]
    [InlineData(FieldPosition.Shortstop)]
    [InlineData(FieldPosition.SecondBase)]
    public void PopUpNearTheInfielder_StaysWithHim(FieldPosition who)
    {
        var f = Field.StandardAlignment().First(x => x.Position == who);
        var bearing = Math.Atan2(f.Location.X, f.Location.Z) * 180.0 / Math.PI;
        var seen = 0;
        for (var ev = 85.0; ev <= 130.0; ev += 2.5)
        {
            var play = Resolve(ev, 65.0, bearing, On);
            var back = Depth(play.LandingX, play.LandingZ) - Depth(f.Location.X, f.Location.Z);
            if (play.Result != BattedBallResult.Out || back < -8.0 || back > On.OutfielderPriorityBackM - 2.0) continue;
            seen++;
            Assert.False(IsOutfielder(play.FielderRole), $"{ev}km/h・定位置の {back:F1}m 後ろを {play.FielderRole} が捕った");
        }
        Assert.True(seen >= 3, "前提: 定位置の近くへ上がる飛球がある");
    }
}
