using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Fielding;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Fielding;

/// <summary>
/// トンネルは正面寄りの打球だけ（issue #2285・オーナー決定 B3）。捕球エラーのうちトンネルになる割合は、
/// 正面（横ずれ0）で 13.5%、横ずれ 3m で 0 まで直線で下がる。
/// </summary>
public sealed class TunnelFrontalShareTests
{
    private static readonly FieldingCoefficients C = new();

    [Fact]
    public void Defaults_AreTheOwnerChoice()
    {
        Assert.Equal(0.135, C.TunnelShareProb);
        Assert.Equal(3.0, C.TunnelShareZeroLateralM);
    }

    [Theory]
    [InlineData(0.0, 0.135)]
    [InlineData(1.5, 0.0675)]
    [InlineData(-1.5, 0.0675)]
    [InlineData(3.0, 0.0)]
    [InlineData(6.0, 0.0)]
    public void Share_FallsLinearlyWithLateralOffset(double lateralM, double expected)
        => Assert.Equal(expected, FieldingResolver.TunnelShareAt(C, lateralM), 12);

    [Fact]
    public void ZeroWidth_IgnoresLateralOffset()
    {
        var flat = C with { TunnelShareZeroLateralM = 0.0 };
        Assert.Equal(0.135, FieldingResolver.TunnelShareAt(flat, 5.0), 12);
    }

    [Fact]
    public void LateralOffset_IsTheDistanceFromTheBallLine()
    {
        // 打球の線＝本塁→(0, 40)（センター方向）。遊撃手が (−3, 38) にいれば横ずれ 3m、線の上なら 0。
        Assert.Equal(3.0, FieldingResolver.LateralOffsetM(new Vector3D(-3, 0, 38), new Vector3D(0, 0, 40)), 9);
        Assert.Equal(0.0, FieldingResolver.LateralOffsetM(new Vector3D(0, 0, 30), new Vector3D(0, 0, 40)), 9);
        // 斜めの線（本塁→(30, 30)）から直角に √2 離れた点
        Assert.Equal(System.Math.Sqrt(2.0), FieldingResolver.LateralOffsetM(new Vector3D(21, 0, 23), new Vector3D(30, 0, 30)), 9);
    }
}
