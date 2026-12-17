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
/// 併殺の転送（二塁→一塁）と戻し送球の悪送球（issue #2327 A2）。二塁の封殺は成立のまま、打者は一塁に生きて二塁が空いていれば
/// 二塁へ進み（判断事項③A）、失策は転送したピボットに付く。
/// </summary>
public sealed class InfieldWildThrowErrorTests
{
    private static readonly FieldGeometry Field = new();

    // 遊撃手の正面のゴロ（併殺コース）。打者の一塁到達は遅め＝併殺を狙う。
    private static HomePlayContext ShortstopGrounder()
        => new(Field, new HomePlaySituation(new Vector3D(-12, 0, 34), 1.2, new Player { ArmStrength = 60 }.ToFielder().ThrowSpeedMps),
            new TacticsCoefficients(), 0.5, DefenseDepth.Normal, IsFly: false,
            ThrowArriveSeconds: null, BatterToFirstSeconds: 4.8, FielderRole: FieldPosition.Shortstop);

    [Fact]
    public void WildPivot_ForceStands_BatterTakesSecond_PivotCharged()
    {
        var c = new BaserunningCoefficients { DoublePlayPivotThrowErrorBaseProb = 1.0, WildThrowAccuracySlope = 0.0 };
        var rng = new Xoshiro256Random(21);
        var wild = 0;
        for (var i = 0; i < 300; i++)
        {
            var r1 = new Player { Name = "R1", Speed = 30, Baserunning = 30 };
            var batter = new Player { Name = "B", Speed = 30 };
            var bases = new BaseState { First = r1 };
            var (_, extraOuts, _, batterSafeOnFc, _, moves) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.InPlayOut, batter, 0, c, rng, collectMoves: true, ShortstopGrounder());
            if (moves.FirstOrDefault(m => ReferenceEquals(m.Runner, batter) && m.WildThrowBy is not null) is not { } w) continue;
            wild++;
            Assert.Equal(FieldPosition.SecondBase, w.WildThrowBy); // 遊撃手が捕った＝二塁手がピボット
            Assert.Equal(2, w.ToBase);
            Assert.True(batterSafeOnFc);
            Assert.Equal(1, extraOuts); // 二塁の封殺は成立
            Assert.Contains(moves, m => ReferenceEquals(m.Runner, r1) && m.Out && m.Force);
            Assert.Same(batter, bases.Second);
            Assert.Null(bases.First);
        }
        Assert.True(wild > 50, $"転送の悪送球が出ない（{wild}）");
    }

    [Fact]
    public void WildPivot_IsMoreLikely_WithAWildArmedPivot()
    {
        // 転送の逸れと悪送球はピボットに入った野手の送球精度で引く（issue #2360。以前は50の直書き＝誰が入っても同じ）
        int Wilds(int accuracy)
        {
            var c = new BaserunningCoefficients { DoublePlayPivotThrowErrorBaseProb = 0.05 };
            var rng = new Xoshiro256Random(23);
            var n = 0;
            for (var i = 0; i < 2000; i++)
            {
                var bases = new BaseState { First = new Player { Speed = 30, Baserunning = 30 } };
                var batter = new Player { Speed = 30 };
                var (_, _, _, _, _, moves) = BaserunningModel.ApplyDetailed(
                    bases, PlateAppearanceResult.InPlayOut, batter, 0, c, rng, collectMoves: true,
                    ShortstopGrounder() with { DoublePlayPivotThrowAccuracy = accuracy });
                if (moves.Any(m => ReferenceEquals(m.Runner, batter) && m.WildThrowBy is not null)) n++;
            }
            return n;
        }
        var wildArm = Wilds(10);
        var steady = Wilds(90);
        Assert.True(wildArm > steady * 2, $"精度10の悪送球 {wildArm} が精度90の {steady} より十分多くない");
    }

    [Fact]
    public void FinalThrowAccuracy_IsTheRelayMansOnARelay()
    {
        // 中継する経路なら塁へ投げるのは中継に入った野手（issue #2360）。近い送球は処理した野手が直接投げる
        var c = new BaserunningCoefficients();
        var arm = new Player { ArmStrength = 40 }.ToFielder().ThrowSpeedMps;
        var far = new HomePlaySituation(new Vector3D(0, 0, 95), 3.0, arm, ThrowerThrowAccuracy: 80, RelayThrowAccuracy: 20);
        var near = far with { BallFieldedPoint = new Vector3D(0, 0, 40) };
        Assert.Equal(20, HomePlayResolver.FinalThrowAccuracy(far, new Vector3D(0, 0, 0), c));
        Assert.Equal(80, HomePlayResolver.FinalThrowAccuracy(near, new Vector3D(0, 0, 0), c));
    }

    [Fact]
    public void NoWildPivot_WhenProbabilityIsZero()
    {
        var c = new BaserunningCoefficients { DoublePlayPivotThrowErrorBaseProb = 0.0, DoubledOffThrowErrorBaseProb = 0.0 };
        var rng = new Xoshiro256Random(22);
        for (var i = 0; i < 200; i++)
        {
            var bases = new BaseState { First = new Player() };
            var (_, _, _, _, _, moves) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.InPlayOut, new Player(), 0, c, rng, collectMoves: true, ShortstopGrounder());
            Assert.DoesNotContain(moves, m => m.WildThrowBy is not null);
        }
    }

    [Fact]
    public void GameErrors_MatchIndividualErrors_WithInfieldWildThrowsOn()
    {
        // 転送・戻し送球の悪送球を多めにした試合で、チーム計と個人の失策が一致し、走者は保存される（試合が最後まで回る）。
        var b = new BaserunningCoefficients { DoublePlayPivotThrowErrorBaseProb = 0.5, DoubledOffThrowErrorBaseProb = 0.5 };
        var wild = 0;
        for (ulong seed = 1; seed <= 20; seed++)
            wild += ErrorRecordChecks.AssertAgree(AnalyticsObservationTests.Play(seed, ctx => ctx with { Baserunning = b }));
        Assert.True(wild > 0, "20試合で併殺の転送・戻し送球の悪送球が1度も起きない（確かめになっていない）");
    }
}
