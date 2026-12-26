using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Players;
using KokoSim.Engine.Tests.Match.Fielding;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// フォースのアウトの判定時刻（issue #2623）。満塁の本塁封殺・外野ゴロの二塁封殺も、ほかの封殺と同じく
/// 球が着いて踏んだ瞬間に「アウト」が出る（走者が走り着くのを待たない）。タッチのアウトは触らない。
/// </summary>
public sealed class ForceOutJudgementTimeTests
{
    private static readonly FieldGeometry Field = new();
    private static readonly BaserunningCoefficients Baserunning = new();
    private static readonly FieldingCoefficients Fielding = new();

    private static PlayTimeline WithRunnerOut(PlayTimeline tl, TimelinePoint to, double runnerArrive, bool force)
    {
        var leg = new RunnerLeg
        {
            Label = "走1", T0 = 0.5, T1 = runnerArrive, From = new TimelinePoint(0, 20), To = to,
            OutAtEnd = true, Force = force, Runner = new Player { Name = "R", Speed = 50 },
        };
        return tl with
        {
            Runners = new List<RunnerLeg>(tl.Runners) { leg },
            Judgements = new List<JudgementEvent>(tl.Judgements)
                { new() { Label = "走1", T = runnerArrive, Kind = JudgementKind.Out } },
        };
    }

    private static double OutTime(PlayTimeline tl) => tl.Judgements.Single(j => j.Label == "走1").T;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HomeForceOut_JudgedWhenTheBallArrives_TagStaysAtRunnerArrival(bool force)
    {
        var play = FieldingPlayFixtures.InfieldGrounder(
            FieldPosition.Shortstop, fieldedX: -8.0, fieldedZ: 20.0, fieldedAtSeconds: 1.4, throwArriveSeconds: 2.6);
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, Field.StandardAlignment(), Field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var tl = WithRunnerOut(baseTl, new TimelinePoint(0, 0), 4.8, force);

        var after = TimelineBuilder.AppendBackHomeThrows(tl, play, Field, 4.8, runnerOut: true, forceAtHome: force);

        var homeArrive = after.Ball.Where(b => b.Kind == BallSegmentKind.Throw && b.ToBase == "home").Max(b => b.T1);
        if (force) Assert.Equal(homeArrive, OutTime(after), 6);
        else Assert.Equal(4.8, OutTime(after), 6);   // タッチのアウトは変えない
        Assert.True(OutTime(after) <= 4.8 + 1e-9);
    }

    [Fact]
    public void OutfieldForceAtSecond_JudgedWhenTheBallArrives()
    {
        var play = FieldingPlayFixtures.OutfieldHit(
            FieldPosition.CenterField, landingX: 0, landingZ: 62.0, fieldedAtSeconds: 3.2, result: BattedBallResult.Single);
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, Field.StandardAlignment(), Field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var second = new TimelinePoint(Field.SecondBase.X, Field.SecondBase.Z);
        var tl = WithRunnerOut(baseTl, second, 7.5, force: true);

        var after = TimelineBuilder.AppendOutfieldReturnThrow(
            tl, play, Field, "second", 7.5, Fielding, Baserunning, runnerOut: true);

        var arrive = after.Ball.Where(b => b.Kind == BallSegmentKind.Throw).Max(b => b.T1);
        Assert.Equal(arrive, OutTime(after), 6);
        Assert.True(arrive < 7.5);
    }
}
