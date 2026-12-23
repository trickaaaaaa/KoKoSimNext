using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>動かなかった走者も塁に立ったまま映る（issue #2571）。プレー前の走者の数＝レッグのある走者の数。</summary>
public sealed class IdleRunnersVisibleTests
{
    private static readonly BaserunningCoefficients C = new();
    private static readonly FieldGeometry Field = new();
    private static readonly IReadOnlyList<Fielder> Fielders = Field.StandardAlignment();
    private static readonly Player Catcher = new() { Position = FieldPosition.Catcher, ArmStrength = 60 };

    private static Player P(string n) => new() { Name = n, Speed = 60, Steal = 60 };

    private static void AssertEveryoneHasALeg(PlayTimeline tl, params Player?[] before)
    {
        foreach (var r in before.Where(r => r is not null))
            Assert.Single(tl.Runners.Where(l => ReferenceEquals(l.Runner, r)).Select(l => l.Label).Distinct());
        // 同じ走者に静止レッグと移動レッグを二重に積まない（静止レッグは動かない走者だけ）。
        foreach (var l in tl.Runners.Where(l => l.Label is "走一" or "走二" or "走三"))
            Assert.Single(tl.Runners.Where(x => ReferenceEquals(x.Runner, l.Runner)).Select(x => x.Label).Distinct());
    }

    [Fact]
    public void Bunt_PopFly_KeepsFirstRunnerAndMovesBatter()
    {
        var b = P("B"); var r1 = P("R1");
        var tl = TimelineBuilder.BuildBunt(b, Fielders, BuntResult.PopOut, r1, null, null, r1, null, null, C, Field);
        AssertEveryoneHasALeg(tl, r1);
        var bat = tl.Runners.Single(l => l.Label == "打");
        Assert.True(bat.T1 > bat.T0);
        Assert.NotEqual(bat.From, bat.To);
    }

    [Fact]
    public void Bunt_FirstAndThird_Sacrifice_KeepsThirdRunner()
    {
        var b = P("B"); var r1 = P("R1"); var r3 = P("R3");
        var bases = new BaseState { First = r1, Third = r3 };
        BaserunningModel.ApplyBunt(bases, b, BuntResult.SacrificeSuccess);
        var tl = TimelineBuilder.BuildBunt(b, Fielders, BuntResult.SacrificeSuccess, r1, null, r3,
            bases.First, bases.Second, bases.Third, C, Field);
        AssertEveryoneHasALeg(tl, r1, r3);
    }

    [Theory]
    [InlineData(StealResult.Safe)]
    [InlineData(StealResult.CaughtStealing)]
    public void Steal_FirstAndThird_KeepsThirdRunner(StealResult res)
    {
        var r1 = P("R1"); var r3 = P("R3");
        var tl = TimelineBuilder.BuildSteal(r1, Catcher, res, C, Field,
            before: new TimelineBuilder.RunnersOnBase(r1, null, r3));
        AssertEveryoneHasALeg(tl, r1, r3);
        var held = tl.Runners.Single(l => ReferenceEquals(l.Runner, r3));
        Assert.Equal(held.From, held.To);
    }

    [Fact]
    public void DoubleSteal_ScorerIsNotDoubled()
    {
        var r1 = P("R1"); var r3 = P("R3");
        var tl = TimelineBuilder.BuildSteal(r1, Catcher, StealResult.Safe, C, Field, doubleStealScorer: r3,
            before: new TimelineBuilder.RunnersOnBase(r1, null, r3));
        AssertEveryoneHasALeg(tl, r1, r3);
        Assert.Equal(2, tl.Runners.Count);
    }

    [Fact]
    public void ThirdSteal_FirstRunnerStays_OrTrails()
    {
        var r1 = P("R1"); var r2 = P("R2");
        var stay = TimelineBuilder.BuildSteal(r2, Catcher, StealResult.Safe, C, Field, StealTarget.Third,
            before: new TimelineBuilder.RunnersOnBase(r1, r2, null));
        AssertEveryoneHasALeg(stay, r1, r2);
        var trail = TimelineBuilder.BuildSteal(r2, Catcher, StealResult.Safe, C, Field, StealTarget.Third,
            trailingRunner: r1, before: new TimelineBuilder.RunnersOnBase(r1, r2, null));
        AssertEveryoneHasALeg(trail, r1, r2);
        Assert.NotEqual(trail.Runners.Single(l => ReferenceEquals(l.Runner, r1)).From, trail.Runners.Single(l => ReferenceEquals(l.Runner, r1)).To);
    }

    [Fact]
    public void SqueezeRundown_KeepsFirstRunner()
    {
        var r1 = P("R1"); var r3 = P("R3");
        var tl = TimelineBuilder.BuildSqueezeRundown(r3, Catcher, false, C, Field,
            new TimelineBuilder.RunnersOnBase(r1, null, r3));
        AssertEveryoneHasALeg(tl, r1, r3);
    }
}
