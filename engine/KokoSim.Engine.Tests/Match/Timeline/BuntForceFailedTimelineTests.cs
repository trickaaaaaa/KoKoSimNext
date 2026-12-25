using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>バントの封殺失敗（issue #2570）: 狙った塁への送球とセーフを描く／打者は脚力以内。</summary>
public class BuntForceFailedTimelineTests
{
    private static readonly FieldGeometry Field = new();
    private static readonly IReadOnlyList<Fielder> Fielders = Field.StandardAlignment();

    private static BuntResolver.BuntFielding Fielding(int forceBase)
        => new(FieldPosition.Pitcher,
            new HomePlaySituation(new KokoSim.Engine.Core.Vector3D(0, 0, 9.0), 1.3, global::KokoSim.Engine.Players.FielderAttributes.LeagueAverage.ThrowSpeedMps),
            0.0, 0.0, forceBase);

    private static PlayTimeline Build(int forceBase)
    {
        var c = new BaserunningCoefficients();
        var b = new Player { Name = "B", Speed = 50 };
        var r1 = new Player { Name = "R1", Speed = 50 };
        var r2 = forceBase >= 3 ? new Player { Name = "R2", Speed = 50 } : null;
        var r3 = forceBase >= 4 ? new Player { Name = "R3", Speed = 50 } : null;
        var bases = new BaseState { First = r1, Second = r2, Third = r3 };
        BaserunningModel.ApplyBunt(bases, b, BuntResult.InfieldHit);
        return TimelineBuilder.BuildBunt(b, Fielders, BuntResult.InfieldHit, r1, r2, r3,
            bases.First, bases.Second, bases.Third, c, Field, fielding: Fielding(forceBase));
    }

    [Theory]
    [InlineData(2, "second", "走1")]
    [InlineData(3, "third", "走2")]
    [InlineData(4, "home", "走3")]
    public void FailedForce_ThrowsToTheTargetBase_AndRunnerIsSafe(int forceBase, string toBase, string label)
    {
        var tl = Build(forceBase);
        var throws = tl.Ball.Where(s => s.Kind == BallSegmentKind.Throw).ToList();
        Assert.Single(throws);
        Assert.Equal(toBase, throws[0].ToBase);
        var leg = tl.Runners.Single(l => l.Label == label);
        Assert.False(leg.OutAtEnd);
        Assert.True(leg.T1 <= throws[0].T1 + 1e-6, "走者が送球より先に着く（セーフ）");
        Assert.DoesNotContain(tl.Judgements, j => j.Kind == JudgementKind.Out);
        Assert.Equal("野選", tl.Result);   // 記録は犠打＋野選（issue #2614）
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Batter_NeverRunsFasterThanHisLegs(int forceBase)
    {
        var tl = Build(forceBase);
        var leg = tl.Runners.Where(l => l.Label == "打").OrderBy(l => l.T1).First();
        var dist = Math.Sqrt(Math.Pow(leg.To.X - leg.From.X, 2) + Math.Pow(leg.To.Z - leg.From.Z, 2));
        var speed = dist / (leg.T1 - leg.T0);
        Assert.True(speed <= new Player { Speed = 50 }.ToFielder(new BaserunningCoefficients().AbilityEffect).SprintSpeedMps + 0.01,
            $"打者の平均速度 {speed:F1} m/s");
    }
}
