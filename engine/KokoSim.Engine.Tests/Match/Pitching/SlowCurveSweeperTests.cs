using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using KokoSim.Engine.Tests.Match.Game;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Pitching;

/// <summary>
/// スローカーブとスイーパー（issue #3256）。球の形（物理層）・グループ・慣れの強さ（スローカーブは混ぜると強く、続けると弱い）・
/// 配球の割合・新入生の出やすさを見張る。
/// </summary>
public sealed class SlowCurveSweeperTests
{
    private static readonly Aerodynamics Aero = new();
    private static readonly MoundGeometry Mound = new();
    private static readonly PitchingCoefficients Pitching = new();
    private static readonly BattingCoefficients Batting = new();
    private static readonly BatterAttributes Batter = new() { Contact = 50, Discipline = 50 };

    /// <summary>右投手・能力50・生の球速 127km/h（最速132の平均）の誘発変化 [縦m, 横m]（横は投げ腕の側が＋）と実球速。</summary>
    private static (double V, double H, double Kmh) Break(PitchType type)
    {
        var spin = PitchSpinModel.SpinFor(Pitching, 127.0, type, 50, 50);
        var kmh = 127.0 * Pitching.AxisFor(type).SpeedRatio;
        var sim = PitchSimulator.Simulate(new PitchSpec { SpeedKmh = kmh, SpinRadPerSec = spin }, Aero, Mound);
        return (sim.InducedVerticalBreakM, sim.InducedHorizontalBreakM, kmh);
    }

    [Fact]
    public void NewPitches_AreAtTheEndOfTheEnum()
    {
        // 途中に入れると番号で並べた表（分析の記録など）がずれる。末尾の2つ。
        var all = System.Enum.GetValues<PitchType>();
        Assert.Equal(11, all.Length);
        Assert.Equal(PitchType.SlowCurve, all[9]);
        Assert.Equal(PitchType.Sweeper, all[10]);
    }

    [Fact]
    public void Groups_SlowCurveIsVertical_SweeperIsHorizontal()
    {
        Assert.Equal(PitchGroup.Vertical, PitchSlot.GroupOf(PitchType.SlowCurve));
        Assert.Equal(PitchGroup.Horizontal, PitchSlot.GroupOf(PitchType.Sweeper));
        Assert.True(PitchSlot.IsBreaking(PitchType.SlowCurve));
        Assert.True(PitchSlot.IsBreaking(PitchType.Sweeper));
    }

    [Fact]
    public void Axis_HasOwnRows()
    {
        Assert.Equal(-150.0, Pitching.AxisFor(PitchType.SlowCurve).TiltDeg);
        Assert.Equal(0.70, Pitching.AxisFor(PitchType.SlowCurve).SpeedRatio);
        Assert.Equal(-88.0, Pitching.AxisFor(PitchType.Sweeper).TiltDeg);
        Assert.Equal(0.95, Pitching.AxisFor(PitchType.Sweeper).RpmScale);
    }

    /// <summary>
    /// 既知の値との突き合わせ（PitchSimulator・生の球速127km/h・2026-12-28 実測: スローカーブ 88.9km/h・縦−35.3/横−19.7cm、
    /// スイーパー 111.8km/h・縦+1.5/横−46.4cm）。試合の平均（issue #3256 の表: −31/−19・+4/−44）は毎球の球速のばらつきと表の補間を含むので少しずれる。
    /// </summary>
    [Fact]
    public void Shapes_MatchTheMeasuredValues()
    {
        var slow = Break(PitchType.SlowCurve);
        var sweep = Break(PitchType.Sweeper);
        Assert.InRange(slow.Kmh, 88.0, 90.0);
        Assert.InRange(slow.V * 100, -36.8, -33.8);
        Assert.InRange(slow.H * 100, -21.2, -18.2);
        Assert.InRange(sweep.Kmh, 111.0, 113.0);
        Assert.InRange(sweep.V * 100, 0.0, 3.0);
        Assert.InRange(sweep.H * 100, -47.9, -44.9);
    }

    [Fact]
    public void SlowCurve_IsSlowerAndDropsMoreThanTheCurve_SweeperBreaks14TimesTheSlider()
    {
        var curve = Break(PitchType.Curve);
        var slow = Break(PitchType.SlowCurve);
        Assert.True(slow.Kmh < curve.Kmh - 10.0, $"{slow.Kmh} vs {curve.Kmh}");
        Assert.True(slow.V < curve.V, $"{slow.V} vs {curve.V}");
        var slider = Break(PitchType.Slider);
        var sweeper = Break(PitchType.Sweeper);
        Assert.True(System.Math.Abs(sweeper.H) >= 1.4 * System.Math.Abs(slider.H), $"{sweeper.H} vs {slider.H}");
    }

