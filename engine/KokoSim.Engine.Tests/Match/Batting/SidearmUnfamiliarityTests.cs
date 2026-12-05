using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Batting;

/// <summary>
/// 横手の見慣れなさ（設計書02 §2.2・issue #1974）。同じ側の打者×横手投手のときだけ常に乗る固定の不利
/// （対左投手経験・<see cref="LeftPitcherExperienceTests"/> と同じ形の係数）を検証する。
/// </summary>
public sealed class SidearmUnfamiliarityTests
{
    private static readonly BattingCoefficients C = new();
    private static readonly BatterAttributes Batter = new() { Contact = 50, Discipline = 50 };
    private static readonly PitchPlan Plan = new()
    {
        Type = PitchType.Fastball, AimX = 0, AimY = 0.6, VelocityKmh = 140, Stuff = 0.5, ControlLevel = 60,
    };
    private static PitchTrajectoryFeatures Feat(double breakM) => new(breakM, 0.0, 0.42);

    [Fact]
    public void Whiff_IncreasesWithUnfamiliarity_AndIsUnaffectedAtZero()
    {
        var zero = ContactModel.WhiffProbability(Batter, Plan, Feat(0.1), true, C, sidearmUnfamiliarity: 0.0);
        var baseline = ContactModel.WhiffProbability(Batter, Plan, Feat(0.1), true, C);   // 既定引数（0.0）
        var one = ContactModel.WhiffProbability(Batter, Plan, Feat(0.1), true, C, sidearmUnfamiliarity: 1.0);
        Assert.Equal(baseline, zero, 12);   // 既定引数を渡さない呼び出し＝0と1ビットも変わらない
        Assert.True(one > zero, $"横手の見慣れなさ1.0の空振り {one:F3} が0 {zero:F3} より増えていない");
    }

    [Fact]
    public void Chase_IncreasesWithUnfamiliarity_ButZoneSwingIsUnaffected()
    {
        var zero = BatterDecision.SwingProbability(false, 0.05, 0.1, Batter, C, sidearmUnfamiliarity: 0.0);
        var one = BatterDecision.SwingProbability(false, 0.05, 0.1, Batter, C, sidearmUnfamiliarity: 1.0);
        Assert.True(one > zero, $"横手の見慣れなさ1.0の追いかけ率 {one:F3} が0 {zero:F3} より増えていない");
        // ゾーン内のスイングは見慣れなさで変えない（対左経験・§2.3bの慣れと同じ扱い）。
        Assert.Equal(
            BatterDecision.SwingProbability(true, 0, 0.1, Batter, C, sidearmUnfamiliarity: 0.0),
            BatterDecision.SwingProbability(true, 0, 0.1, Batter, C, sidearmUnfamiliarity: 1.0), 12);
    }
}
