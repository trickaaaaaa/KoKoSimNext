using System;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Pitching;

/// <summary>
/// 表示の最速が毎球の球速の絶対の天井（issue #2343・2026-12-13 オーナー決定 案A）。調子・当日の出来・全力投球の上乗せは
/// 天井を上げず、落ち幅を縮める（最速に近い球が出やすくなる）。下げる側（疲れ・不調・軽く投げる）は天井を下げる。
/// </summary>
public sealed class VelocityCeilingTests
{
    private static readonly PitchingCoefficients P = new();
    private static readonly FormCoefficients F = new();

    private static PitcherAttributes Pitcher(double max) => new() { MaxVelocityKmh = max, Control = 50 };

    [Fact]
    public void AllBoostsStacked_NeverExceedTheDisplayedMax()
    {
        // 絶好調（+2段）＋当たり日（当日の出来 1.0）＋全力投球。表示の最速 142km/h。
        var formed = FormModel.ApplyPitcher(Pitcher(142.0), Condition.Excellent, 1.0, F);
        Assert.True(formed.MaxVelocityKmh > 142.0, "調子で最速が上がる前提が崩れた");
        var (ceiling, dropMean) = PitchSelection.VelocityCeiling(formed, PitcherGear.Push, P);
        Assert.Equal(142.0, ceiling, 9);
        Assert.True(dropMean < P.VelocityDropMeanKmh);

        var rng = new Xoshiro256Random(7);
        var zone = new StrikeZone();
        var batting = new BattingCoefficients();
        var top = Enumerable.Range(0, 5000)
            .Select(_ => PitchSelection.Select(formed, zone, batting, P, rng, PitcherGear.Push))
            .Where(p => p.Type == PitchType.Fastball)
            .Max(p => p.VelocityKmh);
        Assert.True(top <= 142.0 + 1e-9, $"表示の最速 142 を超えた（{top:F2}）");
    }

    /// <summary>ストレートだけの投手の毎球の球速を、本体の PitchSelection.Select で n 球ぶん引く（抽選式を写さない・issue #2605）。</summary>
    private static (double Mean, double Sd, double AtCeiling) Sample(double max, double boost, int n = 200_000)
    {
        var p = Pitcher(max) with { MaxVelocityKmh = max + boost, NativeMaxVelocityKmh = max };
        var (ceiling, _) = PitchSelection.VelocityCeiling(p, PitcherGear.Normal, P);
        var rng = new Xoshiro256Random(11);
        var zone = new StrikeZone();
        var batting = new BattingCoefficients();
        double sum = 0, sum2 = 0;
        var exact = 0;
        for (var i = 0; i < n; i++)
        {
            var plan = PitchSelection.Select(p, zone, batting, P, rng, PitcherGear.Normal);
            Assert.Equal(PitchType.Fastball, plan.Type);
            var v = plan.VelocityKmh;
            sum += v;
            sum2 += v * v;
            if (v >= ceiling - 1e-9) exact++;
        }
        var mean = sum / n;
        return (mean, Math.Sqrt(sum2 / n - mean * mean), (double)exact / n);
    }

    // 案の表（issue #2371・最速142・各100万球）の数字。上乗せ 0／全力投球 2.0／絶好調＋当たり日＋全力投球 4.7。
    [Theory]
    [InlineData(0.0, 137.99, 1.78, 0.013)]
    [InlineData(2.0, 139.97, 1.21, 0.058)]
    [InlineData(4.7, 140.94, 0.80, 0.133)]
    public void StackedBoosts_DoNotPileUpAtTheMax(double boost, double mean, double sd, double atCeiling)
    {
        var s = Sample(142.0, boost);
        Assert.InRange(s.Mean, mean - 0.05, mean + 0.05);
        Assert.InRange(s.Sd, sd - 0.05, sd + 0.05);
        Assert.InRange(s.AtCeiling, atCeiling - 0.01, atCeiling + 0.01);
    }

