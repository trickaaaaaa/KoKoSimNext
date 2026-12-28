using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Timeline.Playback;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>球速の差を見た目だけ広げる飛翔時間の変換（issue #3431）。issue の表の値と突き合わせる。</summary>
public sealed class PitchSpeedEmphasisTests
{
    private const double T0 = 0.488, Knee = 0.636;
    private static double Tv(double t) => PitchFlightPath.EmphasizedFlightSeconds(t, 2.0, T0, Knee);

    [Fact]
    public void ReferenceFlight_IsUnchanged() => Assert.Equal(T0, Tv(T0), 9);

    [Theory]
    [InlineData(0.636, 0.829)]   // 100km/h
    [InlineData(0.529, 0.573)]   // 120km/h
    [InlineData(0.453, 0.421)]   // 140km/h
    [InlineData(0.423, 0.367)]   // 150km/h
    [InlineData(0.70, 0.893)]    // 90km/h（表は 0.90＝実時間の丸め）
    [InlineData(0.79, 0.983)]    // 80km/h
    [InlineData(0.90, 1.093)]    // 70km/h
    public void MatchesIssueTable(double t, double expected) => Assert.Equal(expected, Tv(t), 3);

    [Fact]
    public void GapBetween120And140_Doubles() => Assert.Equal(0.152, Tv(0.529) - Tv(0.453), 2);

    [Fact]
    public void Order_IsPreserved_FasterIsAlwaysShorter()
    {
        var prev = double.MinValue;
        for (var t = 0.30; t <= 1.2; t += 0.005)
        {
            var v = Tv(t);
            Assert.True(v > prev);
            prev = v;
        }
    }

    [Fact]
    public void NoJumpAcrossKnee()
    {
        Assert.Equal(Tv(Knee - 1e-9), Tv(Knee + 1e-9), 6);
    }

    [Fact]
    public void NoFlight_IsNotConverted() => Assert.Equal(0.0, Tv(0.0));

    [Fact]
    public void PowerOne_IsIdentity() =>
        Assert.Equal(0.7, PitchFlightPath.EmphasizedFlightSeconds(0.7, 1.0, T0, Knee), 12);

    [Theory]
    [InlineData(0.367, 0.3)]
    [InlineData(0.529, 0.2)]
    [InlineData(0.9, -0.1)]
    public void ReplacedVerticalBreak_KeepsPositionAtSameProgress(double t, double ivb)
    {
        var release = new Vector3D(-0.4, 1.85, 16.74);
        var tv = Tv(t);
        var ivb2 = PitchFlightPath.VerticalBreakForDisplayedFlight(ivb, t, tv);
        for (var u = 0.0; u <= 1.0001; u += 0.1)
        {
            var a = PitchFlightPath.At(release, 0.1, 0.8, t, ivb, 0.05, u * t);
            var b = PitchFlightPath.At(release, 0.1, 0.8, tv, ivb2, 0.05, u * tv);
            Assert.Equal(a.X, b.X, 9);
            Assert.Equal(a.Y, b.Y, 9);
            Assert.Equal(a.Z, b.Z, 9);
        }
    }
}
