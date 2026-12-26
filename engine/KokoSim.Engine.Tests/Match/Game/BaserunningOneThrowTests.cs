using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 1打球の送球は1本（design-12 §3.5）と、本塁へ投げた場面の打者の扱い（issue #1240）。
/// 本塁へ投げたら打者は野選で一塁セーフ（本塁で刺したときだけ捕手の一塁転送と競う）。
/// </summary>
public sealed class BaserunningOneThrowTests
{
    private static readonly BaserunningCoefficients C = new();
    private static readonly FieldGeometry Field = new();
    private static readonly Player Fast = new() { Speed = 85, Baserunning = 80 };

    private static HomePlayContext InfieldIn(
        double? batterToFirst = 4.3, FieldPosition? role = null, double aggression = 0.9)
        => new(Field,
            new HomePlaySituation(new Vector3D(0, 0, 35), 1.3, new Player { ArmStrength = 50 }.ToFielder().ThrowSpeedMps),
            new TacticsCoefficients(), aggression, DefenseDepth.In, IsFly: false,
            ThrowArriveSeconds: 2.0, BatterToFirstSeconds: batterToFirst, FielderRole: role);

    private static HomePlayContext Fly(double distanceM, double fieldedAt, int arm)
        => new(Field,
            new HomePlaySituation(new Vector3D(0, 0, distanceM), fieldedAt, new Player { ArmStrength = arm }.ToFielder().ThrowSpeedMps),
            new TacticsCoefficients(), 0.9, DefenseDepth.Normal, IsFly: true);

