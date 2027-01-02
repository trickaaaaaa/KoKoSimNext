using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Fielding;

/// <summary>
/// 塁打数を「着地距離のしきい値」ではなく幾何と走力から決めることの検証（Issue #24）。
/// 同じ打球でも落ちる場所（ギャップ／野手の正面）と打者の走力で塁打数が変わることを固定条件で確認する。
/// </summary>
public sealed class ExtraBaseResolverTests
{
    private static readonly Aerodynamics Aero = new();
    private static readonly FieldGeometry Field = new();
    // OutfieldFumbleBaseProb=0: このファイルは塁打数の幾何・時間だけを見る（issue #811 の外野ファンブル
    // ロールは別ファイル FumbleErrorTests.cs で検証する）。
    private static readonly FieldingCoefficients Coeff = new() { ErrorBaseProb = 0, OutfieldFumbleBaseProb = 0 };

    // 標準守備位置: 左翼 −28.0°, 中堅 0°, 右翼 +28.0°（FieldGeometry.StandardAlignment）。
    private const double AtLeftFielderDeg = -28.0;
    private const double LeftCenterGapDeg = -14.0;

    // 打球の初速 45.5m/s（issue #2131: 打球の抗力 1.2 倍で 43m/s は間を抜けても単打になった。45〜46 で前提が成り立つ中央）。
    private static BattedBallResult Resolve(
        double bearingDeg, double exitMps = 45.5, double launchDeg = 8.0,
        BatterAttributes? batter = null, ulong seed = 12345)
        => FieldingResolver.Resolve(
            new BattedBall { ExitVelocityMps = exitMps, LaunchAngleDeg = launchDeg, BearingDeg = bearingDeg },
            Field, Aero, batter ?? BatterAttributes.LeagueAverage,
            Field.StandardAlignment(), Coeff, new Xoshiro256Random(seed));

    [Fact]
    public void SameCarry_GapFalls_ForExtraBase_ButStraightAtFielder_StaysSingle()
    {
        // 方位角だけが違う同一打球（＝着地距離は同じ）。着地距離しきい値の実装では両者が必ず同じ結果になる。
        // 長打になる境目の初速は、外野手の脚や転がりで動く＝1つの初速に頼らず、範囲で見る（issue #3680）。
        var extra = 0;
        for (var ev = 44.0; ev <= 49.0; ev += 0.5)
        {
            var gap = Resolve(LeftCenterGapDeg, ev);
            var atFielder = Resolve(AtLeftFielderDeg, ev);
            Assert.True(Bases(gap) >= Bases(atFielder), $"初速{ev}: 間 {gap} が正面 {atFielder} を下回った");
            if (Bases(gap) >= 2 && atFielder == BattedBallResult.Single) extra++;
        }
        Assert.True(extra >= 1, "同じ飛距離なのに、間を抜けても正面でも塁打数が変わらない");
    }

    [Fact]
    public void FasterBatter_TakesAtLeastAsManyBases()
    {
        // 走力が効く境目の初速は、転がりの減速や外野手の脚で動く＝1つの打球に頼らず、間を抜ける初速の範囲で見る（issue #3680）。
        var more = 0;
        for (var ev = 43.0; ev <= 50.0; ev += 0.5)
        {
            var slow = Resolve(LeftCenterGapDeg, ev, batter: new BatterAttributes { Speed = 20 });
            var fast = Resolve(LeftCenterGapDeg, ev, batter: new BatterAttributes { Speed = 95 });
            Assert.True(Bases(fast) >= Bases(slow), $"初速{ev}: 俊足 {fast} が鈍足 {slow} を下回った");
            if (Bases(fast) > Bases(slow)) more++;
        }
        Assert.True(more > 0, "走力が塁打数に効いていない");
    }

    [Fact]
    public void HitResult_DoesNotConsumeRandomness()
    {
        // 安打の塁打数は幾何と時間だけで決まる（乱数を引かない）＝どのシードでも同じ結果。
        var expected = Resolve(LeftCenterGapDeg, seed: 1);
        for (ulong seed = 2; seed < 40; seed++)
        {
            Assert.Equal(expected, Resolve(LeftCenterGapDeg, seed: seed));
        }
    }

