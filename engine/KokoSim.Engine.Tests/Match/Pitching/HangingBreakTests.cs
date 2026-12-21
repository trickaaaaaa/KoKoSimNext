using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Pitching;

/// <summary>
/// 抜けた変化球（issue #2445・<see cref="HangingBreak"/>）。狙いより上に外れた変化球は直球との変化量の差を縮める。
/// 上へ10cmから効き始め、25cmで最大＝差が4割残る（2026-12-21 オーナー決定）。
/// </summary>
public sealed class HangingBreakTests
{
    private static readonly Aerodynamics Aero = new();
    private static readonly MoundGeometry Mound = new();
    private static readonly PitchingCoefficients Pitching = new();
    private static readonly BattingCoefficients Batting = new();

    private static PitchTrajectoryFeatures Features(PitchType type)
    {
        var f = TrajectoryFeatureTable.LookupFeatures(
            Aero, Mound, PitchSpinModel.SpinFor(Pitching, 145.0, type, 50, 50), 140.0 * Pitching.AxisFor(type).SpeedRatio);
        if (type == PitchType.Fastball) return f;
        var fb = TrajectoryFeatureTable.LookupFeatures(Aero, Mound, PitchSpinModel.FastballSpin(Pitching, 145.0, 50), 140.0);
        return f with { Fastball = new FastballReference(fb.InducedVerticalBreakM, fb.InducedHorizontalBreakM, fb.FlightTimeSeconds) };
    }

    [Theory]
    [InlineData(-0.30, 1.0)]   // 下へ外れた
    [InlineData(0.0, 1.0)]     // 狙いどおり
    [InlineData(0.10, 1.0)]    // 効き始めちょうど＝まだ抜けない
    [InlineData(0.175, 0.70)]  // 10〜25cm の真ん中＝差が7割
    [InlineData(0.25, 0.40)]   // 最大
    [InlineData(0.60, 0.40)]   // 最大より上でも4割で止まる
    public void Keep_FollowsOwnerDecision(double upwardMissM, double expected)
    {
        const double aimY = 0.60;
        Assert.Equal(expected, HangingBreak.Keep(aimY, aimY + upwardMissM, Pitching), 9);
    }

    [Theory]
    [InlineData(PitchType.Slider)]
    [InlineData(PitchType.Curve)]
    [InlineData(PitchType.Fork)]
    [InlineData(PitchType.Changeup)]
    [InlineData(PitchType.Sinker)]
    public void Apply_ShrinksTheGapToTheFastball(PitchType type)
    {
        var f = Features(type);
        var fb = f.Fastball!.Value;
        var hung = HangingBreak.Apply(f, 0.4);

        Assert.Equal(0.4 * (f.InducedVerticalBreakM - fb.InducedVerticalBreakM), hung.InducedVerticalBreakM - fb.InducedVerticalBreakM, 12);
        Assert.Equal(0.4 * (f.InducedHorizontalBreakM - fb.InducedHorizontalBreakM), hung.InducedHorizontalBreakM - fb.InducedHorizontalBreakM, 12);
        Assert.Equal(f.FlightTimeSeconds, hung.FlightTimeSeconds);
        Assert.Equal(f.Fastball, hung.Fastball);
        // 直球との外れが小さくなる＝打者には見分けやすい球（外れには球速差による落下の差も入るので、ちょうど4割にはならない）
        Assert.True(PitchDeception.RelativeMagnitudeM(hung) < PitchDeception.RelativeMagnitudeM(f));
    }

    /// <summary>フォークは回転が少ない球＝回転を弱めるともっと落ちる。差を縮めるので、抜けたフォークは浮く（直球に近づく）。</summary>
    [Fact]
    public void HungFork_FloatsTowardTheFastball()
    {
        var f = Features(PitchType.Fork);
        Assert.True(f.InducedVerticalBreakM < f.Fastball!.Value.InducedVerticalBreakM);
        var hung = HangingBreak.Apply(f, 0.4);
        Assert.True(hung.InducedVerticalBreakM > f.InducedVerticalBreakM);
    }

    [Fact]
    public void FastballAndKeepOne_AreUntouched()
    {
        var fb = Features(PitchType.Fastball);
        Assert.Equal(fb, HangingBreak.Apply(fb, 0.4));   // 直球の基準を持たない＝ストレートは抜けの対象外
        var sl = Features(PitchType.Slider);
        Assert.Equal(sl, HangingBreak.Apply(sl, 1.0));
    }

    [Fact]
    public void HungSlider_IsWhiffedLess()
    {
        var f = Features(PitchType.Slider);
        var hung = HangingBreak.Apply(f, 0.4);
        Assert.True(PitchDeception.BreakM(hung, Batting) < PitchDeception.BreakM(f, Batting));
    }
}
