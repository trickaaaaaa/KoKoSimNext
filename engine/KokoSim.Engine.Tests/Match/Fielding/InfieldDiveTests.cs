using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Fielding;

/// <summary>横っ飛びで捕った後の送球（2027-01-02 オーナー決定「膝立ちでノーバン送球は、よっぽど体が強くないと無理」）。</summary>
public sealed class InfieldDiveTests
{
    private static readonly AbilityEffectCoefficients Effect = new();
    private static readonly FieldGeometry Field = new();
    private static readonly FieldingCoefficients C = new() { ErrorBaseProb = 0, ThrowErrorBaseProb = 0, IrregularBounceProb = 0 };
    private static readonly FieldingCoefficients Off = C with { DiveGetUpSeconds = 0.0 };

    private static FielderAttributes Arm(int display) => new Player { Name = "x", Position = FieldPosition.Shortstop, ArmStrength = display }.ToFielder(Effect);

    private static FieldingPlay Play(double evMps, double bearing, FieldingCoefficients c, FielderAttributes? all = null)
    {
        var fielders = Field.StandardAlignment();
        if (all is not null) fielders = fielders.Select(f => f with { Attributes = all }).ToList();
        return FieldingResolver.ResolveDetailed(new BattedBall { ExitVelocityMps = evMps, LaunchAngleDeg = -4, BearingDeg = bearing },
            Field, new Aerodynamics(), BatterAttributes.LeagueAverage, fielders, c, new Xoshiro256Random(1));
    }

    // 三遊間の三塁手・二遊間の遊撃手（遠い）は起き上がる。一二塁間の二塁手（近い）はひざ立ちのまま。
    [Theory]
    [InlineData(42.0, -29.2, FieldPosition.ThirdBase, InfieldDive.GetUp)]
    [InlineData(42.0, -8.8, FieldPosition.Shortstop, InfieldDive.GetUp)]
    [InlineData(42.0, 24.8, FieldPosition.SecondBase, InfieldDive.Kneel)]
    public void FarThrows_NeedGettingUp_WhileTheSecondBasemanThrowsFromHisKnee(double ev, double bearing, FieldPosition who, InfieldDive expected)
    {
        var play = Play(ev, bearing, C);
        Assert.Equal((who, expected), (play.FielderRole, play.Dive));
    }

    // 起き上がる時間は、送球の始まりにそのまま出る。ひざ立ちの二塁手は変わらない。
    [Theory]
    [InlineData(42.0, -29.2, 0.5)]
    [InlineData(42.0, -8.8, 0.5)]
    [InlineData(42.0, 24.8, 0.0)]
    public void GettingUp_DelaysTheThrow(double ev, double bearing, double extra)
    {
        var before = Play(ev, bearing, Off);
        var after = Play(ev, bearing, C);
        Assert.Equal(InfieldDive.None, before.Dive);
        Assert.Equal(extra, after.ThrowArriveSeconds!.Value - before.ThrowArriveSeconds!.Value, 6);
    }

    // 見える肩の強さ90以上だけが、遠い一塁へもひざ立ちのままノーバウンドで投げる。
    [Theory]
    [InlineData(50, InfieldDive.GetUp)]
    [InlineData(80, InfieldDive.GetUp)]
    [InlineData(88, InfieldDive.GetUp)]
    [InlineData(90, InfieldDive.Kneel)]
    [InlineData(99, InfieldDive.Kneel)]
    public void OnlyRareArms_ThrowFarFromTheKnee(int display, InfieldDive expected)
    {
        var arm = Arm(display);
        var dive = FieldingResolver.DiveOf(new Fielder(FieldPosition.ThirdBase, new Vector3D(-19, 0, 25), arm), 0.1, new Vector3D(5, 0, 0), new Vector3D(-15, 0, 28), 0.1, 35.0, C);
        Assert.True(expected == dive, $"肩{display} = {arm.ThrowSpeedMps:F2}m/s: {dive}");
    }

    // 高く弾んだ打球は、落ちてくるのを待って捕る＝横っ飛びにしない（待つ間に起き上がる時間まで足すと、捕ったまま立ち尽くす）。
    [Fact]
    public void HighBouncers_AreNeverDives()
    {
        var (bouncers, dives) = (0, 0);
        for (var bearing = -34.0; bearing <= 30.0; bearing += 0.5)
            for (var ev = 24.0; ev <= 44.0; ev += 2.0)
                foreach (var launch in new[] { -30.0, -22.0, -15.0, -4.0 })
                {
                    var play = FieldingResolver.ResolveDetailed(new BattedBall { ExitVelocityMps = ev, LaunchAngleDeg = launch, BearingDeg = bearing },
                        Field, new Aerodynamics(), BatterAttributes.LeagueAverage, Field.StandardAlignment(), C, new Xoshiro256Random(1));
                    if (play.Dive != InfieldDive.None) dives++;
                    if (play.Class != BattedBallClass.Bouncer) continue;
                    bouncers++;
                    Assert.Equal(InfieldDive.None, play.Dive);
                }
        Assert.True(bouncers > 50 && dives > 10, $"前提: 高く弾む打球{bouncers}・横っ飛び{dives}");
    }

    [Theory]
    [InlineData(FieldPosition.ThirdBase, 0.6, 5.0, 0.1)]    // 余裕を持って届く打球
    [InlineData(FieldPosition.ThirdBase, 0.1, -5.0, 0.1)]   // 逆シングルの側（滑り込み）
    [InlineData(FieldPosition.ThirdBase, 0.1, 2.0, 0.1)]    // ほとんど横へ走っていない
    [InlineData(FieldPosition.ThirdBase, 0.1, 5.0, 0.8)]    // 高い球
    [InlineData(FieldPosition.FirstBase, 0.1, 5.0, 0.1)]    // 一塁手は自分で踏む
    public void OtherPlays_AreNotDives(FieldPosition who, double left, double runX, double height)
        => Assert.Equal(InfieldDive.None, FieldingResolver.DiveOf(new Fielder(who, new Vector3D(-3, 0, 38), Arm(50)),
            left, new Vector3D(runX, 0, 0), new Vector3D(0, 0, 38), height, 35.0, C));
}