    [Fact]
    public void FlatLandingRollsFartherThanSteepLanding()
    {
        // 同じ着地速度の大きさでも、水平に近い打球は滑って伸び、真上から落ちる打球は失速して死ぬ。
        var landing = new Vector3D(0, 0, 60);
        var flat = ExtraBaseResolver.ComputeRoll(landing, new Vector3D(0, -6, 28), 2.0, 118.0, Coeff);
        var steep = ExtraBaseResolver.ComputeRoll(landing, new Vector3D(0, -28, 6), 4.5, 118.0, Coeff);

        Assert.True(flat.RollDistanceM > steep.RollDistanceM * 3,
            $"ライナー {flat.RollDistanceM:F1}m / 大飛球 {steep.RollDistanceM:F1}m");
    }

    [Fact]
    public void RollStopsAtFence()
    {
        var landing = new Vector3D(0, 0, 100);
        var roll = ExtraBaseResolver.ComputeRoll(landing, new Vector3D(0, -4, 35), 2.5, 118.0, Coeff);

        Assert.True(roll.ReachedFence);
        Assert.Equal(118.0, roll.StopPosition.Length, 3);
    }

    [Fact]
    public void RollPath_PositionIsMonotoneAndStopsAtStopPosition()
    {
        var roll = ExtraBaseResolver.ComputeRoll(
            new Vector3D(0, 0, 55), new Vector3D(0, -8, 30), 1.8, 118.0, Coeff);

        var prev = 0.0;
        for (var t = 1.8; t < 20.0; t += 0.25)
        {
            var d = roll.PositionAt(t).Length;
            Assert.True(d >= prev - 1e-9, $"t={t} で後退した");
            prev = d;
        }
        Assert.Equal(roll.StopPosition.Length, roll.PositionAt(30.0).Length, 6);
    }

    /// <summary>
    /// 二塁を狙う判断は、送球より0.1秒遅れまで（issue #3651・オーナー指摘「二塁までいけるんちゃうかという打球でも一塁ストップがある」）。
    /// 以前は三塁と共通の0.4秒の余裕が要り、送球より早く着ける打球でも一塁で止まっていた。三塁を狙う判断は変えない。
    /// </summary>
    [Fact]
    public void BatterGoesForSecond_WheneverHeCanBeatTheTag_ButThirdIsUnchanged()
    {
        Assert.Equal(-0.10, Coeff.SecondBaseMarginSeconds);
        Assert.Equal(0.05, Coeff.ExtraBaseMarginSeconds);   // issue #3680: 0.40→0.05（外野手の脚を実際に近づけたうえで、三塁打の数を保つ）
        var path = ExtraBaseResolver.ComputeRoll(new Vector3D(20, 0, 72), new Vector3D(4, -8, 26), 2.0, 118.0, Coeff);
        var retriever = Field.StandardAlignment().First(f => f.Position == FieldPosition.CenterField);

        // 一塁までの秒を延ばしていって、その塁を諦める境目の秒
        double Slowest(FieldingCoefficients c, BattedBallResult atLeast)
        {
            var last = double.NaN;
            for (var t = 1.0; t < 9.0; t += 0.005)
                if (Bases(ExtraBaseResolver.ResolveBases(path, retriever, 5.0, Field, BatterAttributes.LeagueAverage, t, c)) >= Bases(atLeast)) last = t;
            return last;
        }

        var old = Coeff with { SecondBaseMarginSeconds = 0.40 };
        Assert.Equal(0.50, Slowest(Coeff, BattedBallResult.Double) - Slowest(old, BattedBallResult.Double), 2);
        Assert.Equal(Slowest(old, BattedBallResult.Triple), Slowest(Coeff, BattedBallResult.Triple), 6);
    }

    private static int Bases(BattedBallResult r) => r switch
    {
        BattedBallResult.Single => 1,
        BattedBallResult.Double => 2,
        BattedBallResult.Triple => 3,
        _ => 0,
    };
}