    [Fact]
    public void Boost_FloorsTheDropMean_AndShrinksSigmaWithRoot()
    {
        var p = Pitcher(142.0) with { MaxVelocityKmh = 146.7, NativeMaxVelocityKmh = 142.0 };
        var (_, dropMean) = PitchSelection.VelocityCeiling(p, PitcherGear.Normal, P);
        Assert.Equal(P.VelocityDropMeanFloorKmh, dropMean, 9);
        Assert.Equal(P.VelocityDropSigmaKmh * Math.Sqrt(dropMean / P.VelocityDropMeanKmh), PitchSelection.VelocityDropSigma(dropMean, P), 9);
        Assert.Equal(P.VelocityDropSigmaKmh, PitchSelection.VelocityDropSigma(P.VelocityDropMeanKmh, P));
    }

    [Fact]
    public void FatigueThenForm_KeepsTheNativeMax_AsTheCeiling()
    {
        // 疲れで最速が下がっても（144・本来146）、調子の上乗せ（元の最速からの上乗せ）では天井は本来の最速のまま。
        var pitcher = new Player
        {
            Position = KokoSim.Engine.Match.Field.FieldPosition.Pitcher,
            Pitching = PitcherAttributes.LeagueAverage with { MaxVelocityKmh = 146.0, Control = 80, StaminaPitches = 123 },
        };
        var tired = PitchingFatigue.Effective(pitcher, 123, new FatigueCoefficients());
        Assert.True(tired.MaxVelocityKmh < 146.0);
        Assert.Equal(146.0, tired.BaseMaxVelocityKmh, 9);
        var formed = FormModel.ApplyPitcher(tired, Condition.Excellent, 1.0, F);
        Assert.Equal(146.0, formed.BaseMaxVelocityKmh, 9);
        var (ceiling, _) = PitchSelection.VelocityCeiling(formed, PitcherGear.Push, P);
        Assert.True(ceiling <= 146.0 + 1e-9, $"天井が本来の最速を超えた（{ceiling:F2}）");
    }

    [Fact]
    public void FatiguedAndPushing_NeverExceedsTheNativeMax()
    {
        // 疲れ（表示146→いま144）＋全力投球: 天井は本来の最速（146）を超えない。上乗せ（全力投球）は疲れで削れた分を埋めるだけ。
        var tired = Pitcher(144.0) with { NativeMaxVelocityKmh = 146.0 };
        var (ceiling, dropMean) = PitchSelection.VelocityCeiling(tired, PitcherGear.Push, P);
        Assert.Equal(Math.Min(146.0, 144.0 + P.GearPushVelocityBonusKmh), ceiling, 9);
        Assert.True(dropMean >= P.VelocityDropMeanFloorKmh);
    }

    [Fact]
    public void Boost_KeepsTheAverageAboutTheSame()
    {
        // 上乗せ U は落ち幅の平均を U 縮める＝平均球速は（0 で切れる分を除き）上乗せ前の作りと同じだけ上がる。
        var p = Pitcher(140.0) with { MaxVelocityKmh = 141.5, NativeMaxVelocityKmh = 140.0 }; // 調子で +1.5
        var (ceiling, dropMean) = PitchSelection.VelocityCeiling(p, PitcherGear.Normal, P);
        Assert.Equal(140.0, ceiling, 9);
        Assert.Equal(P.VelocityDropMeanKmh - 1.5, dropMean, 9);
        Assert.Equal(141.5 - P.VelocityDropMeanKmh, ceiling - dropMean, 9);
    }

    [Theory]
    [InlineData(PitcherGear.Normal)]
    [InlineData(PitcherGear.Coast)]
    public void LoweringSide_StillLowersTheCeiling(PitcherGear gear)
    {
        // 疲れ・不調で最速が下がった投手（表示 140・いま 137）は天井 137（軽く投げればさらに下）。落ち幅は既定のまま。
        var tired = Pitcher(137.0) with { NativeMaxVelocityKmh = 140.0 };
        var (ceiling, dropMean) = PitchSelection.VelocityCeiling(tired, gear, P);
        var expected = 137.0 - (gear == PitcherGear.Coast ? P.GearCoastVelocityPenaltyKmh : 0.0);
        Assert.Equal(expected, ceiling, 9);
        Assert.Equal(P.VelocityDropMeanKmh, dropMean, 9);
    }

    [Fact]
    public void NoBoost_IsUnchanged()
    {
        var (ceiling, dropMean) = PitchSelection.VelocityCeiling(Pitcher(135.0), PitcherGear.Normal, P);
        Assert.Equal(135.0, ceiling, 9);
        Assert.Equal(P.VelocityDropMeanKmh, dropMean, 9);
    }
}
