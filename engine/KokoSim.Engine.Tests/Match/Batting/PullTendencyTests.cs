using System;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Batting;

/// <summary>
/// 打球方向のくせ（隠し能力・issue #2045・設計書25 §4.7）: 引っ張りの中心を値そのもの[deg]だけずらす。
/// ＋＝その打者の引っ張り方向（右打者は三塁側＝負・左打者は一塁側＝正）。平均の打者（持っていない＝0）は恒等。
/// 動かすのは打球方向だけ（初速・角度・乱数列は同じ）。
/// </summary>
public sealed class PullTendencyTests
{
    private static readonly BattingCoefficients Coeff = new();
    private static readonly PitchTrajectoryFeatures Features = new(0.3, 0.0, 0.45);

    private static PitchPlan Plan() => new()
    {
        Type = PitchType.Fastball,
        AimX = 0.0,
        AimY = 0.5,
        VelocityKmh = 135.0,
        Stuff = 0.0,
    };

    private static BatterAttributes Batter(Handedness bats, double? pullDeg)
    {
        var b = BatterAttributes.LeagueAverage with { Bats = bats };
        return pullDeg is { } v ? b with { Hidden = HiddenTraits.Empty.With(HiddenTraitCatalog.PullTendency.Id, v) } : b;
    }

    [Fact]
    public void Catalog_Row_IsPhysicalDegrees_OnTheBatter_WithItsOwnStream()
    {
        var d = HiddenTraitCatalog.PullTendency;
        Assert.Equal("pull_tendency", d.Id);
        Assert.Equal(HiddenTraitRole.Batter, d.Role);
        Assert.Equal(HiddenTraitKind.Physical, d.Kind);
        Assert.Equal(AbilityEntry.None, d.Entry);
        Assert.Equal("°", d.Unit);
        Assert.Equal(0x2045UL, d.StreamSalt);
        Assert.Equal(0.0, d.Neutral);
        Assert.Contains(d, HiddenTraitCatalog.All);
    }

    [Theory]
    [InlineData(Handedness.Right)]
    [InlineData(Handedness.Left)]
    public void Neutral_IsIdentity_MissingOrZero(Handedness bats)
    {
        // 持っていない打者と 0 を持つ打者は、同じ乱数列で1ビットも同じ打球方向。
        for (ulong seed = 1; seed <= 50; seed++)
        {
            var a = ContactModel.BearingDeg(Batter(bats, null), 0.3, 12.0, Coeff, new Xoshiro256Random(seed));
            var b = ContactModel.BearingDeg(Batter(bats, 0.0), 0.3, 12.0, Coeff, new Xoshiro256Random(seed));
            Assert.Equal(a, b);
        }
        Assert.Equal(0.0, ContactModel.PullTendencyDeg(Batter(bats, null)));
    }

    [Theory]
    [InlineData(Handedness.Right, 4.0, -4.0)]    // 右打者の引っ張り＝三塁側（負）
    [InlineData(Handedness.Right, -8.0, 8.0)]    // 右打者の流し＝一塁側
    [InlineData(Handedness.Left, 4.0, 4.0)]      // 左打者の引っ張り＝一塁側（正）
    [InlineData(Handedness.Left, -8.0, -8.0)]
    public void Shift_IsTheValue_TowardThePullSide(Handedness bats, double pullDeg, double expectedShift)
    {
        for (ulong seed = 1; seed <= 50; seed++)
        {
            var baseDeg = ContactModel.BearingDeg(Batter(bats, null), -0.4, 25.0, Coeff, new Xoshiro256Random(seed));
            var shifted = ContactModel.BearingDeg(Batter(bats, pullDeg), -0.4, 25.0, Coeff, new Xoshiro256Random(seed));
            Assert.Equal(expectedShift, shifted - baseDeg, 9);
        }
    }

