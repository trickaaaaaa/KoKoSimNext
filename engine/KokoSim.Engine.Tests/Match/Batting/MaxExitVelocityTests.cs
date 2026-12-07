using KokoSim.Config;
using KokoSim.Engine.Match.Batting;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Batting;

/// <summary>
/// 満初速の折れ線（issue #2142）。境目より下は切片＋傾き×パワー・上は傾き＋上乗せで伸びる。
/// 上乗せ0は直線と恒等。YAML の2キーが読み込みで捨てられないことも固定する（入れ物の書き忘れは一致テストでは赤くならない）。
/// </summary>
public sealed class MaxExitVelocityTests
{
    private static readonly BattingCoefficients Hinge = new()
    {
        ExitVeloInterceptKmh = 143.5, ExitVeloPerPower = 0.5,
        ExitVeloPowerBonusThreshold = 60.0, ExitVeloPowerBonusPerPower = 1.0,
    };

    [Theory]
    [InlineData(44.0, 165.5)]   // 自校の中央（物理パワー）: 143.5＋22
    [InlineData(60.0, 173.5)]   // 境目ちょうど＝上乗せなし
    [InlineData(69.0, 187.0)]   // 表示80: 143.5＋34.5＋9
    [InlineData(78.0, 200.5)]   // 表示99: 143.5＋39＋18
    public void BelowTheThreshold_OnlyTheSlope_AboveIt_TheBonusToo(double power, double expectedKmh)
        => Assert.Equal(expectedKmh, ContactModel.MaxExitVelocityKmh(power, Hinge), 9);

    [Fact]
    public void ZeroBonus_IsTheStraightLine()
    {
        var line = Hinge with { ExitVeloPowerBonusPerPower = 0.0 };
        foreach (var p in new[] { 30.0, 60.0, 78.0 })
            Assert.Equal(143.5 + 0.5 * p, ContactModel.MaxExitVelocityKmh(p, line), 9);
    }

    [Fact]
    public void TheHingeIsContinuous()
        => Assert.Equal(ContactModel.MaxExitVelocityKmh(60.0, Hinge), ContactModel.MaxExitVelocityKmh(60.0 + 1e-9, Hinge), 6);

    [Fact]
    public void YamlKeys_AreReadIntoTheCoefficients()
    {
        var bundle = CoefficientsLoader.Parse("""
            version: 1
            batting:
              exit_velo_power_bonus_threshold: 57.0
              exit_velo_power_bonus_per_power: 0.75
            """);
        Assert.Equal(57.0, bundle.Batting.ExitVeloPowerBonusThreshold);
        Assert.Equal(0.75, bundle.Batting.ExitVeloPowerBonusPerPower);
    }
}
