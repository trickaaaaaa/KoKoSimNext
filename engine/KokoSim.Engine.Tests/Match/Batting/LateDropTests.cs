using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Batting;

/// <summary>
/// 手元で落ちる球（issue #3255・<see cref="PitchDeception.LateDropM"/>）: ストレートに近い速さのまま、横に逃げずに縦に大きく沈む球ほど
/// 空振りが増え、当たっても打球が弱い。球種の名前は読まず、ストレートからの外れと飛翔時間の差だけで決まる（不変条件#1）。
/// </summary>
public sealed class LateDropTests
{
    private static readonly Aerodynamics Aero = new();
    private static readonly MoundGeometry Mound = new();
    private static readonly PitchingCoefficients Pitching = new();
    private static readonly BattingCoefficients Batting = new();

    /// <summary>能力50・最速 <paramref name="topKmh"/> の投手が投げた球種の特徴量（判定と同じ表引き・<see cref="PitchDeceptionTests"/> と同じ作り）。</summary>
    private static PitchTrajectoryFeatures Features(PitchType type, double topKmh = 140.0, int sharpness = 50)
    {
        var f = TrajectoryFeatureTable.LookupFeatures(
            Aero, Mound, PitchSpinModel.SpinFor(Pitching, 145.0, type, sharpness, 50), topKmh * Pitching.AxisFor(type).SpeedRatio);
        if (type == PitchType.Fastball) return f;
        var fb = TrajectoryFeatureTable.LookupFeatures(Aero, Mound, PitchSpinModel.FastballSpin(Pitching, 145.0, 50), topKmh);
        return f with { Fastball = new FastballReference(fb.InducedVerticalBreakM, fb.InducedHorizontalBreakM, fb.FlightTimeSeconds) };
    }

    /// <summary>既知の値との突き合わせ: 縦の外れ（誘発の差＋重力落下の差）− 横の重み×|横の外れ| − 閾 に、飛翔時間の差による割引を掛ける。</summary>
    [Fact]
    public void KnownValue()
    {
        var f = new PitchTrajectoryFeatures(0.10, 0.05, 0.50, new FastballReference(0.45, 0.0, 0.46));
        // 縦の外れ = (0.10−0.45) − 9.81/2×(0.50²−0.46²) = −0.35 − 0.188352 = −0.538352
        // 落ち = 0.538352 − 1.0×0.05 − 0.30 = 0.188352、割引 = 1 − 0.04/0.08 = 0.5
        var c = new BattingCoefficients { LateDropThresholdM = 0.30, LateDropFlightTimeWindowS = 0.08, LateDropHorizontalWeight = 1.0 };
        Assert.Equal(0.094176, PitchDeception.LateDropM(f, c), 9);
        // 横の重み1.5: 落ち = 0.538352 − 0.075 − 0.30 = 0.163352 → ×0.5
        Assert.Equal(0.081676, PitchDeception.LateDropM(f, c with { LateDropHorizontalWeight = 1.5 }), 9);

        var w = c with { LateDropWhiffPerM = 7.0, LateDropRefM = 0.009, LateDropQualityPerM = -1.0 };
        Assert.Equal(7.0 * (0.094176 - 0.009), PitchDeception.LateDropWhiffLogit(f, w), 9);
        Assert.Equal(-1.0 * 0.094176, PitchDeception.LateDropQualityShift(f, w), 9);
        // 落ちない球の打球の質は変えない（基準を引かない）
        Assert.Equal(0.0, PitchDeception.LateDropQualityShift(f with { InducedVerticalBreakM = 0.45 }, w));
    }

    [Fact]
    public void ZeroForTheFastball_SlowPitches_SidewaysPitches_AndZeroCoefficients()
    {
        var fbRef = new FastballReference(0.45, 0.0, 0.46);
        // ストレート自身
        Assert.Equal(0.0, PitchDeception.LateDropM(Features(PitchType.Fastball), Batting));
        // 速さの窓の外（飛翔時間の差 ≥ 窓）＝見分けがつく
        Assert.Equal(0.0, PitchDeception.LateDropM(new PitchTrajectoryFeatures(-0.30, 0.0, 0.46 + Batting.LateDropFlightTimeWindowS, fbRef), Batting));
        // 横の外れが縦と同じ大きさ＝横に逃げる球は数えない
        Assert.Equal(0.0, PitchDeception.LateDropM(new PitchTrajectoryFeatures(-0.20, 0.65, 0.46, fbRef), Batting));
        // 係数0は0ちょうど（基準も引かない）
        var off = Batting with { LateDropWhiffPerM = 0.0, LateDropQualityPerM = 0.0 };
        Assert.Equal(0.0, PitchDeception.LateDropWhiffLogit(Features(PitchType.Fork), off));
        Assert.Equal(0.0, PitchDeception.LateDropQualityShift(Features(PitchType.Fork), off));
    }

