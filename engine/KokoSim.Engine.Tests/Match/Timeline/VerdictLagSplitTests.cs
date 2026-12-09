using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Players;
using KokoSim.Engine.Tests.Match.Fielding;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// 判定に合わせる遅れを中継の内野手へ全部乗せず、外野手の握り替え・送球の球速・中継の握り替えへ散らす（issue #1854）。
/// 表示専用＝判定・結果・乱数は触らない。
/// </summary>
public sealed class VerdictLagSplitTests
{
    private static readonly TimelineBuilder.VerdictLagCaps Caps = new(0.05, 0.12, 0.05, 0.06);

    [Fact]
    public void TagWaitSpread_LeavesTheMinimumWait_AndStopsAtTheCaps()
    {
        // issue #1944: 待ち 1.0 秒 → 下限 0.3 を残した 0.7 秒を、上限の合計（直接 0.17／中継 0.28）まで
        Assert.Equal(0.17, TimelineBuilder.TagWaitSpread(10.0, 11.0, Caps, hasRelay: false), 9);
        Assert.Equal(0.28, TimelineBuilder.TagWaitSpread(10.0, 11.0, Caps, hasRelay: true), 9);
        Assert.Equal(0.10, TimelineBuilder.TagWaitSpread(10.0, 10.0 + TimelineBuilder.TagWaitMinSeconds + 0.10, Caps, hasRelay: true), 9);
        Assert.Equal(0.0, TimelineBuilder.TagWaitSpread(10.0, 10.2, Caps, hasRelay: true), 9);
        Assert.Equal(0.0, TimelineBuilder.TagWaitSpread(10.0, 9.0, Caps, hasRelay: true), 9);
    }

    [Fact]
    public void Split_DistributesInProportionToCaps_AndConservesTheLag()
    {
        var s = TimelineBuilder.SplitVerdictLag(0.115, Caps, hasRelay: true);
        var total = s.OutfieldHold + s.Leg1Slowdown + s.RelayHold + s.Leg2Slowdown + s.Surplus;
        Assert.Equal(0.115, total, 9);
        Assert.Equal(0.0, s.Surplus, 9);
        // 上限 0.05:0.12:0.05:0.06 → 配分 = lag × 上限 / 合計(0.28)
        Assert.Equal(0.115 * 0.05 / 0.28, s.OutfieldHold, 9);
        Assert.Equal(0.115 * 0.12 / 0.28, s.Leg1Slowdown, 9);
    }

    [Fact]
    public void Split_NeverExceedsCaps_AndLeavesTheRestAsSurplus()
    {
        var s = TimelineBuilder.SplitVerdictLag(1.0, Caps, hasRelay: true);
        Assert.Equal(0.05, s.OutfieldHold, 9);
        Assert.Equal(0.12, s.Leg1Slowdown, 9);
        Assert.Equal(0.05, s.RelayHold, 9);
        Assert.Equal(0.06, s.Leg2Slowdown, 9);
        Assert.Equal(1.0 - 0.28, s.Surplus, 9);
    }

