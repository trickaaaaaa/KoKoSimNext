using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Pitching;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Pitching;

/// <summary>
/// コントロール由来の投球散布（設計書02 §1.2 の σ = 30 − C×0.22 [cm]）の検証。
/// </summary>
public sealed class ControlScatterTests
{
    [Theory]
    [InlineData(50, 0.19)]   // 30 − 50×0.22 = 19cm
    [InlineData(100, 0.08)]  // 30 − 100×0.22 = 8cm
    [InlineData(0, 0.30)]    // 切片そのまま 30cm
    public void ControlSigma_MatchesDesignFormula(int control, double expectedMeters)
    {
        // 設計書02 の一次式そのもの（制球50未満の上乗せ＝issue #1589・50超の上乗せ＝issue #1988 を外した形）。
        var coeff = new PitchingCoefficients { ControlSigmaExtraBelowCmPerPoint = 0.0, ControlSigmaExtraAboveCmPerPoint = 0.0 };
        Assert.Equal(expectedMeters, coeff.ControlSigmaMeters(control), 6);
    }

    [Fact]
    public void ControlSigma_ExtraBelow_WidensOnlyBelow50()
    {
        // issue #1589: 制球50未満だけ σ に ＋extra×(50−C)。50以上は一次式のまま（好投手の四球の床を動かさない）。
        var plain = new PitchingCoefficients { ControlSigmaExtraBelowCmPerPoint = 0.0, ControlSigmaExtraAboveCmPerPoint = 0.0 };
        var extra = new PitchingCoefficients { ControlSigmaExtraBelowCmPerPoint = 0.3, ControlSigmaExtraAboveCmPerPoint = 0.0 };
        Assert.Equal(plain.ControlSigmaMeters(50), extra.ControlSigmaMeters(50), 9);
        Assert.Equal(plain.ControlSigmaMeters(80), extra.ControlSigmaMeters(80), 9);
        // C20: 30 − 20×0.22 + 0.3×30 = 25.6 + 9 = 34.6cm
        Assert.Equal(0.346, extra.ControlSigmaMeters(20), 6);
        // 50 を境に連続
        Assert.Equal(plain.ControlSigmaMeters(49) + 0.003, extra.ControlSigmaMeters(49), 9);
    }

    [Fact]
    public void ControlSigma_ExtraBelow_UsesNativeControl_NotTiredControl()
    {
        // issue #1589: 上乗せは本来の制球で決める。ばてて実効40になった本来60の投手には乗らず、本来40の投手には乗る。
        var c = new PitchingCoefficients { ControlSigmaExtraBelowCmPerPoint = 0.3, ControlSigmaExtraAboveCmPerPoint = 0.0 };
        var plain = new PitchingCoefficients { ControlSigmaExtraBelowCmPerPoint = 0.0, ControlSigmaExtraAboveCmPerPoint = 0.0 };
        Assert.Equal(plain.ControlSigmaMeters(40), c.ControlSigmaMeters(40, baseControl: 60), 9);
        Assert.Equal(plain.ControlSigmaMeters(40) + 0.03, c.ControlSigmaMeters(40, baseControl: 40), 9);
    }

    [Fact]
    public void ControlSigma_ExtraAbove_TightensOnlyAbove50()
    {
        // issue #1988: 制球50超だけ σ から −extra×(C−50)。50以下は一次式のまま（下の非対称項＝issue #1589とは独立）。
        var plain = new PitchingCoefficients { ControlSigmaExtraBelowCmPerPoint = 0.0, ControlSigmaExtraAboveCmPerPoint = 0.0 };
        var extra = new PitchingCoefficients { ControlSigmaExtraBelowCmPerPoint = 0.0, ControlSigmaExtraAboveCmPerPoint = 0.3 };
        Assert.Equal(plain.ControlSigmaMeters(50), extra.ControlSigmaMeters(50), 9);
        Assert.Equal(plain.ControlSigmaMeters(20), extra.ControlSigmaMeters(20), 9);
        // C80: 30 − 80×0.22 − 0.3×30 = 12.4 − 9 = 3.4cm
        Assert.Equal(0.034, extra.ControlSigmaMeters(80), 6);
        // 50 を境に連続
        Assert.Equal(plain.ControlSigmaMeters(51) - 0.003, extra.ControlSigmaMeters(51), 9);
    }

