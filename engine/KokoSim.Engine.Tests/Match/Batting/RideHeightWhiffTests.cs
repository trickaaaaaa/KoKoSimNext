using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Batting;

/// <summary>
/// 高めの直球の伸び（issue #2178・2026-12-08 オーナー決定 案A）。ストレートだけ、空振りの対数オッズに
/// 傾き × 伸びのずれ（能力50の球からの変化量のずれ）× 着弾の高さ（中心0・上端+1・下端−1）を足す。
/// 伸びる球は高めで空振り↑・低めで↓、伸びない球は逆。
/// </summary>
public sealed class RideHeightWhiffTests
{
    private static readonly BattingCoefficients C = new();
    private const double Kmh = 140;   // 割引の基準より速い＝満額

    /// <summary>ストレート（Fastball＝null）。基準（能力50）の変化量は 0.40m。</summary>
    private static PitchTrajectoryFeatures Fastball(double breakM)
        => new(breakM, 0.0, 0.42, Fastball: null, SpreadReference: new WhiffSpreadReference(0.40, 0.0));

    [Fact]
    public void RidingFastball_WhiffsMoreHigh_AndLessLow()
    {
        var riding = Fastball(0.44);
        Assert.True(ContactModel.RideHeightWhiffTerm(riding, Kmh, +1.0, C) > 0.0);
        Assert.True(ContactModel.RideHeightWhiffTerm(riding, Kmh, -1.0, C) < 0.0);
        // 値: 傾き × ずれ × 高さ
        Assert.Equal(C.WhiffRideHeightSlope * 0.04, ContactModel.RideHeightWhiffTerm(riding, Kmh, 1.0, C), 9);
    }

    [Fact]
    public void FlatFastball_IsTheOpposite()
    {
        var flat = Fastball(0.36);
        Assert.True(ContactModel.RideHeightWhiffTerm(flat, Kmh, +1.0, C) < 0.0);
        Assert.True(ContactModel.RideHeightWhiffTerm(flat, Kmh, -1.0, C) > 0.0);
    }

    [Fact]
    public void Zero_ForAverageRide_CenterHeight_BreakingBalls_AndSlopeZero()
    {
        Assert.Equal(0.0, ContactModel.RideHeightWhiffTerm(Fastball(0.40), Kmh, 1.0, C));      // 平均の伸び
        Assert.Equal(0.0, ContactModel.RideHeightWhiffTerm(Fastball(0.44), Kmh, 0.0, C));      // ゾーン中心の高さ
        var breaking = new PitchTrajectoryFeatures(0.10, 0.30, 0.45,
            Fastball: new FastballReference(0.44, 0.0, 0.42), SpreadReference: new WhiffSpreadReference(0.40, 0.25));
        Assert.Equal(0.0, ContactModel.RideHeightWhiffTerm(breaking, Kmh, 1.0, C));             // 変化球
        Assert.Equal(0.0, ContactModel.RideHeightWhiffTerm(new PitchTrajectoryFeatures(0.44, 0.0, 0.42), Kmh, 1.0, C));   // 基準なし
        var off = C with { WhiffRideHeightSlope = 0.0 };
        Assert.Equal(0.0, ContactModel.RideHeightWhiffTerm(Fastball(0.44), Kmh, 1.0, off));
    }

    [Fact]
    public void WhiffProbability_UsesTheHeight()
    {
        var plan = new PitchPlan { Type = PitchType.Fastball, AimX = 0, AimY = 1.0, VelocityKmh = Kmh, Stuff = 50 };
        var b = BatterAttributes.LeagueAverage;
        var riding = Fastball(0.44);
        var high = ContactModel.WhiffProbability(b, plan, riding, true, C, heightInZone: 1.0);
        var mid = ContactModel.WhiffProbability(b, plan, riding, true, C, heightInZone: 0.0);
        var low = ContactModel.WhiffProbability(b, plan, riding, true, C, heightInZone: -1.0);
        Assert.True(high > mid && mid > low);
        // 既定（高さを渡さない）は中心と同じ＝今までと1ビットも同じ
        Assert.Equal(mid, ContactModel.WhiffProbability(b, plan, riding, true, C));
    }

    [Fact]
    public void SlowFastball_GetsTheDeceptionDiscount()
    {
        // 実球速の割引（#837）は issue #2250 で既定は無効（指数0）。割引を効かせたときに、この項にも掛かることを見る。
        var withDiscount = C with { BreakDeceptionExponent = 1.5 };
        var riding = Fastball(0.44);
        Assert.True(ContactModel.RideHeightWhiffTerm(riding, 95, 1.0, withDiscount) < ContactModel.RideHeightWhiffTerm(riding, Kmh, 1.0, withDiscount));
        // 既定（割引なし）では球速によらず同じ
        Assert.Equal(ContactModel.RideHeightWhiffTerm(riding, Kmh, 1.0, C), ContactModel.RideHeightWhiffTerm(riding, 95, 1.0, C), 12);
    }
}