    [Fact]
    public void SpeedSpread_DoesNotApplyToTheSlowCurve()
    {
        // 緩急の幅（隠し能力）はカーブとチェンジアップだけ。スローカーブを二重に遅くしない。
        Assert.False(SpeedSpread.AppliesTo(PitchType.SlowCurve));
        Assert.False(SpeedSpread.AppliesTo(PitchType.Sweeper));
        var pitcher = PitcherAttributes.LeagueAverage with
        {
            Hidden = HiddenTraits.Empty.With(HiddenTraitCatalog.SpeedSpread.Id, 90),
        };
        Assert.Null(SpeedSpread.RatioOverride(pitcher, PitchType.SlowCurve, Pitching, Batting.AbilityEffect));
        Assert.NotNull(SpeedSpread.RatioOverride(pitcher, PitchType.Curve, Pitching, Batting.AbilityEffect));
    }

    [Fact]
    public void HiddenPitchControl_HasRowsForBoth()
    {
        Assert.Equal("pitcher_pitch_control_slowcurve", HiddenTraitCatalog.PitchControlOf(PitchType.SlowCurve)!.Id);
        Assert.Equal("pitcher_pitch_control_sweeper", HiddenTraitCatalog.PitchControlOf(PitchType.Sweeper)!.Id);
        Assert.Equal(10, HiddenTraitCatalog.PitchControls.Count);
        Assert.Equal(HiddenTraitCatalog.PitchControls.Count, HiddenTraitCatalog.PitchControls.Select(d => d.StreamSalt).Distinct().Count());
    }

    // ── 慣れ（スローカーブは続けると弱い） ──

    private static PitchPlan PlanOf(PitchType type) => new()
    {
        Type = type, AimX = 0, AimY = 0.6, VelocityKmh = 100, Stuff = 0.5, ControlLevel = 50, PitchRank = 50,
    };

    private static double Whiff(PitchType type, double level, int familiarityPa = 0, double breakM = 0.5)
        => ContactModel.WhiffProbability(Batter, PlanOf(type), new PitchTrajectoryFeatures(breakM, 0.0, 0.42), true, Batting,
            familiarityPa: familiarityPa, pitchFamiliarityLevel: level);

    [Fact]
    public void SlowCurve_SecondInARow_IsEasierToHit_ThanAfterAFastball()
    {
        var afterFastball = new PitchFamiliarityTracker();
        afterFastball.Advance(PitchType.Fastball, Batting.PitchFamiliarityDecay);
        var afterSlowCurve = new PitchFamiliarityTracker();
        afterSlowCurve.Advance(PitchType.SlowCurve, Batting.PitchFamiliarityDecay);

        var first = Whiff(PitchType.SlowCurve, afterFastball.Level(PitchType.SlowCurve));
        var second = Whiff(PitchType.SlowCurve, afterSlowCurve.Level(PitchType.SlowCurve));
        Assert.True(second < first, $"続けた2球目 {second} / 直球の後 {first}");

        // カーブ（倍率1）より慣れの振れが大きい＝続けると弱いのはスローカーブだけ。
        var curveFirst = Whiff(PitchType.Curve, afterFastball.Level(PitchType.SlowCurve));
        var curveSecond = Whiff(PitchType.Curve, afterSlowCurve.Level(PitchType.SlowCurve));
        Assert.True(first - second > 3 * (curveFirst - curveSecond), $"スローカーブ {first - second} / カーブ {curveFirst - curveSecond}");

        // 打球の質の倍率もスローカーブだけ（ほかの球種は1＝今のまま）。
        Assert.True(Batting.FamiliarityFor(PitchType.SlowCurve).QualityScale > 1.0);
        Assert.Equal(1.0, Batting.FamiliarityFor(PitchType.Curve).WhiffScale);
        Assert.Equal(1.0, Batting.FamiliarityFor(PitchType.Sweeper).QualityScale);
    }

    [Fact]
    public void SlowCurve_FamiliarityResetsForANewPitcher()
    {
        var team = DeterminismCards.Team("A");
        var state = new TeamState(team);
        var batter = team.BattingOrder[0];
        var p1 = new Player { Name = "P1", Position = FieldPosition.Pitcher };
        var p2 = new Player { Name = "P2", Position = FieldPosition.Pitcher };
        var t1 = state.PitchFamiliarityTrackerFor(batter, p1);
        t1.Advance(PitchType.SlowCurve, Batting.PitchFamiliarityDecay);
        t1.Advance(PitchType.SlowCurve, Batting.PitchFamiliarityDecay);
        Assert.True(t1.Level(PitchType.SlowCurve) > 1.0);
        Assert.Equal(0.0, state.PitchFamiliarityTrackerFor(batter, p2).Level(PitchType.SlowCurve));
    }

    [Fact]
    public void SlowCurve_IgnoresTheBigBreakDiscountOfTimesThroughFamiliarity()
    {
        // 大きく曲がる球ほど慣れられにくい割引を、スローカーブには掛けない（ほかの球種はそのまま）。
        Assert.Equal(0.0, ContactModel.FamiliarityBreakM(PitchType.SlowCurve, 0.6, Batting));
        Assert.Equal(0.6, ContactModel.FamiliarityBreakM(PitchType.Curve, 0.6, Batting));
        var level = Batting.PitchFamiliarityBaselineLevel;   // 球種の慣れの効きは0
        var slowFresh = Whiff(PitchType.SlowCurve, level, familiarityPa: 0, breakM: 0.6);
        var slowSeen = Whiff(PitchType.SlowCurve, level, familiarityPa: 3, breakM: 0.6);
        var curveFresh = Whiff(PitchType.Curve, level, familiarityPa: 0, breakM: 0.6);
        var curveSeen = Whiff(PitchType.Curve, level, familiarityPa: 3, breakM: 0.6);
        Assert.True(slowFresh - slowSeen > curveFresh - curveSeen, $"スローカーブ {slowFresh - slowSeen} / カーブ {curveFresh - curveSeen}");
    }

