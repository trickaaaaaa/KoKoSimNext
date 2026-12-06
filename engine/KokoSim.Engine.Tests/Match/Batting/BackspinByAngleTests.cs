using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Batting;

/// <summary>
/// 角度依存のバックスピン（issue #2074）。固定1800rpmだと角度・初速に関係なく揚力が同じに乗り、
/// 低角度ライナー（8〜12°）が着地58m前後まで伸び、内野の頭を越えて安打になりすぎていた（帯の安打率 .805）。
/// 角度が低いほど回転を減らし、本塁打の角度（28°前後）は従来どおりにする（<see cref="BattingCoefficients.BackspinRpmForAngle"/>）。
/// </summary>
public sealed class BackspinByAngleTests
{
    private static Vector3D FlyBallVelocity(double kmh, double launchAngleDeg)
    {
        var mps = kmh / 3.6;
        var rad = launchAngleDeg * Math.PI / 180.0;
        return new Vector3D(0, mps * Math.Sin(rad), mps * Math.Cos(rad));
    }

    private static Vector3D SpinFor(Vector3D v0, double rpm)
    {
        var axis = Vector3D.Cross(new Vector3D(v0.X, 0, v0.Z), new Vector3D(0, 1, 0)).Normalized();
        return axis * (rpm * 2.0 * Math.PI / 60.0);
    }

    private static double LandingRangeM(double kmh, double angleDeg, double backspinRpm, Aerodynamics aero)
    {
        var contact = new Vector3D(0, 1.0, 0);
        var v0 = FlyBallVelocity(kmh, angleDeg);
        var r = BallisticIntegrator.IntegrateToGround(contact, v0, SpinFor(v0, backspinRpm), aero);
        return Math.Sqrt(r.LandingPosition.X * r.LandingPosition.X + r.LandingPosition.Z * r.LandingPosition.Z);
    }

    // --- BackspinRpmForAngle: 既知値（頭打ち・線形補間） ---

    [Theory]
    [InlineData(-5.0, 900.0)]   // ゴロ相当: 低角度側で頭打ち
    [InlineData(12.0, 900.0)]   // 低角度側の頭打ちの境目ちょうど
    [InlineData(18.0, 1800.0)] // 高角度側の頭打ちの境目ちょうど
    [InlineData(30.0, 1800.0)] // 本塁打の角度: 高角度側で頭打ち
    public void BackspinRpmForAngle_ClampsOutsideTransitionBand(double angleDeg, double expectedRpm)
    {
        var coeff = new BattingCoefficients();
        Assert.Equal(expectedRpm, coeff.BackspinRpmForAngle(angleDeg), 6);
    }

    [Fact]
    public void BackspinRpmForAngle_InterpolatesLinearly_BetweenLowAndFullAngle()
    {
        var coeff = new BattingCoefficients();
        // 12°(=900rpm)〜18°(=1800rpm) の中点 15° は 1350rpm。
        var mid = coeff.BackspinRpmForAngle(15.0);
        Assert.Equal(1350.0, mid, 6);
    }

    [Fact]
    public void BackspinRpmForAngle_IsMonotoneNonDecreasing_WithAngle()
    {
        var coeff = new BattingCoefficients();
        var prev = coeff.BackspinRpmForAngle(-10.0);
        for (var angle = -10.0; angle <= 35.0; angle += 1.0)
        {
            var rpm = coeff.BackspinRpmForAngle(angle);
            Assert.True(rpm >= prev - 1e-9, $"角度{angle}でバックスピンが前の角度より減った: prev={prev} now={rpm}");
            prev = rpm;
        }
    }

    // --- 既知値の突き合わせ: 低角度ライナーの着地距離（物理層） ---

