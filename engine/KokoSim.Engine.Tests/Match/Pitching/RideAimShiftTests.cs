using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Pitching;

/// <summary>
/// 伸びで狙いの高さを変える配球（issue #2179・2026-12-08 オーナー決定 案A）。球威の引数は試合に入る実効値（50が平均）。ストレートに決まった球だけ、
/// 伸びる投手×良い捕手は高めへ・伸びない投手は低めへ。バッテリーの配球力（リード＋投手センス）が50なら何もしない。
/// </summary>
public sealed class RideAimShiftTests
{
    private static readonly BattingCoefficients C = new();
    private static readonly StrikeZone Zone = new();

    [Fact]
    public void RidingPitcher_WithAGoodCatcher_AimsHigh_FlatPitcher_AimsLow()
    {
        Assert.True(PitchSelection.RideAimShiftM(80, 80, Zone, C) > 0.0);
        Assert.True(PitchSelection.RideAimShiftM(20, 80, Zone, C) < 0.0);
    }

    [Fact]
    public void AverageBattery_OrAverageStuff_ChangesNothing()
    {
        Assert.Equal(0.0, PitchSelection.RideAimShiftM(80, 50, Zone, C));
        Assert.Equal(0.0, PitchSelection.RideAimShiftM(50, 80, Zone, C));   // 実効値50＝平均の球威
        Assert.Equal(0.0, PitchSelection.RideAimShiftM(80, 80, Zone, C with { AimRideHeightShiftPerEffect = 0.0 }));
    }

    [Fact]
    public void ABetterCatcher_ShiftsFurther_AndTheShiftStopsAtFullLead()
    {
        Assert.True(PitchSelection.RideAimShiftM(80, 90, Zone, C) > PitchSelection.RideAimShiftM(80, 70, Zone, C));
        Assert.Equal(PitchSelection.RideAimShiftM(80, 100, Zone, C), PitchSelection.RideAimShiftM(80, 130, Zone, C));
    }

    [Fact]
    public void Size_IsAboutTheUpperEdge_ForStuff80AndLead80()
    {
        // 引数の球威は試合に入る実効値。表示80 は効きを通すと 69（ability_effect）。リード80 で約 0.13m（ゾーンの半分の高さ 0.275m の半分弱）。
        var display80 = C.AbilityEffect.Pitching(80);
        var shift = PitchSelection.RideAimShiftM(display80, 80, Zone, C);
        Assert.InRange(shift, 0.08, 0.20);
    }

    /// <summary>Select の中: 同じ乱数なら、ストレートの球だけ狙いの高さがずれ、変化球と球種の選び方は変わらない（乱数を増やさない）。</summary>
    [Fact]
    public void Select_ShiftsOnlyFastballs_WithoutTouchingTheRandomStream()
    {
        var pitcher = PitcherAttributes.LeagueAverage with
        {
            Repertoire = new[]
            {
                new PitchSlot { Type = PitchType.Fastball, Power = 80, Sharpness = 50 },
                new PitchSlot { Type = PitchType.Slider, Power = 50, Sharpness = 50 },
            },
        };
        var off = C with { AimRideHeightShiftPerEffect = 0.0 };
        var pitching = new PitchingCoefficients();
        var sawFastball = false;
        var sawBreaking = false;
        for (ulong seed = 1; seed <= 60; seed++)
        {
            var a = PitchSelection.Select(pitcher, Zone, C, pitching, new KokoSim.Engine.Core.Xoshiro256Random(seed), catcherLead: 80);
            var b = PitchSelection.Select(pitcher, Zone, off, pitching, new KokoSim.Engine.Core.Xoshiro256Random(seed), catcherLead: 80);
            Assert.Equal(b.Type, a.Type);
            Assert.Equal(b.AimX, a.AimX);
            if (a.Type == PitchType.Fastball)
            {
                sawFastball = true;
                Assert.Equal(b.AimY + PitchSelection.RideAimShiftM(80, 80, Zone, C), a.AimY, 9);
            }
            else
            {
                sawBreaking = true;
                Assert.Equal(b.AimY, a.AimY);
            }
        }
        Assert.True(sawFastball && sawBreaking);
    }
}
