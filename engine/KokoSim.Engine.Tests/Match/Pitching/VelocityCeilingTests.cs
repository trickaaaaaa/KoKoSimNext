using System;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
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
