using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Batting;

/// <summary>
/// コースの得意（隠し能力・issue #2049・設計書25 §4.7）: 内外・高低の2軸で、到達位置の比（−1〜＋1）×値をコンタクトの質（品質）に足す。
/// 打球の強さだけに効き、空振りには効かせない。平均の打者（持っていない＝0）・真ん中の球は恒等。乱数は引かない。
/// </summary>
public sealed class ZonePreferenceTests
{
    private static readonly BattingCoefficients Coeff = new();
    private static readonly StrikeZone Zone = new();
    private static readonly PitchTrajectoryFeatures Features = new(0.3, 0.0, 0.45);

    private static PitchPlan Plan() => new()
    {
        Type = PitchType.Fastball,
        AimX = 0.0,
        AimY = 0.75,
        VelocityKmh = 135.0,
        Stuff = 0.0,
    };

    private static BatterAttributes Batter(Handedness bats, double side = 0.0, double height = 0.0)
        => BatterAttributes.LeagueAverage with
        {
            Bats = bats,
            Hidden = HiddenTraits.Empty.With(HiddenTraitCatalog.BatterZoneSide.Id, side)
                .With(HiddenTraitCatalog.BatterZoneHeight.Id, height),
        };

    [Fact]
    public void Catalog_Rows_ArePhysicalQuality_OnTheBatter_WithTheirOwnStreams()
    {
        foreach (var (d, id, salt) in new[]
                 {
                     (HiddenTraitCatalog.BatterZoneSide, "batter_zone_side", 0x20490UL),
                     (HiddenTraitCatalog.BatterZoneHeight, "batter_zone_height", 0x20491UL),
                 })
        {
            Assert.Equal(id, d.Id);
            Assert.Equal(HiddenTraitRole.Batter, d.Role);
            Assert.Equal(HiddenTraitKind.Physical, d.Kind);
            Assert.Equal(AbilityEntry.None, d.Entry);
            Assert.Equal(0.0, d.Neutral);
            Assert.Equal(salt, d.StreamSalt);
            Assert.Null(d.Growth);       // 生まれつき（伸びない）
            Assert.Null(d.Experience);
            Assert.Contains(d, HiddenTraitCatalog.All);
        }
    }

    [Theory]
    [InlineData(Handedness.Right, -0.216, 1.0)]   // 右打者の内角＝X 負側
    [InlineData(Handedness.Right, 0.216, -1.0)]
    [InlineData(Handedness.Left, 0.216, 1.0)]     // 左打者の内角＝X 正側
    [InlineData(Handedness.Left, -0.5, -1.0)]     // ゾーンの外は打ち切り
    [InlineData(Handedness.Right, 0.0, 0.0)]
    public void SideRatio_IsPlusOnTheInsideEdge(Handedness bats, double x, double expected)
        => Assert.Equal(expected, ZonePreference.SideRatio(x, Zone, bats), 9);

    [Theory]
    [InlineData(1.05, 1.0)]
    [InlineData(0.50, -1.0)]
    [InlineData(0.775, 0.0)]
    [InlineData(1.40, 1.0)]
    public void HeightRatio_IsPlusAtTheTop(double y, double expected)
        => Assert.Equal(expected, ZonePreference.HeightRatio(y, Zone), 9);

    [Fact]
    public void QualityShift_IsSideTimesRatioPlusHeightTimesRatio()
    {
        // 右打者・内角の縁（X −0.216）・上端（1.05）: 0.03×1 + (−0.02)×1
        Assert.Equal(0.01, ZonePreference.QualityShift(Batter(Handedness.Right, 0.03, -0.02), -0.216, 1.05, Zone), 9);
        // 同じ打者の外角低め: 0.03×(−1) + (−0.02)×(−1)
        Assert.Equal(-0.01, ZonePreference.QualityShift(Batter(Handedness.Right, 0.03, -0.02), 0.216, 0.50, Zone), 9);
        // 平均の打者・持っていない打者は0
        Assert.Equal(0.0, ZonePreference.QualityShift(Batter(Handedness.Right), -0.216, 1.05, Zone));
        Assert.Equal(0.0, ZonePreference.QualityShift(BatterAttributes.LeagueAverage, -0.216, 1.05, Zone));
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
            var (o1, b1) = ContactModel.Resolve(batter, Plan(), Features, true, Coeff, new Xoshiro256Random(seed), zoneQualityShift: 0.03);
            Assert.Equal(o0, o1);
            if (b0 is null) { Assert.Null(b1); continue; }
            var q0 = b0.ContactQuality!.Value;
            if (q0 + 0.03 > Coeff.QualityMax || q0 < 0.06) continue;
            Assert.Equal(q0 + 0.03, b1!.ContactQuality!.Value, 9);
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
            var (o1, b1) = ContactModel.Resolve(BatterAttributes.LeagueAverage, Plan(), Features, true, Coeff, new Xoshiro256Random(seed), zoneQualityShift: 0.0);
            Assert.Equal(o0, o1);
            Assert.Equal(b0, b1);
        }
    }
}
