using System;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Match.Pitching;

/// <summary>
/// リリースの高さ（投げ方の癖・issue #2078・2026-12-05 オーナー決定）: 空振りの対数オッズに
/// 係数×(−Δ入射角)×着弾の高さ を足す。高いリリースは高めの空振り↓・低めの空振り↑。ずれ0の投手は1ビットも変わらない。
/// </summary>
public sealed class ReleaseHeightTests
{
    private static readonly BattingCoefficients C = new();
    private static readonly PitchingCoefficients P = new();
    private static readonly StrikeZone Zone = new();
    private static readonly double D0 = new MoundGeometry().ReleaseToPlateDistanceM;
    private static readonly double Sigma = new KokoSim.Engine.Season.RosterCoefficients().QuirkReleaseHeightSigmaM;
    private static readonly BatterAttributes Batter = new() { Contact = 50, Discipline = 50 };
    private static PitchTrajectoryFeatures Feat => new(0.3, 0.0, 0.42);
    private static PitchPlan Plan(PitchType type = PitchType.Fastball) => new()
    {
        Type = type, AimX = 0, AimY = 0.75, VelocityKmh = 135, Stuff = 0.5, ControlLevel = 60,
    };

    private readonly ITestOutputHelper _out;
    public ReleaseHeightTests(ITestOutputHelper output) => _out = output;

    /// <summary>
    /// 弾道を積分して、同じ着弾の高さへ届く鉛直の投げ出し角を二分法で探し、本塁での入射角[deg]（＋＝下向き）を返す。
    /// </summary>
    private static double MeasuredDescentDeg(double releaseY, double targetY, double kmh, Vector3D spin)
    {
        var aero = new Aerodynamics();
        double lo = -10.0, hi = 10.0;
        BallisticIntegrator.Result r = default!;
        for (var i = 0; i < 60; i++)
        {
            var mid = (lo + hi) / 2.0;
            var spec = new PitchSpec { SpeedKmh = kmh, LaunchAngleDeg = mid, ReleasePosition = new Vector3D(0, releaseY, 0) };
            r = BallisticIntegrator.IntegrateToPlate(spec.ReleasePosition, spec.InitialVelocity(), spin, aero, D0);
            if (r.CrossingPosition.Y < targetY) lo = mid; else hi = mid;
        }
        var v = r.FinalVelocity;
        return Math.Atan2(-v.Y, Math.Sqrt(v.X * v.X + v.Z * v.Z)) * 180.0 / Math.PI;
    }

    /// <summary>
    /// 物理の突き合わせ（係数の根拠の実測）: 1σ（0.12m）高いリリースで同じ所へ投げたときの入射角の変化を、
    /// 球種・球速・着弾の高さを変えて積分で測り、幾何の式 atan(h/d) と比べる。抗力で球が減速するぶん積分のほうが 1.5〜4% 小さい（式は少し大きめ）。5% 以内で一致する。
    /// </summary>
    [Theory]
    [InlineData(PitchType.Fastball, 140.0, 0.75)]
    [InlineData(PitchType.Fastball, 125.0, 1.05)]
    [InlineData(PitchType.Fastball, 125.0, 0.45)]
    [InlineData(PitchType.Curve, 105.0, 0.75)]
    [InlineData(PitchType.Fork, 125.0, 0.45)]
    [InlineData(PitchType.Slider, 120.0, 0.75)]
    public void ApproachAngleShift_MatchesIntegratedTrajectory(PitchType type, double kmh, double targetY)
    {
        var spin = type == PitchType.Fastball ? PitchSpinModel.FastballSpin(P, 145.0, 50) : PitchSpinModel.NominalSpin(P, 145.0, type);
        const double baseY = 1.8;
        var measured = MeasuredDescentDeg(baseY + Sigma, targetY, kmh, spin) - MeasuredDescentDeg(baseY, targetY, kmh, spin);
        var formula = ReleaseHeight.ApproachAngleShiftDeg(Sigma, D0);
        _out.WriteLine($"{type} {kmh}km/h 着弾{targetY}m: 積分 {measured:F4}° / 式 {formula:F4}°");
        Assert.True(measured > 0.0, "高いリリースは急に入る");
        Assert.InRange(measured / formula, 0.95, 1.01);
    }