    // ── 配球（たまに混ぜる） ──

    private static PitcherAttributes With(params PitchType[] breaking) => PitcherAttributes.LeagueAverage with
    {
        Repertoire = new[] { PitchSlot.FastballOf(50) }
            .Concat(breaking.Select(t => new PitchSlot { Type = t, Power = 50, Sharpness = 50 })).ToArray(),
    };

    private static double ShareOf(PitcherAttributes pitcher, PitchType type, int n = 20000)
    {
        var zone = new StrikeZone();
        var rng = new Xoshiro256Random(7);
        var hits = 0;
        for (var i = 0; i < n; i++)
        {
            if (PitchSelection.Select(pitcher, zone, Batting, Pitching, rng).Type == type) hits++;
        }
        return (double)hits / n;
    }

    [Fact]
    public void SlowCurve_IsMixedInOccasionally()
    {
        // ほかの変化球もあれば全投球の slow_curve_share（15%）、スローカーブだけなら slow_curve_only_share（35%）。
        Assert.InRange(ShareOf(With(PitchType.Slider, PitchType.SlowCurve), PitchType.SlowCurve), 0.135, 0.165);
        Assert.InRange(ShareOf(With(PitchType.Slider, PitchType.Fork, PitchType.SlowCurve), PitchType.SlowCurve), 0.135, 0.165);
        Assert.InRange(ShareOf(With(PitchType.SlowCurve), PitchType.SlowCurve), 0.33, 0.37);
        // 残りのほかの変化球は等分のまま（スライダーとフォークで半分ずつ）。
        var three = With(PitchType.Slider, PitchType.Fork, PitchType.SlowCurve);
        Assert.InRange(ShareOf(three, PitchType.Slider) - ShareOf(three, PitchType.Fork), -0.015, 0.015);
    }

    [Fact]
    public void SlowCurve_Selection_DrawsTheSameNumberOfRandoms()
    {
        // 1球の抽選の回数を変えない: 同じシードなら、スローカーブを持つ投手と持たない投手で次の乱数が同じ。
        var zone = new StrikeZone();
        for (ulong seed = 1; seed <= 200; seed++)
        {
            var a = new Xoshiro256Random(seed);
            var b = new Xoshiro256Random(seed);
            PitchSelection.Select(With(PitchType.Slider, PitchType.SlowCurve), zone, Batting, Pitching, a, catcherLead: 70);
            PitchSelection.Select(With(PitchType.Slider, PitchType.Curve), zone, Batting, Pitching, b, catcherLead: 70);
            Assert.Equal(b.NextDouble(), a.NextDouble());
        }
    }

    [Fact]
    public void SlowCurveShareZero_FallsBackToTheEqualSplit()
    {
        var equal = Pitching with { SlowCurveShare = 0.0, SlowCurveOnlyShare = 0.0 };
        var zone = new StrikeZone();
        for (ulong seed = 1; seed <= 200; seed++)
        {
            // 等分のときは、スローカーブがカーブと同じ位置にある投手と同じ球の並び（種類だけ入れ替わる）。
            var a = PitchSelection.Select(With(PitchType.Slider, PitchType.SlowCurve), zone, Batting, equal, new Xoshiro256Random(seed));
            var b = PitchSelection.Select(With(PitchType.Slider, PitchType.Curve), zone, Batting, equal, new Xoshiro256Random(seed));
            Assert.Equal(b.Type == PitchType.Curve ? PitchType.SlowCurve : b.Type, a.Type);
        }
    }

    // ── 新入生の出やすさ ──

    [Fact]
    public void Prospects_DrawSlowCurveAndSweeper_HalfAsOften()
    {
        var c = RosterCoefficients.Default;
        var pool = new[]
        {
            PitchType.TwoSeam, PitchType.Cutter, PitchType.Slider, PitchType.Curve, PitchType.Fork,
            PitchType.Changeup, PitchType.Shuuto, PitchType.Sinker, PitchType.SlowCurve, PitchType.Sweeper,
        };
        var counts = new int[pool.Length];
        const int n = 9000;
        for (var i = 0; i < n; i++) counts[ProspectGenerator.WeightedIndex(pool, c, (i + 0.5) / n)]++;
        // 重みの合計 8×1＋2×0.5＝9 → ほかは 1/9、新しい2つは 0.5/9。
        Assert.Equal(1000, counts[0]);
        Assert.Equal(1000, counts[7]);
        Assert.Equal(500, counts[8]);
        Assert.Equal(500, counts[9]);
    }
}
