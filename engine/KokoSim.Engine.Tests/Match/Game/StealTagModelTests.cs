using System;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>盗塁を刺す捕手の送球の横のずれと、タッチし終えるまでの秒（issue #3617）。</summary>
public sealed class StealTagModelTests
{
    private static readonly BaserunningCoefficients C = new();
    private static readonly FieldGeometry Field = new();
    private static Player Catcher(int accuracy = 50) => new() { Position = FieldPosition.Catcher, ArmStrength = 50 - AbilityScale.Delta, ThrowAccuracy = accuracy - AbilityScale.Delta, Fielding = 50 - AbilityScale.Delta };
    private static readonly Player Runner = new() { Speed = 55, Steal = 55 };

    private static double SigmaM(int accuracy, double distanceM) => StealTagModel.LateralM(ThrowScatterModel.SigmaCmForAccuracy(accuracy), distanceM, C);

    /// <summary>平均の捕手で、二塁まで約1.0m（1.5度×38.8m）。遠いほど・送球が下手なほど大きくずれる。</summary>
    [Fact]
    public void Miss_GrowsWithDistanceAndPoorAccuracy()
    {
        Assert.Equal(1.016, SigmaM(50, C.CatchThrowDistanceM), 3);
        Assert.True(SigmaM(50, C.CatchThrowToThirdDistanceM) < SigmaM(50, C.CatchThrowDistanceM) * 0.75);
        Assert.True(SigmaM(80, C.CatchThrowDistanceM) < SigmaM(50, C.CatchThrowDistanceM));
        Assert.True(SigmaM(20, C.CatchThrowDistanceM) > SigmaM(50, C.CatchThrowDistanceM));
    }

    /// <summary>ぴったりなら基本の秒。大きくずれるほど遅く、走者の来る側（進行方向の右＝負）へずれた球は同じ幅でも早い。</summary>
    [Fact]
    public void Tag_TakesLongerTheFartherTheMiss_AndLessOnTheRunnersSide()
    {
        double Tag(double m) => StealTagModel.TagSeconds(m, 0.0, 50, C);
        Assert.Equal(C.TagSeconds, Tag(0.0), 12);
        Assert.Equal(C.TagSeconds + 0.20, Tag(0.6), 9);
        Assert.Equal(C.TagSeconds + 0.20 + 1.4 / 8.0, Tag(2.0), 9);
        Assert.Equal(C.TagSeconds + (0.20 + 1.4 / 8.0) / 2.0, Tag(-2.0), 9);
        Assert.True(StealTagModel.TagSeconds(2.0, 0.0, 80, C) < Tag(2.0), "捕球のうまい受け手ほど早いはず");
        Assert.True(StealTagModel.TagSeconds(0.0, -30.0, 50, C) > StealTagModel.TagSeconds(0.0, 30.0, 50, C), "低い球のほうが遅いはず");
    }

    /// <summary>期待値の式が、引いて平均した値と合う（AIの読みと実際の判定の平均が食い違わない）。</summary>
    [Theory]
    [InlineData(50, 38.8, 50)]
    [InlineData(20, 38.8, 30)]
    [InlineData(80, 27.4, 70)]
    public void ExpectedTag_MatchesTheAverageOfDraws(int accuracy, double distanceM, int catching)
    {
        var sigma = ThrowScatterModel.SigmaCmForAccuracy(accuracy); var rng = new Xoshiro256Random(3617);
        const int n = 200_000;
        var mean = Enumerable.Range(0, n).Average(_ => { var s = ThrowScatterModel.Sample(sigma, rng); return StealTagModel.TagSeconds(StealTagModel.LateralM(s.LateralCm, distanceM, C), s.VerticalCm, catching, C); });
        Assert.Equal(mean, StealTagModel.ExpectedTagSeconds(sigma, distanceM, catching, C), 2);
    }

    /// <summary>実際の判定でも、AIの読みと同じ割合で成功する（ずれを運の幅から引いているので、二重に数えて能力の差が薄まらない）。</summary>
    [Theory]
    [InlineData(45, 50)]
    [InlineData(60, 50)]
    [InlineData(75, 30)]
    public void SuccessRate_MatchesTheAiReading(int legs, int accuracy)
    {
        var runner = new Player { Speed = legs, Steal = legs }; var catcher = Catcher(accuracy); var rng = new Xoshiro256Random(36170); const int n = 40_000;
        double safe = 0, counted = 0;
        for (var i = 0; i < n; i++) { var v = StealResolver.ResolveVerdict(runner, catcher, C, rng); if (v.Wild) continue; counted++; if (v.Safe) safe++; }
        Assert.InRange(safe / counted - StealResolver.SuccessProbability(runner, catcher, C), -0.02, 0.02);
    }