    /// <summary>係数は 1σ（0.12m）の |Δ入射角|×縁(±1) が 0.10 logit になる値（オーナー決定「中」）。</summary>
    [Fact]
    public void OneSigma_AtTheZoneEdge_IsPointOneLogit()
    {
        var top = ReleaseHeight.WhiffLogit(Sigma, Zone.TopM, Zone, D0, C);
        var bottom = ReleaseHeight.WhiffLogit(Sigma, Zone.BottomM, Zone, D0, C);
        Assert.Equal(-0.10, top, 3);
        Assert.Equal(0.10, bottom, 3);
        // 低いリリースは逆向き。
        Assert.Equal(0.10, ReleaseHeight.WhiffLogit(-Sigma, Zone.TopM, Zone, D0, C), 3);
        // ゾーン中心で0・外は縁で打ち切り。
        Assert.Equal(0.0, ReleaseHeight.WhiffLogit(Sigma, Zone.CenterY, Zone, D0, C), 12);
        Assert.Equal(top, ReleaseHeight.WhiffLogit(Sigma, Zone.TopM + 0.3, Zone, D0, C), 12);
    }

    /// <summary>向き: 高いリリースは高めの空振り↓・低めの空振り↑（全球種）。</summary>
    [Theory]
    [InlineData(PitchType.Fastball)]
    [InlineData(PitchType.Slider)]
    [InlineData(PitchType.Fork)]
    public void HighRelease_LowersHighWhiffs_RaisesLowWhiffs(PitchType type)
    {
        double W(double offset, double y) => ContactModel.WhiffProbability(Batter, Plan(type), Feat, true, C,
            releaseHeightWhiffLogit: ReleaseHeight.WhiffLogit(offset, y, Zone, D0, C));
        var high = Zone.CenterY + Zone.HalfHeightM * 0.8;
        var low = Zone.CenterY - Zone.HalfHeightM * 0.8;
        Assert.True(W(Sigma, high) < W(0.0, high));
        Assert.True(W(Sigma, low) > W(0.0, low));
        Assert.True(W(-Sigma, high) > W(0.0, high));
        Assert.True(W(-Sigma, low) < W(0.0, low));
    }

    /// <summary>ずれ0の投手は項が厳密に0＝空振り確率が既定引数の呼び出しと1ビットも同じ。</summary>
    [Fact]
    public void ZeroOffset_IsBitIdentical()
    {
        foreach (var y in new[] { 0.2, Zone.BottomM, Zone.CenterY, Zone.TopM, 1.4 })
        {
            var term = ReleaseHeight.WhiffLogit(0.0, y, Zone, D0, C);
            Assert.Equal(0.0, term);
            foreach (var inZone in new[] { true, false })
                Assert.Equal(
                    BitConverter.DoubleToInt64Bits(ContactModel.WhiffProbability(Batter, Plan(), Feat, inZone, C)),
                    BitConverter.DoubleToInt64Bits(ContactModel.WhiffProbability(Batter, Plan(), Feat, inZone, C, releaseHeightWhiffLogit: term)));
        }
    }

    /// <summary>Resolve に項を渡しても乱数の引き方は変わらない（同じシードで同じ数だけ引く）。打球角度には効かない。</summary>
    [Fact]
    public void Resolve_DrawsNoExtraRandom_AndLeavesLaunchAngleAlone()
    {
        var term = ReleaseHeight.WhiffLogit(Sigma * 2, Zone.TopM, Zone, D0, C);
        var always = C with { WhiffIntercept = -50.0 };   // 必ず当たる＝打球の生成を比べる
        for (ulong seed = 1; seed <= 200; seed++)
        {
            var ra = new Xoshiro256Random(seed);
            var rb = new Xoshiro256Random(seed);
            var a = ContactModel.Resolve(Batter, Plan(), Feat, true, always, ra);
            var b = ContactModel.Resolve(Batter, Plan(), Feat, true, always, rb, releaseHeightWhiffLogit: term);
            Assert.Equal(a.Outcome, b.Outcome);
            Assert.Equal(a.Ball?.LaunchAngleDeg, b.Ball?.LaunchAngleDeg);
            Assert.Equal(a.Ball?.ExitVelocityKmh, b.Ball?.ExitVelocityKmh);
            Assert.Equal(ra.NextDouble(), rb.NextDouble());
        }
    }

    /// <summary>台帳の行: 単位は生成のσ・±2σ・リリースの高さのずれだけを書き換える。</summary>
    [Fact]
    public void CatalogRow_SweepsTheHeightOffsetInSigma()
    {
        var a = AbilityCatalog.Get("pitcher_release_height");
        Assert.Equal((AbilityVisibility.Hidden, AbilityScope.Pitchers, AbilityCatalog.SigmaUnit), (a.Visibility, a.Scope, a.Unit));
        Assert.Equal(Sigma, AbilityCatalog.ReleaseHeightSigmaM);
        var p = a.Apply(new Player { Pitching = new PitcherAttributes() }, a.High);
        Assert.Equal(a.High * Sigma, p.Pitching.ReleaseHeightOffsetM, 12);
        Assert.Equal(0.0, p.Pitching.ReleaseSideOffsetM);
        Assert.Equal(0.0, p.Pitching.ExtensionOffsetM);
    }
}
