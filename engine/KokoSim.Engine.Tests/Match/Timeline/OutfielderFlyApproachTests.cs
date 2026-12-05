using System;
using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Players;
using KokoSim.Engine.Tests.Match.Fielding;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// 内野手が捕るフライで、落下点に近い外野手が一歩も動かない絵の修正（issue #2106・表示専用）。
/// 近い外野手は落下点へ向かって走り、内野手が捕る前に手前で止まる。遠い内野のポップフライ・外野手が捕る飛球・内野ゴロは変えない。
/// </summary>
public sealed class OutfielderFlyApproachTests
{
    private static readonly FieldGeometry Field = new();

    private static PlayTimeline Build(FieldingPlay play, bool runnersOn = false) =>
        TimelineBuilder.BuildBattedBall(play, Field.StandardAlignment(), Field, null, runnersOn, TimelineBuilder.DescribeResult(play));

    private static double Distance(TimelinePoint a, TimelinePoint b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Z - b.Z, 2));

    private static TimelinePoint Start(FieldPosition role)
    {
        var f = Field.StandardAlignment().First(x => x.Position == role);
        return new TimelinePoint(f.Location.X, f.Location.Z);
    }

    private static double ForwardRun(PlayTimeline tl, FieldPosition role, TimelinePoint ball)
    {
        var leg = tl.Moves.Where(m => m.Role == role).OrderBy(m => m.T0).First();
        return Distance(Start(role), ball) - Distance(leg.To, ball);
    }

    [Theory]
    [InlineData(FieldPosition.Shortstop, -12.0, 55.0, FieldPosition.CenterField)]
    [InlineData(FieldPosition.SecondBase, 10.0, 52.0, FieldPosition.CenterField)]
    [InlineData(FieldPosition.Shortstop, -22.0, 50.0, FieldPosition.LeftField)]
    public void ShallowFlyCaughtByInfielder_NearestOutfielderRunsTowardTheBall(
        FieldPosition catcher, double x, double z, FieldPosition outfielder)
    {
        var play = FieldingPlayFixtures.CaughtFly(catcher, landingX: x, landingZ: z, hangTimeSeconds: 3.5);
        var tl = Build(play);
        var ball = new TimelinePoint(x, z);

        Assert.True(ForwardRun(tl, outfielder, ball) >= 5.0, "外野手が落下点へ向かっていない");
        var leg = tl.Moves.Where(m => m.Role == outfielder).OrderBy(m => m.T0).First();
        Assert.True(Distance(leg.To, ball) >= 8.0, "内野手が捕るのに落下点まで突っ込んでいる");
        Assert.True(leg.T1 <= TimelineBuilder.ContactAt + 3.5 + 1e-9, "内野手が捕る後に着いている");
    }

    [Fact]
    public void DeepFoulFlyCaughtByFirstBaseman_RightFielderRunsTowardTheBall()
    {
        var play = FieldingPlayFixtures.CaughtFly(FieldPosition.FirstBase, landingX: 42.0, landingZ: 42.0, hangTimeSeconds: 4.0)
            with { FoulFly = true };
        var tl = Build(play);

        Assert.True(ForwardRun(tl, FieldPosition.RightField, new TimelinePoint(42.0, 42.0)) >= 5.0, "ライトが動いていない");
    }

    [Fact]
    public void ApproachingOutfielder_NeverExceedsSprintSpeed_AndReturnsToPost()
    {
        var play = FieldingPlayFixtures.CaughtFly(FieldPosition.Shortstop, landingX: -12.0, landingZ: 55.0, hangTimeSeconds: 2.2);
        var tl = Build(play);
        var cap = Math.Max(4.0, new FielderAttributes().SprintSpeedMps) * 1.001;
        var legs = tl.Moves.Where(m => m.Role == FieldPosition.CenterField).OrderBy(m => m.T0).ToArray();

        Assert.True(legs.Length >= 2, "行って戻る2本でない");
        var prev = Start(FieldPosition.CenterField);
        foreach (var leg in legs)
        {
            Assert.True(Distance(prev, leg.To) / (leg.T1 - leg.T0) <= cap, "脚力を超えた");
            prev = leg.To;
        }
        Assert.True(Distance(prev, Start(FieldPosition.CenterField)) < 0.5, "定位置へ戻っていない");
    }

    [Fact]
    public void InfieldPopUp_FarFromOutfielders_LeavesThemAlone()
    {
        // 内野の高いフライは外野手から遠い＝従来どおり持ち場より4mまでしか前へ出さない（#1）
        var pop = Build(FieldingPlayFixtures.CaughtFly(FieldPosition.ThirdBase, landingX: -15.0, landingZ: 26.0, hangTimeSeconds: 3.5));
        foreach (var of in new[] { FieldPosition.LeftField, FieldPosition.CenterField, FieldPosition.RightField })
        {
            var first = pop.Moves.Where(m => m.Role == of).OrderBy(m => m.T0).First();
            Assert.True(first.To.Z >= Start(of).Z - 4.0 - 1e-9, $"{of} が内野のポップフライで前へ出すぎた");
        }
    }
}
