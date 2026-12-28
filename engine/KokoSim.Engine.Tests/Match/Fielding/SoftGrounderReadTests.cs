using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Fielding;

/// <summary>
/// 弱いゴロ（当たり損ね）で内野手の一歩目が遅れる効果（issue #2453・案C・2026-12-21 オーナー決定「中くらい」）。
/// 遅れはゴロになった時点の水平速度で打球ごとに1つ決まり、中くらいの弱いゴロで最大、強いゴロと
/// 止まりかけのぼてぼてでは0。野手の間の良いコースなら、弱いゴロでも外野へ抜けるようになる。
/// </summary>
public sealed class SoftGrounderReadTests
{
    /// <summary>本塁の5m先でゴロになり、水平速度 <paramref name="speedMps"/> で方位 <paramref name="bearingDeg"/> へ転がる打球。</summary>
    private static BouncePath Grounder(FieldingCoefficients coeff, double speedMps, double bearingDeg)
    {
        var rad = bearingDeg * System.Math.PI / 180.0;
        var dirX = System.Math.Sin(rad);
        var dirZ = System.Math.Cos(rad);
        var landing = new Vector3D(5.0 * dirX, 0, 5.0 * dirZ);
        var landingVelocity = new Vector3D(speedMps * dirX, -3.0, speedMps * dirZ);
        return BouncePath.Compute(landing, landingVelocity, 0.20, coeff, IrregularBounce.None);
    }

    private static double ReadAt(FieldingCoefficients coeff, double speedMps)
        => FieldingResolver.SoftGrounderReadSeconds(Grounder(coeff, speedMps, -25.0), coeff);

    [Fact]
    public void ReadDelay_PeaksForMidSoftGrounders_AndIsZeroForHardAndDyingBalls()
    {
        var c = new FieldingCoefficients();
        // ゴロになった時点の速さは最初の弾みで少し落ちるので、境界から離れた速さで見る
        Assert.Equal(0.0, ReadAt(c, 40.0));                      // 強いゴロ: 遅れなし
        var mid = ReadAt(c, 22.0);                                // 中くらいの弱いゴロ
        Assert.InRange(mid, 0.6 * c.SoftGrounderReadMaxSeconds, c.SoftGrounderReadMaxSeconds);
        Assert.Equal(0.0, ReadAt(c, 8.0));                        // 止まりかけのぼてぼて: 遅れなし
        // しきい〜上限の間は単調に増える
        Assert.True(ReadAt(c, 30.0) <= ReadAt(c, 27.0));
        Assert.True(ReadAt(c, 27.0) <= ReadAt(c, 24.0));
    }

    [Fact]
    public void ReadDelay_Disabled_IsZeroEverywhere()
    {
        var off = new FieldingCoefficients { SoftGrounderReadMaxSeconds = 0.0 };
        foreach (var v in new[] { 8.0, 15.0, 22.0, 30.0, 40.0 })
            Assert.Equal(0.0, ReadAt(off, v));
    }

    /// <summary>
    /// 三遊間・二遊間へ転がる弱めのゴロ（ここで作るゴロは本塁の5m先で落ちて最初の弾みで約24m/sになる＝遅れ約0.1秒）の方向を1°ずつ振ると、
    /// 遅れありのときだけ外野へ抜ける方向がある。遅れなし（旧式）では、球が遅いぶん内野手がどこへでも追いつく。
    /// 遅れの上限を0.2秒に弱めた（2026-12-23 オーナー決定）ので、平均の内野手（50）では抜ける方向が無く、守備の弱い内野手（走力・守備30）で見る。
    /// </summary>
    [Fact]
    public void SoftGrounderInTheHole_GetsThroughOnlyWithTheReadDelay()
    {
        // 見るのは読みの遅れの効きだけ＝内野手の加速は遅れを決めたときの値（6.0）に固定する（issue #3434 で既定が 7.5 になり、
        // 加速だけでどこへでも追いつくようになった）。
        var withRead = new FieldingCoefficients { InfielderAccelMps2 = 6.0 };
        var noRead = withRead with { SoftGrounderReadMaxSeconds = 0.0 };
        var fielders = new FieldGeometry().StandardAlignment()
            .Select(f => f with { Attributes = f.Attributes with { Speed = 30, Fielding = 30 } }).ToList();

        int ThroughCount(FieldingCoefficients c) => Enumerable.Range(-44, 89)
            .Count(b => Grounder(c, 26.0, b) is var p
                        && p.TimeCrossingRange(c.InfieldDepthM, c.InfieldInterceptStepSeconds) is not null
                        && !FieldingResolver.InfielderCanCutOff(fielders, p, c));

        var before = ThroughCount(noRead);
        var after = ThroughCount(withRead);
        Assert.Equal(0, before);
        Assert.True(after > 0, $"遅れありで抜ける方向が無い（{after}）");
    }

    /// <summary>強いゴロ（遅れ0の速さ）は、遅れの有無で抜けるかが1つも変わらない。</summary>
    [Fact]
    public void HardGrounder_IsUnaffected()
    {
        var withRead = new FieldingCoefficients();
        var noRead = withRead with { SoftGrounderReadMaxSeconds = 0.0 };
        var fielders = new FieldGeometry().StandardAlignment();
        for (var b = -44; b <= 44; b++)
        {
            var p1 = Grounder(withRead, 36.0, b);
            var p0 = Grounder(noRead, 36.0, b);
            Assert.Equal(FieldingResolver.InfielderCanCutOff(fielders, p0, noRead),
                FieldingResolver.InfielderCanCutOff(fielders, p1, withRead));
        }
    }
}
