using System.Linq;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Analytics.Metrics;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Tests.Match.Game;
using Xunit;
using static KokoSim.Engine.Tests.Analytics.MetricTestData;
using R = KokoSim.Engine.Match.AtBat.PlateAppearanceResult;

namespace KokoSim.Engine.Tests.Analytics;

/// <summary>
/// 投げ方の指標（E3 Spin Direction・E6 Extension・E7 Release Height・E8 Release Side。issue #1975 の3本目）:
/// 時計表記の換算の突き合わせと、投手ごとの値が物理層の値そのままであること。
/// </summary>
public sealed class DeliveryMetricTests
{
    private static readonly PitchingCoefficients Coeff = new();
    private static readonly MoundGeometry Mound = new();

    private static double Clock(double tiltDeg, Handedness throws)
        => SpinClock.FromSpin(PitchSpinModel.ForThrower(PitchSpec.SpinFromRpmAndTilt(2200, tiltDeg), throws));

    // ── 時計の換算 ──

    [Fact]
    public void PureBackspin_IsTwelveOClock_ForBothHands()
    {
        Assert.Equal(0.0, Clock(0, Handedness.Right), 9);
        Assert.Equal(0.0, Clock(0, Handedness.Left), 9);
        Assert.Equal("12:00", SpinClock.Text(Clock(0, Handedness.Right)));
    }

    /// <summary>投手の後ろから見る（Statcast の spin axis と同じ向き）: 右投手のストレートは腕の側へ傾いて 1:00 前後、左投手は鏡像の 11:00 前後。</summary>
    [Fact]
    public void ArmSideTilt_IsClockwiseForRighties_AndMirroredForLefties()
    {
        Assert.Equal("1:00", SpinClock.Text(Clock(30, Handedness.Right)));
        Assert.Equal("11:00", SpinClock.Text(Clock(30, Handedness.Left)));
        Assert.Equal("1:30", SpinClock.Text(Clock(45, Handedness.Right)));
        Assert.Equal("10:30", SpinClock.Text(Clock(45, Handedness.Left)));
        Assert.Equal("3:00", SpinClock.Text(Clock(90, Handedness.Right)));
        Assert.Equal("9:00", SpinClock.Text(Clock(90, Handedness.Left)));
        Assert.Equal("6:00", SpinClock.Text(Clock(180, Handedness.Right)));   // 純粋なトップスピン
    }

    /// <summary>時計の向きは球が実際に曲がる向き（投手の後ろから見て右＝三塁側＝物理層の −X）と一致する。</summary>
    [Theory]
    [InlineData(90, Handedness.Right)]
    [InlineData(90, Handedness.Left)]
    [InlineData(-60, Handedness.Right)]
    public void ClockDirection_MatchesTheSimulatedBreak(double tilt, Handedness throws)
    {
        var spin = PitchSpinModel.ForThrower(PitchSpec.SpinFromRpmAndTilt(2200, tilt), throws);
        var t = PitchSimulator.Simulate(new PitchSpec { SpeedKmh = 140, SpinRadPerSec = spin }, new Aerodynamics(), Mound);
        var toPitchersRight = -t.InducedHorizontalBreakM;
        var clock = SpinClock.FromSpin(spin);
        Assert.Equal(System.Math.Sign(toPitchersRight), System.Math.Sign(System.Math.Sin(clock * System.Math.PI / 180.0)));
    }

    [Theory]
    [InlineData(0.0, "12:00")]
    [InlineData(22.5, "12:45")]
    [InlineData(-7.5, "11:45")]
    [InlineData(4.2, "12:08")]
    [InlineData(-0.2, "12:00")]   // 12:00 をまたいでも 11:60 にならない
    [InlineData(359.9, "12:00")]
    [InlineData(-180.0, "6:00")]
    public void Text_IsHoursAndMinutes(double deg, string text) => Assert.Equal(text, SpinClock.Text(deg));

    // ── 投手ごとの値（物理層の値そのまま） ──

    private static Player Arm(ThrowingStyle style, Handedness throws, double tilt = 0, double height = 0, double side = 0, double ext = 0) => new()
    {
        SourceId = 1, Throws = throws, Position = FieldPosition.Pitcher,
        Pitching = new PitcherAttributes
        {
            Style = style, SpinTiltQuirkDeg = tilt, ReleaseHeightOffsetM = height, ReleaseSideOffsetM = side, ExtensionOffsetM = ext,
        },
    };

    [Fact]
    public void OverhandWithoutQuirks_IsTheEngineDefaults()
    {
        var l = PitcherReleaseLines.Of(Arm(ThrowingStyle.Overhand, Handedness.Right), false, 1, Coeff, Mound);
        Assert.Equal(0.0, l.FastballClockDeg, 9);                                    // 12:00
        Assert.Equal(FieldGeometry.MoundM - 16.74, l.ExtensionM, 9);                  // 1.70m
        Assert.Equal(1.8, l.HeightM, 9);
        Assert.Equal(Coeff.OverhandReleaseLateralM, l.SideM, 9);   // 投げ腕の側が＋（issue #2127: 0.00 ではない）
    }

