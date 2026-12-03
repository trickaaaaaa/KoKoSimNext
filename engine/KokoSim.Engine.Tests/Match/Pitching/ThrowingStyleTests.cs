using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Pitching;

/// <summary>
/// サイドスロー（横手投げ）の回転軸シフト・リリース点（設計書02 §2.2・issue #1974）の物理突き合わせ。
/// 同じ球種・同じ能力で、横手は上手よりスライダー・シュート・ツーシームの横変化が大きく、
/// フォークとストレートの縦変化（ホップ・落ち）が小さいこと（issue #1974 完了条件1）を固定する。
/// </summary>
public sealed class ThrowingStyleTests
{
    private static readonly Aerodynamics Aero = new();
    private static readonly MoundGeometry Mound = new();
    private static readonly PitchingCoefficients Coeff = new();

    private static PitchTrajectory TrajFor(PitchType type, ThrowingStyle style, int fastballPower = 50, int sharpness = 50)
    {
        var spin = PitchSpinModel.SpinFor(Coeff, type, sharpness, fastballPower, style);
        var axis = Coeff.AxisFor(type);
        var spec = new PitchSpec { SpeedKmh = 140.0 * axis.SpeedRatio, SpinRadPerSec = spin };
        return PitchSimulator.Simulate(spec, Aero, Mound);
    }

    [Theory]
    [InlineData(PitchType.Slider)]
    [InlineData(PitchType.Shuuto)]
    [InlineData(PitchType.TwoSeam)]
    public void BreakingBalls_HaveLargerHorizontalBreak_WhenSidearm(PitchType type)
    {
        var overhand = TrajFor(type, ThrowingStyle.Overhand);
        var sidearm = TrajFor(type, ThrowingStyle.Sidearm);

        Assert.True(System.Math.Abs(sidearm.InducedHorizontalBreakM) > System.Math.Abs(overhand.InducedHorizontalBreakM),
            $"{type}: 横手({sidearm.InducedHorizontalBreakM:F3}m)は上手({overhand.InducedHorizontalBreakM:F3}m)より横変化が大きいはず");
    }

    [Fact]
    public void SidearmSlider_SweepsClearlyMore_ThanOverhand()
    {
        // 軸の寄せだけでは -80° のスライダーは横幅がほぼ増えない（35°でも +0.5cm）。曲がる回転の倍率で
        // 横幅をはっきり広げる（issue #1974・2026-12-04 オーナー判断）。倍率1.0なら寄せだけの値に戻ること。
        var overhand = System.Math.Abs(TrajFor(PitchType.Slider, ThrowingStyle.Overhand).InducedHorizontalBreakM);
        var sidearm = System.Math.Abs(TrajFor(PitchType.Slider, ThrowingStyle.Sidearm).InducedHorizontalBreakM);
        Assert.True(sidearm > overhand * 1.15, $"横手のスライダー({sidearm:F3}m)は上手({overhand:F3}m)より15%以上大きく曲がるはず");

        var noScale = new PitchingCoefficients { SidearmSliderRpmScale = 1.0 };
        var spin = PitchSpinModel.SpinFor(noScale, PitchType.Slider, 50, 50, ThrowingStyle.Sidearm);
        var plain = PitchSimulator.Simulate(new PitchSpec { SpeedKmh = 140.0 * Coeff.AxisFor(PitchType.Slider).SpeedRatio, SpinRadPerSec = spin }, Aero, Mound);
        Assert.True(System.Math.Abs(plain.InducedHorizontalBreakM) < sidearm, "倍率を1.0にすると横幅が戻る（倍率が効いている）");
    }

    [Fact]
    public void Fastball_HasSmallerHop_WhenSidearm()
    {
        var overhand = TrajFor(PitchType.Fastball, ThrowingStyle.Overhand);
        var sidearm = TrajFor(PitchType.Fastball, ThrowingStyle.Sidearm);

        Assert.True(sidearm.InducedVerticalBreakM < overhand.InducedVerticalBreakM,
            $"ストレートのホップは横手({sidearm.InducedVerticalBreakM:F3}m)が上手({overhand.InducedVerticalBreakM:F3}m)より小さいはず");
        Assert.True(sidearm.InducedVerticalBreakM > 0.0, "ホップが完全に消えて逆転まではしない（シフト幅はクランプ済み）");
    }

    [Fact]
    public void Fork_HasSmallerVerticalMagnitude_WhenSidearm()
    {
        var overhand = TrajFor(PitchType.Fork, ThrowingStyle.Overhand);
        var sidearm = TrajFor(PitchType.Fork, ThrowingStyle.Sidearm);

        Assert.True(System.Math.Abs(sidearm.InducedVerticalBreakM) < System.Math.Abs(overhand.InducedVerticalBreakM),
            $"フォークの縦変化は横手({sidearm.InducedVerticalBreakM:F3}m)が上手({overhand.InducedVerticalBreakM:F3}m)より小さいはず");
    }

    [Fact]
    public void Underhand_IsIdenticalToOverhand_StillUnimplemented()
    {
        // アンダースローは別issue（範囲外）。現フェーズは上手投げと恒等（不変条件#1・#4）。
        foreach (var type in new[] { PitchType.Fastball, PitchType.Slider, PitchType.Fork })
        {
            var overhand = TrajFor(type, ThrowingStyle.Overhand);
            var underhand = TrajFor(type, ThrowingStyle.Underhand);
            Assert.Equal(overhand.InducedVerticalBreakM, underhand.InducedVerticalBreakM, 9);
            Assert.Equal(overhand.InducedHorizontalBreakM, underhand.InducedHorizontalBreakM, 9);
        }
    }

    [Fact]
    public void TiltForStyle_NeverOvershootsPastPureSidespin()
    {
        // 既に±90に近い球種（スライダー: −80°）でシフトしても±90を跨いでトップスピン側へ戻らない。
        var shifted = PitchSpinModel.TiltForStyle(Coeff.AxisFor(PitchType.Slider).TiltDeg, ThrowingStyle.Sidearm, Coeff);
        Assert.InRange(shifted, -90.0, 0.0);
    }

    [Fact]
    public void TiltForStyle_Overhand_IsIdentity()
    {
        foreach (var type in new[] { PitchType.Fastball, PitchType.Slider, PitchType.Shuuto, PitchType.Fork })
        {
            var baseTilt = Coeff.AxisFor(type).TiltDeg;
            Assert.Equal(baseTilt, PitchSpinModel.TiltForStyle(baseTilt, ThrowingStyle.Overhand, Coeff), 9);
        }
    }

    [Theory]
    [InlineData(Handedness.Right, -1)]
    [InlineData(Handedness.Left, 1)]
    public void ReleasePositionFor_Sidearm_IsLowerAndTowardArmSide(Handedness throws, int expectedLateralSign)
    {
        var pos = PitchSpinModel.ReleasePositionFor(Coeff, ThrowingStyle.Sidearm, throws);
        var def = new PitchSpec().ReleasePosition;

        Assert.True(pos.Y < def.Y, "横手はリリース高さが低いはず");
        Assert.Equal(expectedLateralSign, System.Math.Sign(pos.X));
    }

    [Fact]
    public void ReleasePositionFor_Overhand_MatchesDefault()
    {
        var pos = PitchSpinModel.ReleasePositionFor(Coeff, ThrowingStyle.Overhand, Handedness.Right);
        var def = new PitchSpec().ReleasePosition;

        Assert.Equal(def.X, pos.X, 9);
        Assert.Equal(def.Y, pos.Y, 9);
        Assert.Equal(def.Z, pos.Z, 9);
    }
}
