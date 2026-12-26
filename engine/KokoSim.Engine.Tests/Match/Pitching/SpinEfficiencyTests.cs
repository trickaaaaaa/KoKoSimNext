using System;
using System.Linq;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Pitching;

/// <summary>
/// 回転効率（隠し能力・issue #2054）: 変化に使う回転数＝回転数×(1＋効率/100)。平均（0）で1ビットも変わらない・
/// ＋で曲がりが増え −で減る・記録する回転数（E2）は変わらない・判定の特徴量と観測の弾道（3D）が同じ回転から出る。
/// </summary>
public sealed class SpinEfficiencyTests
{
    private static readonly PitchingCoefficients Coeff = new();
    private static readonly HiddenTraitDefinition Def = HiddenTraitCatalog.SpinEfficiency;

    private static readonly PitchSlot[] Repertoire =
    {
        PitchSlot.FastballOf(55),
        new() { Type = PitchType.Slider, Power = 55, Sharpness = 55 },
        new() { Type = PitchType.Curve, Power = 55, Sharpness = 55 },
    };

    private static PitcherAttributes Pitcher(double? efficiencyPct)
    {
        var p = PitcherAttributes.LeagueAverage with { Repertoire = Repertoire };
        return efficiencyPct is { } e ? p with { Hidden = HiddenTraits.Empty.With(Def.Id, e) } : p;
    }

    /// <summary>同じシードの1球目（球種・球速は効率に依らない＝新しい乱数を引かない）。</summary>
    private static PitchRecord FirstPitch(double? efficiencyPct, ulong seed, bool captureTimeline = false)
    {
        var ctx = new AtBatContext { Fielders = new FieldGeometry().StandardAlignment(), CaptureTimeline = captureTimeline };
        var session = AtBatSession.Begin(BatterAttributes.LeagueAverage, Pitcher(efficiencyPct), ctx);
        session.ThrowNextPitch(new Xoshiro256Random(seed));
        return session.PitchLog[0];
    }

    private static double Magnitude(PitchRecord r) => Math.Sqrt(r.VerticalBreakM * r.VerticalBreakM + r.HorizontalBreakM * r.HorizontalBreakM);

    [Fact]
    public void Catalog_Row_IsAPhysicalPitcherTrait_InPercent_WithSigmaFromTheRoster()
    {
        Assert.Same(Def, HiddenTraitCatalog.Find("pitcher_spin_efficiency"));
        Assert.Equal(HiddenTraitRole.Pitcher, Def.Role);
        Assert.Equal(HiddenTraitKind.Physical, Def.Kind);
        Assert.Equal("%", Def.Unit);
        Assert.Equal(0x2054UL, Def.StreamSalt);
        Assert.Equal(new RosterCoefficients().PitcherSpinEfficiencySigmaPct, Def.Sigma(RosterCoefficients.Default));
        Assert.Equal(new RosterCoefficients().PitcherSpinEfficiencyClipPct, Def.Clip(RosterCoefficients.Default));
        Assert.Equal(0.0, Def.Neutral);
    }

    [Fact]
    public void MovementSpin_ScalesTheRpm_AndKeepsTheAxis_ZeroIsIdentity()
    {
        foreach (var type in new[] { PitchType.Fastball, PitchType.Slider, PitchType.Fork, PitchType.Curve })
        {
            var spin = PitchSpinModel.SpinFor(Coeff, 145.0, type, 60, 60);
            Assert.Equal(spin, PitchSpinModel.MovementSpin(spin, 0.0));
            var (rpm, tilt) = PitchSpinModel.ToRpmAndTilt(spin);
            foreach (var e in new[] { -10.0, -5.0, 5.0, 10.0 })
            {
                var (rpm2, tilt2) = PitchSpinModel.ToRpmAndTilt(PitchSpinModel.MovementSpin(spin, e));
                Assert.Equal(rpm * (1 + e / 100), rpm2, 6);
                Assert.Equal(tilt, tilt2, 9);
            }
        }
    }

    [Fact]
    public void Neutral_IsBitIdentical_ToAPitcherWithoutTheTrait()
    {
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var none = FirstPitch(null, seed);
            var zero = FirstPitch(0.0, seed);
            Assert.Equal(none.PitchType, zero.PitchType);
            Assert.Equal(none.VerticalBreakM, zero.VerticalBreakM);
            Assert.Equal(none.HorizontalBreakM, zero.HorizontalBreakM);
            Assert.Equal(none.Kind, zero.Kind);
        }
    }

    [Fact]
    public void HigherEfficiency_BreaksMore_ForFastballsAndBreakingBalls_AboutInProportion()
    {
        var seenTypes = new System.Collections.Generic.HashSet<PitchType>();
        for (ulong seed = 1; seed <= 60; seed++)
        {
            var low = FirstPitch(-10.0, seed);
            var mid = FirstPitch(0.0, seed);
            var high = FirstPitch(10.0, seed);
            Assert.Equal(mid.PitchType, high.PitchType);
            Assert.Equal(mid.VelocityKmh, high.VelocityKmh);   // 球速は変わらない
            seenTypes.Add(mid.PitchType);
            var m = Magnitude(mid);
            var up = Magnitude(high) / m;
            var down = Magnitude(low) / m;
            Assert.InRange(up, 1.05, 1.15);
            Assert.InRange(down, 0.85, 0.95);
        }
        Assert.Contains(PitchType.Fastball, seenTypes);
        Assert.True(seenTypes.Count >= 2, "変化球が1球も出ていない");
    }

    [Fact]
    public void ObservedTrajectory_UsesTheSameSpin_AsTheJudgement()
    {
        for (ulong seed = 1; seed <= 20; seed++)
        {
            foreach (var e in new[] { -10.0, 10.0 })
            {
                var r = FirstPitch(e, seed, captureTimeline: true);
                var t = r.Trajectory!;
                // 表（補間）と RK4 の差だけ。効率を片方にしか掛けなければ 10% ≒ 数cm ずれる。
                // 小数桁の丸め比較は境目（例 0.325m）を挟むと 0.2mm の差でも落ちるので、差の絶対値で見る（#1016・#3073）。
                Assert.InRange(Math.Abs(r.VerticalBreakM - t.InducedVerticalBreakM), 0.0, 0.005);
                Assert.InRange(Math.Abs(r.HorizontalBreakM - t.InducedHorizontalBreakM), 0.0, 0.005);
            }
        }
    }

    [Fact]
    public void RecordedSpinRate_DoesNotChange()
    {
        var ctx = new GameContext();
        Player P(int id, double? e) => new()
        {
            SourceId = id, Position = FieldPosition.Pitcher,
            Pitching = Pitcher(e),
        };
        Assert.Equal(Rpms(P(1, null)), Rpms(P(1, 10.0)));

        double[] Rpms(Player p)
        {
            var team = new Team { Name = "t", BattingOrder = new[] { p }, PitcherSlot = 0 };
            return PitchSpinLines.Of(team, true, ctx.Pitching, ctx.Batting.AbilityEffect).Select(l => l.Rpm).ToArray();
        }
    }

    [Fact]
    public void EffectivePitcher_KeepsTheTrait()
    {
        var p = new Player { Pitching = Pitcher(7.5) }.WithHidden(HiddenTraits.Empty.With(Def.Id, 7.5));
        Assert.Equal(7.5, new AbilityEffectCoefficients().Pitcher(p.Pitching).Hidden.Get(Def));
    }
}
