using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Batting;

/// <summary>
/// 投球の高さによる打球角度のずれ（issue #2091・2026-12-05 オーナー決定）。ゾーンの縁で ±5°・中心からの高さに比例・
/// ゾーンの外は縁の値で打ち切る・上下対称・角度だけ・新しい乱数を引かない、を固定する。
/// </summary>
public sealed class PitchHeightLaunchTests
{
    private static readonly StrikeZone Zone = new();

    private static PitchPlan Plan() => new()
    {
        Type = PitchType.Fastball, AimX = 0.0, AimY = 0.5, VelocityKmh = 140.0, Stuff = 0.0,
    };

    private static readonly PitchTrajectoryFeatures Features = new(0.2, 0.1, 0.45);

    /// <summary>空振り・ファウル・ポップフライを消した係数＝毎回フェアの打球が出る。</summary>
    private static readonly BattingCoefficients AlwaysInPlay = new() { WhiffIntercept = -30.0, FoulShare = 0.0, PopupShare = 0.0 };

    [Fact]
    public void Default_IsTheApprovedMediumSize()
    {
        Assert.Equal(5.0, new BattingCoefficients().LaunchAnglePerPitchHeightEdgeDeg);
        // 基準の高さはゾーンの中心（0.775m）＝狙いの中心と同じ。
        Assert.Equal(0.775, Zone.CenterY, 12);
    }

    [Theory]
    [InlineData(0.775, 0.0)]     // ゾーン中心＝0
    [InlineData(1.05, 5.0)]      // 上端＝＋縁の値
    [InlineData(0.50, -5.0)]     // 下端＝−縁の値
    [InlineData(0.9125, 2.5)]    // 中心と上端の中間＝半分
    [InlineData(0.6375, -2.5)]   // 中心と下端の中間＝半分（上下対称）
    [InlineData(1.40, 5.0)]      // ゾーンの外は縁の値で打ち切る
    [InlineData(0.10, -5.0)]
    public void Shift_IsProportionalToHeight_AndClippedAtTheEdge(double y, double expected)
    {
        Assert.Equal(expected, ContactModel.PitchHeightLaunchShiftDeg(y, Zone, new BattingCoefficients()), 9);
    }

    [Fact]
    public void ZeroCoefficient_TurnsItOff()
    {
        var off = new BattingCoefficients { LaunchAnglePerPitchHeightEdgeDeg = 0.0 };
        Assert.Equal(0.0, ContactModel.PitchHeightLaunchShiftDeg(1.2, Zone, off));
    }

    [Fact]
    public void ZeroShift_IsBitIdentical_ToTheDefaultCall()
    {
        // ゾーン中心の高さ（ずれ0）は呼び出し側の既定（引数なし）と1ビットも同じ。
        var coeff = new BattingCoefficients();
        for (ulong seed = 1; seed <= 300; seed++)
        {
            var a = ContactModel.Resolve(BatterAttributes.LeagueAverage, Plan(), Features, true, coeff, new Xoshiro256Random(seed));
            var b = ContactModel.Resolve(BatterAttributes.LeagueAverage, Plan(), Features, true, coeff, new Xoshiro256Random(seed),
                pitchHeightShiftDeg: ContactModel.PitchHeightLaunchShiftDeg(Zone.CenterY, Zone, coeff));
            Assert.Equal(a.Outcome, b.Outcome);
            Assert.Equal(a.Ball?.LaunchAngleDeg, b.Ball?.LaunchAngleDeg);
            Assert.Equal(a.Ball?.ExitVelocityMps, b.Ball?.ExitVelocityMps);
            Assert.Equal(a.Ball?.BearingDeg, b.Ball?.BearingDeg);
        }
    }

    [Theory]
    [InlineData(5.0)]
    [InlineData(-5.0)]
    [InlineData(2.0)]
    public void Shift_MovesTheLaunchAngleUp_ByExactlyItself_WithTheSameRandomStream(double deg)
    {
        // 高め（＋）ほど角度が上がる。同じ乱数で角度だけが値ぶんずれ、初速・打球の質は変わらない。
        for (ulong seed = 1; seed <= 200; seed++)
        {
            var (_, n) = ContactModel.Resolve(BatterAttributes.LeagueAverage, Plan(), Features, true, AlwaysInPlay, new Xoshiro256Random(seed));
            var (_, s) = ContactModel.Resolve(BatterAttributes.LeagueAverage, Plan(), Features, true, AlwaysInPlay, new Xoshiro256Random(seed),
                pitchHeightShiftDeg: deg);
            Assert.Equal(n!.LaunchAngleDeg + deg, s!.LaunchAngleDeg, 9);
            Assert.Equal(n.ExitVelocityMps, s.ExitVelocityMps);
            Assert.Equal(n.ContactQuality, s.ContactQuality);
        }
    }

    [Fact]
    public void AtBatSession_ReadsTheActualHeight_AndTracesIt()
    {
        // 試合の経路: 実際の着弾の高さから読む。最初に打球が出た球までは乱数も結果も同じ＝その球の角度がちょうどずれの分だけ動く。
        var on = new BattingCoefficients { PopupShare = 0.0 };
        var off = on with { LaunchAnglePerPitchHeightEdgeDeg = 0.0 };
        var compared = 0;
        var moved = 0;
        for (ulong seed = 1; seed <= 60; seed++)
        {
            var a = Run(off, seed);
            var b = Run(on, seed);
            foreach (var t in b)
            {
                if (!t.Mids.TryGet("pitch_height_launch_deg", out var traced)) continue;
                Assert.Equal(ContactModel.PitchHeightLaunchShiftDeg(t.ActualY, Zone, on), traced, 12);
            }
            var i = a.FindIndex(t => t.Mids.TryGet("contact_quality", out _));
            if (i < 0) continue;
            Assert.True(b.Count > i && b[i].Mids.TryGet("contact_quality", out _));
            Assert.Equal(a[i].ActualY, b[i].ActualY);
            var shift = ContactModel.PitchHeightLaunchShiftDeg(b[i].ActualY, Zone, on);
            Assert.Equal(a[i].LaunchAngleDeg!.Value + shift, b[i].LaunchAngleDeg!.Value, 9);
            compared++;
            if (System.Math.Abs(shift) > 0.5) moved++;
        }
        Assert.True(compared >= 10, $"打球が出た打席が少ない: {compared}");
        Assert.True(moved >= 5, $"高さでずれた打球が少ない: {moved}");

        System.Collections.Generic.List<KokoSim.Engine.Debugging.PitchTrace> Run(BattingCoefficients batting, ulong seed)
        {
            var ctx = new AtBatContext
            {
                Fielders = new FieldGeometry().StandardAlignment(), CaptureTrace = true, Batting = batting,
            };
            var session = AtBatSession.Begin(BatterAttributes.LeagueAverage, PitcherAttributes.LeagueAverage, ctx);
            var rng = new Xoshiro256Random(seed);
            while (!session.IsComplete) session.ThrowNextPitch(rng);
            return session.PitchTraces.ToList();
        }
    }
}