    [Fact]
    public void Split_DirectReturn_SpreadsOverFirstTwoSectionsOnly()
    {
        var s = TimelineBuilder.SplitVerdictLag(0.10, Caps, hasRelay: false);
        Assert.Equal(0.0, s.RelayHold);
        Assert.Equal(0.0, s.Leg2Slowdown);
        Assert.Equal(0.10, s.OutfieldHold + s.Leg1Slowdown + s.Surplus, 9);
        Assert.Equal(0.0, s.RelayExtraHold(false));
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-0.3)]
    public void Split_NoLagOrAhead_DistributesNothing(double lag)
        => Assert.Equal(default, TimelineBuilder.SplitVerdictLag(lag, Caps, hasRelay: true));

    [Fact]
    public void Plan_Relay_SmallLagIsNotAllHeldByTheCutoffMan()
    {
        // 物理の到達 = 3.0 + 1.0 + 0.55 + 1.0 = 5.55。判定に合わせて 0.2 秒遅らせる
        var plan = TimelineBuilder.PlanThrowChain(3.0, 5.75, 1.0, 1.0, 0.55, hasRelay: true, Caps);
        Assert.Equal(5.75, plan.Leg2T1, 9);
        Assert.True(plan.RelayExtraHeld < 0.2 - 0.1, $"遅れの大半を中継が持っている（{plan.RelayExtraHeld:F3}s）");
        Assert.True(plan.Leg1T0 > 3.0, "外野手の握り替えへ配られていない");
        Assert.True(plan.Leg1T1 - plan.Leg1T0 > 1.0, "1本目の球速へ配られていない");
        Assert.True(plan.Leg2T1 - plan.Leg2T0 > 1.0, "2本目の球速へ配られていない");
        Assert.True(plan.Leg1T1 <= plan.Leg2T0 + 1e-9);
        Assert.Equal(plan.Leg2T0 - plan.Leg1T1, 0.55 + plan.RelayExtraHeld, 9);
    }

    [Fact]
    public void Plan_Relay_LargeLagBeyondCaps_RemainderGoesToTheCutoffMan()
    {
        var plan = TimelineBuilder.PlanThrowChain(3.0, 6.55, 1.0, 1.0, 0.55, hasRelay: true, Caps);
        // lag = 1.0。上限の合計 0.28 を超えた 0.72 は中継、さらに中継の上限 0.05
        Assert.Equal(0.72 + 0.05, plan.RelayExtraHeld, 9);
    }

    [Fact]
    public void Plan_Ahead_ShrinksTheHoldAndKeepsReleaseAndSpeeds()
    {
        // アウト確定で前へ詰める（lag < 0）: 握り替えを縮めるだけ
        var plan = TimelineBuilder.PlanThrowChain(3.0, 5.35, 1.0, 1.0, 0.55, hasRelay: true, Caps);
        Assert.Equal(3.0, plan.Leg1T0, 9);
        Assert.Equal(1.0, plan.Leg1T1 - plan.Leg1T0, 9);
        Assert.Equal(1.0, plan.Leg2T1 - plan.Leg2T0, 9);
        Assert.Equal(0.35, plan.Leg2T0 - plan.Leg1T1, 9);
    }

    [Fact]
    public void Plan_Direct_SlowsTheThrowWithinCapAndHoldsTheRest()
    {
        var plan = TimelineBuilder.PlanThrowChain(3.0, 4.8, 1.5, 0.0, 0.0, hasRelay: false, Caps);
        Assert.Equal(4.8, plan.Leg1T1, 9);
        var flight = plan.Leg1T1 - plan.Leg1T0;
        Assert.InRange(flight, 1.5, 1.5 + Caps.Leg1Slowdown + 1e-9);
    }

    [Fact]
    public void Caps_AWeakFielderHasNoRoomLeft_AStrongOneHasMore()
    {
        var c = new BaserunningCoefficients();
        var strong = TimelineBuilder.VerdictLagCapsFor(80, 40, 1.2, 25, 0.8, c.OutfieldTransferSeconds, c.RelayTransferSeconds, c);
        var weak = TimelineBuilder.VerdictLagCapsFor(10, 40, 1.6, 25, 0.8, c.OutfieldTransferSeconds, c.RelayTransferSeconds, c);
        Assert.True(strong.OutfieldHold > 0 && strong.RelayHold > 0);
        Assert.Equal(0.0, weak.OutfieldHold);
        Assert.Equal(0.0, weak.RelayHold);
        Assert.Equal(0.0, weak.Leg1Slowdown);   // 40m を 1.6 秒＝25m/s は「肩の弱い選手」より遅い
    }

    /// <summary>再現: 判定がセーフで物理は送球が先のとき、中継が握り替えを超えて持つ秒は遅れよりずっと小さい。</summary>
    [Theory]
    [InlineData(0.15)]
    [InlineData(0.30)]
    public void BackHome_SafeButThrowPhysicallyFirst_RelayDoesNotHoldTheWholeLag(double lagSeconds)
    {
        var field = new FieldGeometry();
        var play = FieldingPlayFixtures.OutfieldHit(FieldPosition.CenterField, landingX: 0, landingZ: 85, fieldedAtSeconds: 3.2);
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, field.StandardAlignment(), field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var floor = TimelineBuilder
            .AppendBackHomeThrows(baseTl, play, field, 0.0, runnerOut: true).Ball.Where(b => b.Kind == BallSegmentKind.Throw).Max(b => b.T1);
        var c = new BaserunningCoefficients();
        var transferFactor = new FielderAttributes { Fielding = play.FielderFielding }
            .TransferFactor(c.TransferFieldingSlope, c.TransferFactorMin);
        var nominalHold = c.RelayTransferSeconds * transferFactor;

        // 物理の到達 = 最速 + 握り替え。走者の到達を「物理 + lag − 0.2 + タッチ秒」に置く＝セーフ側のガード（タッチ完了で
        // 見る・issue #1870 案C）が lag ぶん遅らせる
        var physical = floor + nominalHold;
        var tl = TimelineBuilder.AppendBackHomeThrows(
            baseTl, play, field, homeArriveAnchor: physical + lagSeconds - 0.20 + c.HomeTagSeconds, runnerOut: false);

        var throws = tl.Ball.Where(b => b.Kind == BallSegmentKind.Throw).OrderBy(b => b.T0).ToList();
        Assert.Equal(2, throws.Count);
        Assert.Equal(physical + lagSeconds, throws[1].T1, 6);
        var extraHeld = throws[1].T0 - throws[0].T1 - nominalHold;
        Assert.True(extraHeld < lagSeconds * 0.5, $"中継が遅れ {lagSeconds:F2}s の大半（{extraHeld:F3}s）を持っている");
        Assert.True(extraHeld >= -1e-9);

        // 各送球の球速は「肩の弱い選手」を下回らない
        var weakArm = new FielderAttributes { ArmStrength = 20 }.ThrowSpeedMps;
        foreach (var t in throws)
        {
            var dist = System.Math.Sqrt(System.Math.Pow(t.To.X - t.From.X, 2) + System.Math.Pow(t.To.Z - t.From.Z, 2));
            Assert.True(dist / (t.T1 - t.T0) >= System.Math.Min(weakArm, play.FielderThrowSpeedMps!.Value) - 1e-6);
        }

        // 同じ入力なら同じ絵（乱数不使用）
        var again = TimelineBuilder.AppendBackHomeThrows(
            baseTl, play, field, homeArriveAnchor: physical + lagSeconds - 0.20 + c.HomeTagSeconds, runnerOut: false);
        Assert.Equal(tl.Ball.Select(b => (b.T0, b.T1)), again.Ball.Select(b => (b.T0, b.T1)));
    }
}