    [Fact]
    public void Shift_IsNotScaledByTheOppositeFieldSkillFactor()
    {
        // 流し打ち（スキル）は引っ張りの項（タイミング・打球角）の係数だけを縮める。くせの項は縮めない＝別の経路。
        var scaled = Coeff with
        {
            BearingPullPerTiming = Coeff.BearingPullPerTiming * 0.55,
            BearingPullGroundDeg = Coeff.BearingPullGroundDeg * 0.55,
            BearingPullFlyDeg = Coeff.BearingPullFlyDeg * 0.55,
        };
        var baseDeg = ContactModel.BearingDeg(Batter(Handedness.Right, null), 0.5, 5.0, scaled, new Xoshiro256Random(9));
        var shifted = ContactModel.BearingDeg(Batter(Handedness.Right, 6.0), 0.5, 5.0, scaled, new Xoshiro256Random(9));
        Assert.Equal(-6.0, shifted - baseDeg, 9);
    }

    [Theory]
    [InlineData(Handedness.Right)]
    [InlineData(Handedness.Left)]
    public void Resolve_MovesOnlyTheBearing_ExitAndAngleAndStreamUnchanged(Handedness bats)
    {
        var pullSign = bats == Handedness.Left ? 1.0 : -1.0;
        var inPlay = 0;
        for (ulong seed = 1; seed <= 400; seed++)
        {
            var rngA = new Xoshiro256Random(seed);
            var rngB = new Xoshiro256Random(seed);
            var (oa, ba) = ContactModel.Resolve(Batter(bats, null), Plan(), Features, true, Coeff, rngA);
            var (ob, bb) = ContactModel.Resolve(Batter(bats, 7.5), Plan(), Features, true, Coeff, rngB);
            Assert.Equal(oa, ob);
            Assert.Equal(rngA.NextDouble(), rngB.NextDouble());   // 新しい乱数は引かない
            if (ba is null) { Assert.Null(bb); continue; }
            inPlay++;
            Assert.Equal(ba.ExitVelocityMps, bb!.ExitVelocityMps);
            Assert.Equal(ba.LaunchAngleDeg, bb.LaunchAngleDeg);
            Assert.Equal(ba.ContactQuality, bb.ContactQuality);
            Assert.Equal(pullSign * 7.5, bb.BearingDeg - ba.BearingDeg, 9);
        }
        Assert.True(inPlay > 50, $"フェアの打球が少なすぎる: {inPlay}");
    }

    [Theory]
    [InlineData(Handedness.Right)]
    [InlineData(Handedness.Left)]
    public void PullShare_RisesAndOppoShare_FallsWithTheTendency(Handedness bats)
    {
        // 主指標の向き（B10 Pull%↑・B12 Oppo%↓）を解決式の単位で確かめる。中堅の半幅 15°（MetricCatalog と同じ物差し）。
        var pullSign = bats == Handedness.Left ? 1.0 : -1.0;
        (double pull, double oppo) Shares(double? v)
        {
            int n = 0, pull = 0, oppo = 0;
            var rng = new Xoshiro256Random(2045);
            for (var i = 0; i < 6000; i++)
            {
                var (_, ball) = ContactModel.Resolve(Batter(bats, v), Plan(), Features, true, Coeff, rng);
                if (ball is null) continue;
                n++;
                var p = pullSign * ball.BearingDeg;
                if (p > 15.0) pull++;
                else if (p < -15.0) oppo++;
            }
            return ((double)pull / n, (double)oppo / n);
        }
        var low = Shares(-8.0);
        var mid = Shares(null);
        var high = Shares(8.0);
        Assert.True(low.pull < mid.pull && mid.pull < high.pull, $"Pull% が単調に上がらない: {low.pull:P1}/{mid.pull:P1}/{high.pull:P1}");
        Assert.True(low.oppo > mid.oppo && mid.oppo > high.oppo, $"Oppo% が単調に下がらない: {low.oppo:P1}/{mid.oppo:P1}/{high.oppo:P1}");
        Assert.True(high.pull - low.pull > 0.08, $"±8° で Pull% の差が小さすぎる: {low.pull:P1}→{high.pull:P1}");
    }
}