    /// <summary>送球がずれる割合と、悪送球の割合。ずれ幅を広げても、抜ける球は増えない。</summary>
    [Fact]
    public void AThirdOfThrowsMissByAMeter_WithoutMoreWildOnes()
    {
        var rng = new Xoshiro256Random(36171); const int n = 40_000; int meter = 0, two = 0, wild = 0;
        for (var i = 0; i < n; i++)
        {
            var v = StealResolver.ResolveVerdict(Runner, Catcher(), C, rng); var m = Math.Abs(v.ThrowScatter!.Value.LateralCm) / 100.0;
            if (m >= 1.0) meter++; if (m >= 2.0) two++; if (v.Wild) wild++;
        }
        Assert.InRange(meter / (double)n, 0.30, 0.35);
        Assert.InRange(two / (double)n, 0.035, 0.065);
        Assert.InRange(wild / (double)n, 0.004, 0.009);   // 以前と同じ 0.6%
    }

    /// <summary>絵: 横へずれた球は受け手が動いて捕り、タッチの秒だけかけて塁へ運ぶ。捕る位置は判定のずれと同じ。受け手は人の脚で間に合う。</summary>
    [Theory]
    [InlineData(StealTarget.Second, 2.0)]
    [InlineData(StealTarget.Second, -1.5)]
    [InlineData(StealTarget.Third, 1.6)]
    [InlineData(StealTarget.Third, -1.2)]
    public void Picture_TakesTheBallWhereItWent_AndCarriesItBack(StealTarget target, double lateralM)
    {
        var tag = StealTagModel.TagSeconds(lateralM, 0.0, 50, C);
        var v = StealResolver.Forced(Runner, Catcher(), C, StealResult.CaughtStealing, target: target);
        var tl = TimelineBuilder.BuildSteal(Runner, Catcher(), v.Result, C, Field, target, runnerSeconds: v.RunnerSeconds, defenseSeconds: v.DefenseSeconds,
            throwScatter: new ThrowScatterModel.Scatter(lateralM * 100.0, 0.0), tagSeconds: tag);
        var thrown = tl.Ball.Single(b => b.TagSeconds is not null); var carry = tl.Ball.Last(); var bag = tl.Runners.Single(r => r.Label == "走").To;
        double dx = thrown.To.X - bag.X, dz = thrown.To.Z - bag.Z, len = Math.Sqrt(bag.X * bag.X + bag.Z * bag.Z);
        Assert.Equal(lateralM, (dx * -bag.Z + dz * bag.X) / len, 6);
        Assert.Equal(Math.Abs(lateralM), Math.Sqrt(dx * dx + dz * dz), 6);
        // 走者の来る側へずれた球（負）は、塁よりも走者に近い
        var from = tl.Runners.Single(r => r.Label == "走").From; double D(TimelinePoint a, TimelinePoint b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));
        Assert.Equal(lateralM < 0, D(thrown.To, from) < D(bag, from));
        Assert.Equal(BallSegmentKind.Carry, carry.Kind); Assert.Equal(bag, carry.To); Assert.Equal(v.DefenseSeconds, carry.T1, 6);
        var receiver = tl.Moves.Where(m => m.Role == thrown.ToRole).OrderBy(m => m.T0).ToList();
        Assert.True(receiver.Count >= 3, "受け手が捕りに動いて戻る動きが無い");
        for (var i = 1; i < receiver.Count; i++) Assert.True(receiver[i].T0 >= receiver[i - 1].T1 - 1e-9, "受け手の動きが重なっている");
        var side = receiver.Last(m => m.T1 <= thrown.T1); Assert.True(D(receiver[0].To, side.To) / (side.T1 - side.T0) < 7.0, "受け手が人の脚より速く動いている");
    }

    /// <summary>グラブの届く幅の中なら、受け手は動かない（ずれは球の絵にだけ出る）。</summary>
    [Fact]
    public void SmallMiss_LeavesTheReceiverOnTheBag()
    {
        var v = StealResolver.Forced(Runner, Catcher(), C, StealResult.CaughtStealing);
        var tl = TimelineBuilder.BuildSteal(Runner, Catcher(), v.Result, C, Field, runnerSeconds: v.RunnerSeconds, defenseSeconds: v.DefenseSeconds, throwScatter: new ThrowScatterModel.Scatter(40.0, 0.0), tagSeconds: 0.35);
        Assert.Single(tl.Moves, m => m.Role == FieldPosition.Shortstop);
        Assert.DoesNotContain(tl.Ball, b => b.Kind == BallSegmentKind.Carry);
    }
}
