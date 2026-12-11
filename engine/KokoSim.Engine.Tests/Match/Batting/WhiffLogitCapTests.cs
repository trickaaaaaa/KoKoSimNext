using KokoSim.Engine.Match.Batting;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Batting;

/// <summary>空振りの対数オッズの上の頭打ち（issue #2273・案B2）。</summary>
public class WhiffLogitCapTests
{
    [Theory]
    [InlineData(-3.0)]
    [InlineData(-1.0)]
    [InlineData(-0.75)]
    public void BelowKnee_IsIdentity(double z)
        => Assert.Equal(z, ContactModel.SoftCapAbove(z, -0.75, 0.5));

    [Fact]
    public void AboveKnee_MatchesKnownValues()
    {
        // 膝 −0.75・幅 0.5: 超えた分 0.5 → −0.75 + 0.5×(1−e^−1) ≈ −0.43394
        Assert.Equal(-0.75 + 0.5 * (1.0 - System.Math.Exp(-1.0)), ContactModel.SoftCapAbove(-0.25, -0.75, 0.5), 12);
        // 上限 −0.25 を越えない
        Assert.True(ContactModel.SoftCapAbove(5.0, -0.75, 0.5) < -0.25);
        // 単調
        Assert.True(ContactModel.SoftCapAbove(0.0, -0.75, 0.5) < ContactModel.SoftCapAbove(0.5, -0.75, 0.5));
    }

    [Fact]
    public void ZeroWidth_IsIdentity()
        => Assert.Equal(1.0, ContactModel.SoftCapAbove(1.0, -0.75, 0.0));

    [Fact]
    public void Defaults_AreB2()
    {
        var c = new BattingCoefficients();
        Assert.Equal(-0.75, c.WhiffLogitCapKnee);
        Assert.Equal(0.5, c.WhiffLogitCapWidth);
    }
}
