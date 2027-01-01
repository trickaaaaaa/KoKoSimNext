using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Fielding;

/// <summary>
/// 外野手の空中捕球の到達の式（issue #1802）。加速（<see cref="FieldingCoefficients.OutfielderAccelMps2"/>）と
/// 背走の割引（<see cref="FieldingCoefficients.OutfielderBackSpeedFactor"/>）の効き、内野手と回収には効かないこと。
///
/// <para>採用した既定: 加速 6.0・外野の捕球予算 <see cref="FieldingCoefficients.OutfieldCatchReachFactor"/> 1.06（内野は 0.895 のまま。#1802 では 1.08・#3651 でフェンス際の減点を弱めた分を戻して 1.06）・背走の割引はオフ（1.0）。
/// 旧式（一歩目から全力・予算 0.895）は滞空の短いライナーに甘く、打ってから 2.28s で 10.4m 先の打球を 97% 捕っていた
/// （Statcast の Catch Probability: 投球から 2.7s・34ft で 6%）。新しい組で 66% まで下げ、外野の捕球率（53.0%）と得点は保った。</para>
/// </summary>
public sealed class OutfielderReachModelTests
{
    private static readonly Vector3D CenterFieldSpot = new(0.0, 0, 85.0);

    private static Fielder Center(int speed = 50, int fielding = 50) => new(
        FieldPosition.CenterField, CenterFieldSpot, new FielderAttributes { Fielding = fielding, Speed = speed });

    [Fact]
    public void Defaults_AreAdoptedValues()
    {
        var c = new FieldingCoefficients();
        Assert.Equal(6.0, c.OutfielderAccelMps2);
        Assert.Equal(1.0, c.OutfielderBackSpeedFactor);
        Assert.Equal(1.06, c.OutfieldCatchReachFactor);
        Assert.Equal(0.895, c.CatchReachFactor); // 内野手は従来どおり
    }

    /// <summary>加速と背走の割引が無効値なら、旧式（距離÷脚力＋反応遅延）と一致する。</summary>
    [Fact]
    public void ReachTime_NeutralCoefficients_MatchesDistanceOverSpeed()
    {
        var c = new FieldingCoefficients { OutfielderAccelMps2 = 0.0, OutfielderBackSpeedFactor = 1.0 };
        var f = Center();
        var target = CenterFieldSpot + new Vector3D(12.0, 0, -5.0);
        var expected = 13.0 / f.Attributes.SprintSpeedMps + f.Attributes.ReactionDelaySeconds;

        Assert.Equal(expected, FieldingResolver.ReachTime(f, target, c), 9);
    }

    /// <summary>
    /// 加速の立ち上がりぶんの遅れは「トップスピード÷(2×加速度)」で頭打ちになる＝短い距離ほど割合として大きく効く
    /// （短いライナーほど捕りにくくなり、長い飛球はほぼ変わらない）。走力50（7.25m/s）・加速6で約0.60s。
    /// </summary>
    [Fact]
    public void ReachTime_Accel_PenaltyIsLargerShareForShortRuns()
    {
        var accel = new FieldingCoefficients();
        var none = accel with { OutfielderAccelMps2 = 0.0 };
        var f = Center();

        double Penalty(double meters)
        {
            var target = CenterFieldSpot + new Vector3D(meters, 0, 0);
            return FieldingResolver.ReachTime(f, target, accel) - FieldingResolver.ReachTime(f, target, none);
        }

        var v = f.Attributes.SprintSpeedMps;
        Assert.Equal(v / (2.0 * accel.OutfielderAccelMps2), Penalty(30.0), 6); // 立ち上がり距離（約4.4m）の先は一定
        Assert.True(Penalty(2.0) < Penalty(10.0));                             // 立ち上がり中はまだ伸びている
        var shareShort = Penalty(10.0) / FieldingResolver.ReachTime(f, CenterFieldSpot + new Vector3D(10.0, 0, 0), none);
        var shareLong = Penalty(30.0) / FieldingResolver.ReachTime(f, CenterFieldSpot + new Vector3D(30.0, 0, 0), none);
        Assert.True(shareShort > shareLong * 1.5, $"short {shareShort:F3} long {shareLong:F3}");
    }

    /// <summary>背走の割引は後ろへ走るときだけ効く（前と横は変わらない）。</summary>
    [Fact]
    public void ReachTime_BackFactor_OnlySlowsRunsAwayFromHome()
    {
        var slowBack = new FieldingCoefficients { OutfielderBackSpeedFactor = 0.8 };
        var neutral = slowBack with { OutfielderBackSpeedFactor = 1.0 };
        var f = Center();
        var back = CenterFieldSpot + new Vector3D(0, 0, 15.0);
        var front = CenterFieldSpot + new Vector3D(0, 0, -15.0);
        var side = CenterFieldSpot + new Vector3D(15.0, 0, 0);

        Assert.True(FieldingResolver.ReachTime(f, back, slowBack) > FieldingResolver.ReachTime(f, back, neutral) + 0.3);
        Assert.Equal(FieldingResolver.ReachTime(f, front, neutral), FieldingResolver.ReachTime(f, front, slowBack), 9);
        Assert.Equal(FieldingResolver.ReachTime(f, side, neutral), FieldingResolver.ReachTime(f, side, slowBack), 9);
    }

    /// <summary>内野手（飛球の捕球も含む）と外野の打球回収には加速を掛けない＝旧式のまま。</summary>
    [Fact]
    public void ReachTime_InfielderAndRetrieval_Unchanged()
    {
        var c = new FieldingCoefficients { OutfielderAccelMps2 = 3.0, OutfielderBackSpeedFactor = 0.5 };
        var none = c with { OutfielderAccelMps2 = 0.0, OutfielderBackSpeedFactor = 1.0 };
        var ss = new Fielder(FieldPosition.Shortstop, new Vector3D(-9.0, 0, 40.0), new FielderAttributes());
        var target = new Vector3D(-15.0, 0, 50.0);
        Assert.Equal(FieldingResolver.ReachTime(ss, target, none), FieldingResolver.ReachTime(ss, target, c), 9);

        var cf = Center();
        var gap = CenterFieldSpot + new Vector3D(20.0, 0, 10.0);
        Assert.Equal(
            FieldingResolver.ReachTime(cf, gap, none, airCatch: false),
            FieldingResolver.ReachTime(cf, gap, c, airCatch: false), 9);
        Assert.True(FieldingResolver.ReachTime(cf, gap, c) > FieldingResolver.ReachTime(cf, gap, c, airCatch: false));
    }

    /// <summary>
    /// 走力の効きは残る: 同じ距離なら速い外野手ほど早く着く（加速の式でもトップスピードが走力で決まる）。
    /// </summary>
    [Fact]
    public void ReachTime_FasterOutfielderArrivesEarlier()
    {
        var c = new FieldingCoefficients();
        var target = CenterFieldSpot + new Vector3D(18.0, 0, 0);
        Assert.True(FieldingResolver.ReachTime(Center(speed: 80), target, c)
                    < FieldingResolver.ReachTime(Center(speed: 20), target, c) - 0.3);
    }
}
