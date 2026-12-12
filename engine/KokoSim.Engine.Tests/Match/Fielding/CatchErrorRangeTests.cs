using KokoSim.Engine.Match.Fielding;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Fielding;

/// <summary>
/// 内野ゴロの捕球エラーの難しさ（issue #2286・案1）。横へ大きく動いた打球ほど捕り損ねやすい。以前は横ずれによらず一定だった。
/// </summary>
public sealed class CatchErrorRangeTests
{
    private static readonly FieldingCoefficients C = new();

    [Fact]
    public void LateralFactor_GrowsWithLateralOffset()
    {
        var front = FieldingResolver.CatchErrorRangeFactor(C, lateralM: 0.0, ballSpeedMps: 26);
        var mid = FieldingResolver.CatchErrorRangeFactor(C, lateralM: C.CatchErrorLateralRefM, ballSpeedMps: 26);
        var far = FieldingResolver.CatchErrorRangeFactor(C, lateralM: 7.0, ballSpeedMps: 26);
        Assert.True(front < mid && mid < far, $"{front:F2} < {mid:F2} < {far:F2}");
        Assert.Equal(1.0, mid, 9);                       // 基準の横ずれで1倍
        Assert.Equal(1.0 - 0.15 * 2.9, front, 9);       // 既知の値（傾き0.15・基準2.9m）
        Assert.Equal(1.0 + 0.15 * (7.0 - 2.9), far, 9);
    }

    [Fact]
    public void Factor_IsClamped()
    {
        Assert.Equal(C.CatchErrorRangeFactorMax, FieldingResolver.CatchErrorRangeFactor(C, lateralM: 100, ballSpeedMps: 26), 9);
        var steep = C with { CatchErrorLateralSlope = 1.0 };
        Assert.Equal(C.CatchErrorRangeFactorMin, FieldingResolver.CatchErrorRangeFactor(steep, lateralM: 0, ballSpeedMps: 26), 9);
    }

    [Fact]
    public void BallSpeed_IsNotUsed_ByDefault()
    {
        // 案2（打球の速さ）は不採用＝既定の傾き0。速さを変えても倍率は変わらない。
        Assert.Equal(FieldingResolver.CatchErrorRangeFactor(C, 3.0, 15), FieldingResolver.CatchErrorRangeFactor(C, 3.0, 40), 9);
    }

    [Fact]
    public void ZeroSlopes_AreIdentity()
    {
        var off = C with { CatchErrorLateralSlope = 0.0, CatchErrorSpeedSlope = 0.0 };
        Assert.Equal(1.0, FieldingResolver.CatchErrorRangeFactor(off, 9.0, 40), 9);
    }
}