    [Fact]
    public void InfieldIn_SafeAtHome_BatterReachesFirstOnFieldersChoice()
    {
        var rng = new Xoshiro256Random(11);
        var batter = new Player();
        var safe = 0;
        for (var i = 0; i < 2000; i++)
        {
            var bases = new BaseState { Third = Fast };
            var (runs, extraOuts, _, fc, _, moves) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.InPlayOut, batter, 0, C, rng, collectMoves: true, InfieldIn());
            if (runs == 0) continue;
            safe++;
            Assert.True(fc, "本塁へ投げてセーフ＝打者は野選で生きる");
            Assert.Equal(0, extraOuts);
            // 本塁への送球が逸れて還った打席は、打者も二塁まで進む（issue #2360・判断事項③A）。それ以外は一塁。
            // この文脈は処理した野手を持たない＝悪送球でも move に送球者の印が付かないので、打者の居る塁で見る。
            var batterBase = ReferenceEquals(bases.Second, batter) ? 2 : 1;
            Assert.Same(batter, batterBase == 2 ? bases.Second : bases.First);
            Assert.Single(moves, m => ReferenceEquals(m.Runner, batter));
            Assert.Contains(moves, m => ReferenceEquals(m.Runner, batter) && m.FromBase == 0 && m.ToBase == batterBase && !m.Out);
        }
        Assert.True(safe > 0, "一度も生還しない");
    }

    [Fact]
    public void InfieldIn_OutAtHome_BatterOnlyOutIfRelayCatchesHim()
    {
        var rng = new Xoshiro256Random(12);
        int out0 = 0, batterSafe = 0, batterOut = 0;
        for (var i = 0; i < 4000; i++)
        {
            var bases = new BaseState { Third = Fast };
            var (runs, extraOuts, _, fc, _, moves) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.InPlayOut, new Player(), 0, C, rng, collectMoves: true, InfieldIn());
            if (!moves.Any(m => m is { FromBase: 3, ToBase: 4, Out: true })) continue;
            out0++;
            Assert.Equal(0, runs);
            Assert.Equal(1, extraOuts);
            // 捕手の一塁転送を描く目印／間に合わず投げない目印（タッチは走者が着いてから＝issue #2573）
            Assert.Contains(moves, m => m.HomeForceRelay || m.HomeRelaySkipped);
            if (fc) batterSafe++; else batterOut++;
        }
        Assert.True(out0 > 0, "本塁憤死が一度も出ない");
        // タッチで刺したあとの転送は走者の到着から始まる＝平均的な脚の打者はほぼ必ず間に合う（issue #2573）。
        Assert.True(batterSafe > 0 && batterOut <= out0 * 0.05, $"タッチの後に打者もアウトが多い: safe={batterSafe} out={batterOut}");
    }

    [Fact]
    public void InfieldIn_R2R3_SafeAtHome_SecondRunnerAdvancesWithoutASecondThrow()
    {
        var rng = new Xoshiro256Random(13);
        var r2 = new Player { Speed = 50 };
        var sent = 0;
        for (var i = 0; i < 2000; i++)
        {
            var bases = new BaseState { Second = r2, Third = Fast };
            var (runs, extraOuts, _, _, _, moves) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.InPlayOut, new Player(), 0, C, rng, collectMoves: true, InfieldIn());
            if (runs == 0) continue;
            sent++;
            Assert.Equal(0, extraOuts);
            Assert.DoesNotContain(moves, m => m.Out);
            Assert.Same(r2, bases.Third);
        }
        Assert.True(sent > 0, "一度も生還しない");
    }

    [Theory]
    [InlineData(70.0, 3.2, 50)]
    [InlineData(85.0, 3.8, 50)]
    [InlineData(95.0, 4.5, 50)]
    [InlineData(95.0, 3.6, 70)]
    [InlineData(110.0, 4.2, 80)]
    public void SacFly_R2R3_ScoringThrowIsTheOnlyThrow_NoThirdOutAfterTheRun(double distanceM, double fieldedAt, int arm)
    {
        var rng = new Xoshiro256Random(14);
        var r2 = new Player { Speed = 60 };
        var scored = 0;
        for (var i = 0; i < 4000; i++)
        {
            var bases = new BaseState { Second = r2, Third = Fast };
            var (runs, extraOuts, _, _, _, _) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.InPlayOut, new Player(), 1, C, rng, collectMoves: true, Fly(distanceM, fieldedAt, arm));
            if (runs == 0) continue;
            scored++;
            Assert.Equal(0, extraOuts); // 得点した打球で別の走者がもう1本の送球で刺されて3アウト目＝送球2本
        }
        Assert.True(scored > 0, "一度も生還しない");
    }

    // 安打で本塁へ投げてセーフだった打球は、もう三塁へは投げられない（issue #1257）。
    // 修正前は本塁セーフで送球使用済みにならず、後続の一塁走者の三塁レースが2本目の送球として走り、
    // 2アウトでは3アウト目の後の得点が残った（runs=1 かつ三塁で憤死）。
    [Theory]
    [InlineData(34.0, 70.0, 3.0, 70)]
    [InlineData(20.0, 55.0, 2.4, 60)]
    [InlineData(-10.0, 80.0, 3.4, 50)]
    [InlineData(40.0, 78.0, 3.6, 40)]
    public void Single_HomeThrowSafe_NoSecondThrowToThird(double x, double z, double fieldedAt, int arm)
    {
        var home = new HomePlayContext(Field,
            new HomePlaySituation(new Vector3D(x, 0, z), fieldedAt, new Player { ArmStrength = arm }.ToFielder().ThrowSpeedMps),
            new TacticsCoefficients(), 0.9, DefenseDepth.Normal, IsFly: false);
        var rng = new Xoshiro256Random(21);
        var scoredWithThirdAttempt = 0;
        foreach (var outs in new[] { 0, 1, 2 })
        {
            for (var i = 0; i < 4000; i++)
            {
                var r1 = new Player { Speed = 50, Baserunning = 50 };
                var bases = new BaseState { First = r1, Second = new Player { Speed = 70, Baserunning = 60 } };
                var (runs, _, _, _, _, moves) = BaserunningModel.ApplyDetailed(
                    bases, PlateAppearanceResult.Single, new Player(), outs, C, rng, collectMoves: true, home);
                if (runs == 0) continue;
                scoredWithThirdAttempt++;
                Assert.False(moves.Any(m => m is { ToBase: 3, Out: true }),
                    $"本塁へ投げて生還した打球で三塁へも投げて刺した（outs={outs}, runs={runs}）");
            }
        }
        Assert.True(scoredWithThirdAttempt > 0, "一度も生還しない");
    }

    [Fact]
    public void Single_R1R3_ThirdRunnerSafeAtHome_FirstRunnerDoesNotRaceToThird()
    {
        var home = new HomePlayContext(Field,
            new HomePlaySituation(new Vector3D(34, 0, 70), 3.0, new Player { ArmStrength = 70 }.ToFielder().ThrowSpeedMps),
            new TacticsCoefficients(), 0.9, DefenseDepth.Normal, IsFly: false);
        var rng = new Xoshiro256Random(22);
        var scored = 0;
        for (var i = 0; i < 6000; i++)
        {
            var bases = new BaseState { First = new Player { Speed = 45, Baserunning = 50 }, Third = Fast };
            var (runs, _, _, _, _, moves) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.Single, new Player(), 2, C, rng, collectMoves: true, home);
            if (runs == 0) continue;
            scored++;
            Assert.DoesNotContain(moves, m => m is { FromBase: 1, ToBase: 3, Out: true });
        }
        Assert.True(scored > 0, "一度も生還しない");
    }

    [Fact]
    public void InfieldIn_R1R3_FirstBaseman_DoesNotTagSecondThenRaceHome()
    {
        // 一塁ベース直上の一塁ゴロ（一塁自己フォース→二塁タッチの最良条件＝DoublePlayRaceTests と同じ）。
        // 前進守備で三塁走者がいるなら本塁の勝負が続く＝二塁のタッチ失敗のあとにもう1本投げることになるので選ばない。
        // 二塁タッチ側の固定オーバーヘッドは現行係数だと標準の二塁封殺より重く最良条件でも選ばれない
        // （issue #1273・DoublePlayRaceTests.FirstBaseTag_EvenAtBestCaseGeometry_NeverBeatsSecondForce）ため、
        // この検査自体（通常守備なら代替が選ばれる対照）はオーバーヘッドだけを軽くした係数で経路を強制的に通す。
        var altFriendly = C with
        {
            DoublePlaySelfForceRelayTransferSeconds = 0.0, SecondTagSeconds = 0.10, SecondTagSuccessBias = 0.0,
        };
        var rng = new Xoshiro256Random(15);
        HomePlayContext Ctx(DefenseDepth depth) => new(Field,
            new HomePlaySituation(new Vector3D(19.4, 0, 19.4), 1.3, new Player { ArmStrength = 55 }.ToFielder().ThrowSpeedMps),
            new TacticsCoefficients(), 0.9, depth, IsFly: false,
            ThrowArriveSeconds: 2.0, BatterToFirstSeconds: 4.60, FielderRole: FieldPosition.FirstBase);
        int tagsNormal = 0;
        for (var i = 0; i < 2000; i++)
        {
            var r1 = new Player { Speed = 50, Baserunning = 50 };
            var inBases = new BaseState { First = r1, Third = Fast };
            var (_, _, _, _, _, inMoves) = BaserunningModel.ApplyDetailed(
                inBases, PlateAppearanceResult.InPlayOut, new Player(), 0, altFriendly, rng, collectMoves: true, Ctx(DefenseDepth.In));
            Assert.DoesNotContain(inMoves, m => m.FirstBaseSelfForceTag);

            var nBases = new BaseState { First = r1, Third = Fast };
            var (_, _, _, _, _, nMoves) = BaserunningModel.ApplyDetailed(
                nBases, PlateAppearanceResult.InPlayOut, new Player(), 0, altFriendly, rng, collectMoves: true, Ctx(DefenseDepth.Normal));
            if (nMoves.Any(m => m.FirstBaseSelfForceTag)) tagsNormal++;
        }
        Assert.True(tagsNormal > 0, "対照（通常守備）で一塁自己フォース代替が選ばれていない＝この検査が空振り");
    }

    [Fact]
    public void NormalDepth_R1R3_FirstBaseTagFails_BatterStaysOut_OneThrow()
    {
        // 一・三塁・通常守備の一塁ベース直上の一塁ゴロ（issue #2618）。一塁を踏む→二塁のタッチに失敗、のあとに
        // 本塁へもう1本投げてはいけない（通常守備の本塁の勝負・#1788）。投げるとセーフで打者が野選として一塁に戻っていた。
        // 送球は二塁の1本で使い切った＝三塁走者は勝負なしで還り、打者はアウトのまま。現行係数のまま。
        var rng = new Xoshiro256Random(2618);
        var home = new HomePlayContext(Field,
            new HomePlaySituation(new Vector3D(19.4, 0, 19.4), 1.3, new Player { ArmStrength = 55 }.ToFielder().ThrowSpeedMps),
            new TacticsCoefficients(), 0.9, DefenseDepth.Normal, IsFly: false,
            ThrowArriveSeconds: 2.0, BatterToFirstSeconds: 4.60, FielderRole: FieldPosition.FirstBase);
        int failed = 0, tagOuts = 0;
        for (var i = 0; i < 2000; i++)
        {
            var batter = new Player();
            var r1 = new Player { Speed = 50, Baserunning = 50 };
            var r3 = new Player { Speed = 50, Baserunning = 50 };
            var bases = new BaseState { First = r1, Third = r3 };
            var (runs, extraOuts, _, batterSafeOnFc, _, moves) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.InPlayOut, batter, 0, C, rng, collectMoves: true, home);
            var tag = moves.SingleOrDefault(m => m.FirstBaseSelfForceTag);
            Assert.NotNull(tag); // この打球では 3-6 が選ばれる（選ばれないと検査が空振り）
            Assert.False(batterSafeOnFc, "一塁を踏んでアウトにした打者が一塁に戻っている");
            Assert.NotSame(batter, bases.First);
            Assert.DoesNotContain(moves, m => ReferenceEquals(m.Runner, batter));
            // 本塁への送球は無い（三塁走者の move は勝負なし＝逸れも際どさも持たない生還）。
            var home3 = Assert.Single(moves, m => ReferenceEquals(m.Runner, r3));
            Assert.False(home3.Out);
            Assert.Equal(4, home3.ToBase);
            Assert.Null(home3.ThrowScatter);
            Assert.Equal(1, runs);
            if (tag!.Out) { tagOuts++; Assert.Equal(1, extraOuts); }
            else
            {
                failed++;
                Assert.Equal(0, extraOuts);
                Assert.Same(r1, bases.Second);
            }
        }
        Assert.True(failed > 0 && tagOuts > 0, $"タッチの成功と失敗が両方出るはず（成功 {tagOuts}・失敗 {failed}）");
    }
}
