using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Batting;

/// <summary>
/// 左右対応（隠し能力・issue #2050・設計書25 §4.7）: 投手の投げ手が打者の打席側（スイッチは解決済みの側）と同じ球だけ、値をそのまま
/// コンタクトの質（品質）に足す。打球の強さだけに効き、空振りには効かせない。反対側の投手・平均の打者（持っていない＝0）は恒等。乱数は引かない。
/// </summary>
public sealed class SameSidePitcherTests
{
    private static readonly BattingCoefficients Coeff = new();
    private static readonly PitchTrajectoryFeatures Features = new(0.3, 0.0, 0.45);

    private static PitchPlan Plan() => new()
    {
        Type = PitchType.Fastball,
        AimX = 0.0,
        AimY = 0.75,
        VelocityKmh = 135.0,
        Stuff = 0.0,
    };

    private static BatterAttributes Batter(Handedness bats, double value)
        => BatterAttributes.LeagueAverage with
        {
            Bats = bats,
            Hidden = HiddenTraits.Empty.With(HiddenTraitCatalog.BatterSameSidePitcher.Id, value),
        };

    [Fact]
    public void Catalog_Row_IsPhysicalQuality_OnTheBatter_WithItsOwnStream()
    {
        var d = HiddenTraitCatalog.BatterSameSidePitcher;
        Assert.Equal("batter_same_side_pitcher", d.Id);
        Assert.Equal(HiddenTraitRole.Batter, d.Role);
        Assert.Equal(HiddenTraitKind.Physical, d.Kind);
        Assert.Equal(AbilityEntry.None, d.Entry);
        Assert.Equal(0.0, d.Neutral);
        Assert.Equal(0x2050UL, d.StreamSalt);
        Assert.Null(d.Growth);       // 生まれつき（伸びない）
        Assert.Null(d.Experience);
        Assert.Contains(d, HiddenTraitCatalog.All);
        // σ はコースの得意（#2049）の半分・打ち切りは2σ（2026-12-10 オーナー決定）
        var c = KokoSim.Engine.Season.RosterCoefficients.Default;
        Assert.Equal(0.015, d.Sigma(c), 9);
        Assert.Equal(c.BatterZoneSideSigma / 2, d.Sigma(c), 9);
        Assert.Equal(0.03, c.BatterSameSidePitcherClip, 9);
    }

    [Theory]
    [InlineData(Handedness.Right, Handedness.Right, true)]
    [InlineData(Handedness.Left, Handedness.Left, true)]
    [InlineData(Handedness.Right, Handedness.Left, false)]
    [InlineData(Handedness.Left, Handedness.Right, false)]
    [InlineData(Handedness.Switch, Handedness.Right, false)]   // スイッチは投手の逆の打席＝常に反対側
    [InlineData(Handedness.Switch, Handedness.Left, false)]
    public void IsSameSide_ComparesTheResolvedBatterSide(Handedness bats, Handedness throws, bool expected)
        => Assert.Equal(expected, SameSidePitcher.IsSameSide(bats, throws));

    [Fact]
    public void QualityShift_IsTheValueOnlyAgainstASameSidePitcher()
    {
        Assert.Equal(0.02, SameSidePitcher.QualityShift(Batter(Handedness.Right, 0.02), Handedness.Right), 9);
        Assert.Equal(-0.02, SameSidePitcher.QualityShift(Batter(Handedness.Left, -0.02), Handedness.Left), 9);
        Assert.Equal(0.0, SameSidePitcher.QualityShift(Batter(Handedness.Right, 0.02), Handedness.Left));
        Assert.Equal(0.0, SameSidePitcher.QualityShift(Batter(Handedness.Left, 0.02), Handedness.Right));
        Assert.Equal(0.0, SameSidePitcher.QualityShift(Batter(Handedness.Switch, 0.02), Handedness.Right));
        // 持っていない打者は0
        Assert.Equal(0.0, SameSidePitcher.QualityShift(BatterAttributes.LeagueAverage, Handedness.Right));
    }

    [Fact]
    public void Resolve_AddsTheShiftToTheQuality_AndNeverTouchesTheWhiff()
    {
        // 同じ乱数列で、品質がちょうど加算分だけ動く（打ち切りに当たらない範囲）。空振り・ファウルの判定は同じ。
        var batter = BatterAttributes.LeagueAverage;
        int compared = 0;
        for (ulong seed = 1; seed <= 200; seed++)
        {
            var (o0, b0) = ContactModel.Resolve(batter, Plan(), Features, true, Coeff, new Xoshiro256Random(seed));
            var (o1, b1) = ContactModel.Resolve(batter, Plan(), Features, true, Coeff, new Xoshiro256Random(seed), sameSideQualityShift: 0.015);
            Assert.Equal(o0, o1);
            if (b0 is null) { Assert.Null(b1); continue; }
            var q0 = b0.ContactQuality!.Value;
            if (q0 + 0.015 > Coeff.QualityMax || q0 < 0.06) continue;
            Assert.Equal(q0 + 0.015, b1!.ContactQuality!.Value, 9);
            compared++;
        }
        Assert.True(compared > 20, $"比べた打球が少ない（{compared}）");
    }

    [Fact]
    public void Resolve_WithZeroShift_IsBitIdentical()
    {
        for (ulong seed = 1; seed <= 50; seed++)
        {
            var (o0, b0) = ContactModel.Resolve(BatterAttributes.LeagueAverage, Plan(), Features, true, Coeff, new Xoshiro256Random(seed));
            var (o1, b1) = ContactModel.Resolve(BatterAttributes.LeagueAverage, Plan(), Features, true, Coeff, new Xoshiro256Random(seed), sameSideQualityShift: 0.0);
            Assert.Equal(o0, o1);
            Assert.Equal(b0, b1);
        }
    }
}