    /// <summary>フォークが一番「手元で落ちる」。遅いカーブ・チェンジアップや、横に曲がる球はほとんど0。</summary>
    [Theory]
    [InlineData(120.0)]
    [InlineData(132.0)]
    [InlineData(145.0)]
    public void ForkDropsLateTheMost(double topKmh)
    {
        var fork = PitchDeception.LateDropM(Features(PitchType.Fork, topKmh), Batting);
        Assert.True(fork > 0.05, $"フォークの手元の落ち {fork:F3}m");
        foreach (var t in new[] { PitchType.TwoSeam, PitchType.Cutter, PitchType.Slider, PitchType.Curve, PitchType.Changeup, PitchType.Shuuto, PitchType.Sinker })
        {
            var other = PitchDeception.LateDropM(Features(t, topKmh), Batting);
            Assert.True(other < fork / 3.0, $"{t} {other:F3}m / フォーク {fork:F3}m");
        }
        Assert.Equal(0.0, PitchDeception.LateDropM(Features(PitchType.Curve, topKmh), Batting));
    }

    /// <summary>キレを上げるとフォークの手元の落ちが増える＝空振りが増え、打球が弱くなる。</summary>
    [Fact]
    public void ForkSharpness_IncreasesTheLateDrop()
    {
        var prev = double.NegativeInfinity;
        for (var sharpness = 40; sharpness <= 99; sharpness += 6)
        {
            var d = PitchDeception.LateDropM(Features(PitchType.Fork, sharpness: sharpness), Batting);
            Assert.True(d > prev, $"キレ{sharpness}: {d:F4} ≤ 前 {prev:F4}");
            prev = d;
        }
        Assert.True(PitchDeception.LateDropWhiffLogit(Features(PitchType.Fork, sharpness: 80), Batting)
                    > PitchDeception.LateDropWhiffLogit(Features(PitchType.Fork, sharpness: 20), Batting));
    }

    /// <summary>抜けたフォーク（issue #2445）は手元の落ちの大半を失う＝決め球でも失敗すると甘い球のまま。</summary>
    [Fact]
    public void HangingFork_LosesMostOfTheLateDrop()
    {
        var fork = Features(PitchType.Fork);
        var hung = HangingBreak.Apply(fork, 0.4);
        Assert.True(PitchDeception.LateDropM(hung, Batting) < 0.3 * PitchDeception.LateDropM(fork, Batting),
            $"抜けた {PitchDeception.LateDropM(hung, Batting):F3}m / ふつう {PitchDeception.LateDropM(fork, Batting):F3}m");
        // 抜けたフォークの上乗せは、リーグの平均（基準）に近い＝ほとんど得をしない
        Assert.True(PitchDeception.LateDropWhiffLogit(hung, Batting) < 0.25);
        Assert.True(PitchDeception.LateDropQualityShift(hung, Batting) > -0.04);
    }

    /// <summary>空振りの確率と打球の質に、この項がそのまま入る（ContactModel の配線）。</summary>
    [Fact]
    public void WhiffProbabilityAndContactQuality_ReadTheLateDrop()
    {
        var fork = Features(PitchType.Fork);
        var off = Batting with { LateDropWhiffPerM = 0.0, LateDropQualityPerM = 0.0 };
        var plan = new PitchPlan { Type = PitchType.Fork, AimX = 0, AimY = 0.8, VelocityKmh = 129, Stuff = 0 };
        var avg = BatterAttributes.LeagueAverage;
        Assert.True(ContactModel.WhiffProbability(avg, plan, fork, true, Batting)
                    > ContactModel.WhiffProbability(avg, plan, fork, true, off));
        Assert.Equal(PitchDeception.LateDropQualityShift(fork, Batting),
            ContactModel.PitcherContactQualityBias(plan, fork, Batting) - ContactModel.PitcherContactQualityBias(plan, fork, off), 12);
    }
}