    [Fact]
    public void LowAngleLiner_WithReducedBackspin_LandsMuchCloserThanFixed1800Rpm()
    {
        // 10°・132.5km/h（issue #2074 本文の実測点）。固定1800rpmでは約56m、角度依存モデル（10°は低角度側の
        // 頭打ち＝900rpm）では約48mまで縮む（回転0でも約43m＝物理の下限）。Statcast の距離は捕球点も含むため
        // MLB 平均 37〜43m を着地距離の目標にはしない（2026-12-06 オーナー決定・帯の安打率で校正）。
        var coeff = new BattingCoefficients();
        var aero = new Aerodynamics();
        var fixedDist = LandingRangeM(132.5, 10.0, 1800.0, aero);
        var reducedDist = LandingRangeM(132.5, 10.0, coeff.BackspinRpmForAngle(10.0), aero);
        var zeroSpinDist = LandingRangeM(132.5, 10.0, 0.0, aero);

        // issue #2131: 打球の抗力 1.2 倍（既定）で 58→55.6m・50→48.4m・44→42.7m。
        Assert.InRange(fixedDist, 54.0, 57.5);
        Assert.InRange(reducedDist, 46.5, 50.5);
        Assert.InRange(zeroSpinDist, 41.0, 44.5);
        Assert.True(reducedDist < fixedDist - 5.0,
            $"角度依存モデルで着地距離が縮むはず: 固定1800rpm={fixedDist:F1}m 角度依存={reducedDist:F1}m");
    }

    [Fact]
    public void HomeRunAngle_BackspinUnchanged_LandingDistanceUnchanged()
    {
        // 28°・150km/h（本塁打域）。角度依存モデルでも backspin=1800（従来どおり）＝着地距離は1ビットも変わらない。
        var coeff = new BattingCoefficients();
        var aero = new Aerodynamics();
        var rpm = coeff.BackspinRpmForAngle(28.0);
        Assert.Equal(1800.0, rpm, 9);

        var before = LandingRangeM(150.0, 28.0, 1800.0, aero);
        var after = LandingRangeM(150.0, 28.0, rpm, aero);
        Assert.Equal(before, after, 9);
    }

    // --- ContactModel 経由: 打球角度が低いほど生成された BattedBall のバックスピンが小さい ---

    private static BatterAttributes Batter(double launchTendency) => BatterAttributes.LeagueAverage with
    {
        LaunchTendency = launchTendency,
    };

    private static PitchPlan Plan() => new()
    {
        Type = PitchType.Fastball,
        AimX = 0.0,
        AimY = 0.5,
        VelocityKmh = 145.0,
        Stuff = 0.0,
    };

    [Fact]
    public void Resolve_SetsBackspinRpm_FromTheResolvedLaunchAngle()
    {
        // ノイズを0にして打球角を決定的にする（弾道値の両端を使う＝ゴロ寄り−5°／フライ寄り26°）。
        var coeff = new BattingCoefficients
        {
            WhiffIntercept = -30.0,
            FoulShare = 0.0,
            PopupShare = 0.0,
            LaunchAngleSigma = 0.0,
            QualitySigma = 0.0,
            TimingSigma = 0.0,
            BearingSigma = 0.0,
        };
        // InducedVerticalBreakM = LaunchAngleBreakRefM にして breakAngleShift（issue #835）を恒等的に0にする
        // （基準からの外れが打球角を動かす項。ここでは打球角を弾道値だけで決めたいので0にそろえる）。
        var features = new PitchTrajectoryFeatures(coeff.LaunchAngleBreakRefM, 0.0, 0.0);

        var groundish = ContactModel.Resolve(Batter(1.0), Plan(), features, true, coeff, new Xoshiro256Random(1));
        var flyish = ContactModel.Resolve(Batter(100.0), Plan(), features, true, coeff, new Xoshiro256Random(1));

        Assert.Equal(ContactOutcome.InPlay, groundish.Outcome);
        Assert.Equal(ContactOutcome.InPlay, flyish.Outcome);
        Assert.NotNull(groundish.Ball);
        Assert.NotNull(flyish.Ball);

        Assert.Equal(coeff.MeanLaunchAngle(1.0), groundish.Ball!.LaunchAngleDeg, 6);
        Assert.Equal(coeff.MeanLaunchAngle(100.0), flyish.Ball!.LaunchAngleDeg, 6);
        Assert.Equal(coeff.BackspinRpmForAngle(groundish.Ball.LaunchAngleDeg), groundish.Ball.BackspinRpm, 6);
        Assert.Equal(coeff.BackspinRpmForAngle(flyish.Ball.LaunchAngleDeg), flyish.Ball.BackspinRpm, 6);
        Assert.True(groundish.Ball.BackspinRpm < flyish.Ball.BackspinRpm,
            $"低角度（{groundish.Ball.LaunchAngleDeg:F1}°）のバックスピン{groundish.Ball.BackspinRpm}が高角度（{flyish.Ball.LaunchAngleDeg:F1}°）の{flyish.Ball.BackspinRpm}以上になっている");
    }
}