    [Fact]
    public void ControlSigma_ExtraAbove_UsesEffectiveControl_NotBaseControl()
    {
        // issue #1988: 上乗せは一次式と同じ実効制球で決める（issue #1589の下側上乗せは本来の制球で決める点と対照的）。
        // 本来80・ばてて実効40になった投手には乗らず（実効が50を割っている）、ばてていない実効80の投手には乗る。
        var c = new PitchingCoefficients { ControlSigmaExtraBelowCmPerPoint = 0.0, ControlSigmaExtraAboveCmPerPoint = 0.3 };
        var plain = new PitchingCoefficients { ControlSigmaExtraBelowCmPerPoint = 0.0, ControlSigmaExtraAboveCmPerPoint = 0.0 };
        Assert.Equal(plain.ControlSigmaMeters(40), c.ControlSigmaMeters(40, baseControl: 80), 9);
        Assert.Equal(plain.ControlSigmaMeters(80) - 0.09, c.ControlSigmaMeters(80, baseControl: 80), 9);
    }

    [Fact]
    public void ControlSigma_ClampsToMinimum()
    {
        var coeff = new PitchingCoefficients(); // min 2cm
        // C=140 なら式上は 30 − 30.8 < 0 → 下限 2cm に張り付く
        Assert.Equal(0.02, coeff.ControlSigmaMeters(140), 6);
    }

    [Fact]
    public void HigherControl_ProducesTighterScatter()
    {
        var coeff = new PitchingCoefficients();
        Assert.True(coeff.ControlSigmaMeters(90) < coeff.ControlSigmaMeters(40));
    }

    [Fact]
    public void Scatter_EmpiricalStdDevMatchesSigma()
    {
        var coeff = new PitchingCoefficients();
        var rng = new Xoshiro256Random(2024);
        const int control = 50; // σ = 0.19m
        var expectedSigma = coeff.ControlSigmaMeters(control);

        const int n = 200_000;
        double sumX = 0, sumSqX = 0, sumY = 0, sumSqY = 0;
        for (var i = 0; i < n; i++)
        {
            var loc = ControlScatter.Sample(0.0, 1.0, control, coeff, rng);
            var dx = loc.X - 0.0;
            var dy = loc.Y - 1.0;
            sumX += dx; sumSqX += dx * dx;
            sumY += dy; sumSqY += dy * dy;
        }

        var stdX = Math.Sqrt(sumSqX / n - Math.Pow(sumX / n, 2));
        var stdY = Math.Sqrt(sumSqY / n - Math.Pow(sumY / n, 2));

        Assert.InRange(stdX, expectedSigma * 0.97, expectedSigma * 1.03);
        Assert.InRange(stdY, expectedSigma * 0.97, expectedSigma * 1.03);
        // 平均は狙い位置に一致（偏りなし）
        Assert.InRange(sumX / n, -0.01, 0.01);
        Assert.InRange(sumY / n + 1.0 - 1.0, -0.01, 0.01);
    }

    [Fact]
    public void Scatter_SameSeedIsReproducible()
    {
        var coeff = new PitchingCoefficients();
        var a = new Xoshiro256Random(7);
        var b = new Xoshiro256Random(7);

        for (var i = 0; i < 100; i++)
        {
            var la = ControlScatter.Sample(0.1, 1.2, 60, coeff, a);
            var lb = ControlScatter.Sample(0.1, 1.2, 60, coeff, b);
            Assert.Equal(la.X, lb.X);
            Assert.Equal(la.Y, lb.Y);
        }
    }
}