    /// <summary>E8（Release Side）は投法×左右で投げ腕の側が＋の値になる（issue #2127）。左右で同じ値・癖はそのまま足される。</summary>
    [Theory]
    [InlineData(ThrowingStyle.Overhand, Handedness.Right)]
    [InlineData(ThrowingStyle.Overhand, Handedness.Left)]
    [InlineData(ThrowingStyle.Sidearm, Handedness.Right)]
    [InlineData(ThrowingStyle.Sidearm, Handedness.Left)]
    public void ReleaseSide_IsPositiveOnTheArmSide_ForEveryStyleAndHand(ThrowingStyle style, Handedness throws)
    {
        var center = style == ThrowingStyle.Sidearm ? Coeff.SidearmReleaseLateralM : Coeff.OverhandReleaseLateralM;
        Assert.Equal(center, PitcherReleaseLines.Of(Arm(style, throws), false, 1, Coeff, Mound).SideM, 9);
        Assert.Equal(center - 0.2, PitcherReleaseLines.Of(Arm(style, throws, side: -0.2), false, 1, Coeff, Mound).SideM, 9);
        // 癖の打ち切り（±0.22m）いっぱいでも投げ腕の側に残る（プレートの反対側から投げる投手はいない）。
        var clip = new KokoSim.Engine.Season.RosterCoefficients().QuirkReleaseSideClipM;
        Assert.True(PitcherReleaseLines.Of(Arm(style, throws, side: -clip), false, 1, Coeff, Mound).SideM > 0.0);
    }

    [Theory]
    [InlineData(Handedness.Right)]
    [InlineData(Handedness.Left)]
    public void SidearmAndQuirks_AreAddedOnTheArmSide(Handedness throws)
    {
        var l = PitcherReleaseLines.Of(Arm(ThrowingStyle.Sidearm, throws, tilt: 4.0, height: -0.1, side: 0.05, ext: 0.2), false, 1, Coeff, Mound);
        var arm = throws == Handedness.Right ? 1.0 : -1.0;   // 右投手は時計回り
        Assert.Equal(arm * (Coeff.SidearmTiltShiftDeg + 4.0), l.FastballClockDeg, 9);
        Assert.Equal(FieldGeometry.MoundM - 16.74 + 0.2, l.ExtensionM, 9);
        Assert.Equal(Coeff.SidearmReleaseHeightM - 0.1, l.HeightM, 9);
        Assert.Equal(Coeff.SidearmReleaseLateralM + 0.05, l.SideM, 9);   // 投げ腕の側が＋（左右で同じ値）
        // 物理層のリリース位置と同じ（横は投げ手で符号をそろえただけ）。
        var release = PitchSpinModel.ReleasePositionFor(Coeff, Arm(ThrowingStyle.Sidearm, throws, height: -0.1, side: 0.05).Pitching, throws);
        Assert.Equal(release.Y, l.HeightM, 9);
        Assert.Equal(System.Math.Abs(release.X), l.SideM, 9);
    }

    // ── 指標 ──

    private static PlateAppearanceEvent Pitches(int fastballs, int sliders)
        => Pa(R.Walk, Enumerable.Range(0, fastballs).Select(_ => P(PitchKind.Ball, false, type: PitchType.Fastball))
            .Concat(Enumerable.Range(0, sliders).Select(_ => P(PitchKind.Ball, false, type: PitchType.Slider))).ToArray());

    /// <summary>E3 はストレートだけ・E6〜E8 は全球で平均し、行の無い試合（記録を始める前・旧セーブ）の球は分母に入れない。</summary>
    [Fact]
    public void DeliveryMetrics_AverageTheRecordedLinePerThrownPitch()
    {
        var line = new[] { new PitcherReleaseLine(false, 50, -15, 1.9, 1.7, 0.2) };
        var calc = new MetricCalculator(Store(
            Game(Header(1) with { Releases = line }, Pitches(3, 2)),
            Game(Header(2), Pitches(4, 4))));   // 行の無い試合
        MetricValue E(string id, PitchType? type = null) => calc.Evaluate(id, new AnalyticsQuery(Pitcher) { PitchType = type });

        Assert.Equal((-15.0, 3.0), (E("E3").Value!.Value, E("E3").Denominator!.Value));
        Assert.Equal("11:30", MetricCatalog.Default["E3"].Text(E("E3")));
        Assert.Equal((1.9, 5.0), (E("E6").Value!.Value, E("E6").Denominator!.Value));
        Assert.Equal("1.90", MetricCatalog.Default["E6"].Text(E("E6")));
        Assert.Equal(1.7, E("E7").Value!.Value, 9);
        Assert.Equal(0.2, E("E8").Value!.Value, 9);
        Assert.Equal(MetricState.None, E("E3", PitchType.Slider).State);   // ストレートを投げていなければ「-」
        Assert.Equal(MetricState.None, new MetricCalculator(Store(Game(Header(), Pitches(60, 0)))).Evaluate("E6", new AnalyticsQuery(Pitcher)).State);
    }

    /// <summary>試合を通しで記録すると、投げた投手の行だけが残り、値はその投手の物理層の値。</summary>
    [Fact]
    public void RecordedGame_KeepsOnlyPitchersWhoThrew()
    {
        var ctx = new GameContext();
        var rng = new Xoshiro256Random(4);
        var away = AnalyticsObservationTests.WithIds(StrengthTeamFactory.Create(55, "A", rng.Fork(1)), 100);
        var home = AnalyticsObservationTests.WithIds(StrengthTeamFactory.Create(55, "B", rng.Fork(2)), 200);
        var all = PitcherReleaseLines.Of(away, true, ctx.Pitching, ctx.Mound).Concat(PitcherReleaseLines.Of(home, false, ctx.Pitching, ctx.Mound)).ToArray();

        var r = GameEngine.Play(away, home, ctx, rng.Fork(3));
        var log = GameEventFactory.From(r, Header() with { Releases = all });
        var threw = log.PlateAppearances.SelectMany(pa => pa.Pitches.Select(p => (Away: !pa.IsTop, p.PitcherId!.Value))).Distinct().OrderBy(x => x);
        Assert.Equal(threw, log.Header.Releases.Select(l => (l.IsAway, l.PlayerId)).OrderBy(x => x));
        Assert.True(log.Header.Releases.Count < all.Length);
        Assert.All(log.Header.Releases, l => Assert.Contains(l, all));
    }
}
