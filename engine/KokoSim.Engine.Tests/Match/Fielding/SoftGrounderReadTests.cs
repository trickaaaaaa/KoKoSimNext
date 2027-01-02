using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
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
    /// 弱めのゴロ（初速110km/h・打球角4°）の方向を1°ずつ振ると、平均の内野手の間で、外野へ抜ける方向が遅れのぶんだけ増える。
    /// 実測 2027-01-02（89方向のうち）: 遅れなし5・上限0.2秒 9・上限0.4秒（オーナー決定でここへ戻した）14。0.2秒へ弱めると赤くなる。
    /// </summary>
    [Fact]
    public void SoftGrounderInTheHole_GetsThroughMoreOftenWithTheReadDelay()
    {
        var field = new FieldGeometry();
        var fielders = field.StandardAlignment();
        int ThroughCount(FieldingCoefficients c) => Enumerable.Range(-44, 89).Count(b => FieldingResolver.ResolveDetailed(
            new BattedBall { ExitVelocityMps = 110.0 / 3.6, LaunchAngleDeg = 4.0, BearingDeg = b },
            field, new Aerodynamics(), BatterAttributes.LeagueAverage, fielders, c, new Xoshiro256Random(7)).ThroughInfield);

        var now = new FieldingCoefficients();
        var off = ThroughCount(now with { SoftGrounderReadMaxSeconds = 0.0 });
        var on = ThroughCount(now);
        Assert.True(on >= off + 6, $"遅れで抜ける方向が増えていない（遅れなし {off}・いま {on}）");
    }

    /// <summary>
    /// 投手には遅れを掛けない（2027-01-02）。掛けると、正面の弱いゴロが動かずに捕れるのに「間に合わない」扱いでセンターへ抜けていた。
    /// </summary>
    [Fact]
    public void ComebackerIsFieldedByThePitcher_AndHeHasNoReadDelay()
    {
        var c = new FieldingCoefficients();
        var fielders = new FieldGeometry().StandardAlignment();
        var pitcher = fielders.Single(f => f.Position == FieldPosition.Pitcher);
        var shortstop = fielders.Single(f => f.Position == FieldPosition.Shortstop);
        Assert.Equal(0.0, FieldingResolver.ReadSecondsFor(pitcher, 0.4));
        Assert.Equal(0.4, FieldingResolver.ReadSecondsFor(shortstop, 0.4));

        var comebacker = Grounder(c, 26.0, 0.0);
        Assert.True(FieldingResolver.SoftGrounderReadSeconds(comebacker, c) > 0.1, "遅れの出る速さのゴロになっていない");
        Assert.True(FieldingResolver.InfielderCanCutOff(new[] { pitcher }, comebacker, c), "正面の弱いゴロを投手が捕れない");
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
