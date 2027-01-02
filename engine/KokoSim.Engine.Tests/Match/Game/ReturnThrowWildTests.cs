using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 二塁・三塁走者への戻し送球の悪送球（issue #2327 A3・設計書14 §P1-6c）。飛び出した走者を刺しにいった送球が抜けたら、
/// 走者は戻った塁に生き、次の塁が空いていれば1つ進む（三塁走者は生還）。進めたときだけ送球した野手に失策が付く。
/// 判定に乱数を足さない（勝負に使った逸れで決める）。
/// </summary>
public sealed class ReturnThrowWildTests
{
    private static readonly FieldGeometry Field = new();

    /// <summary>浅い外野フライ（中堅手が捕る・40m・2.2秒）。盗塁で走っていた走者が勝負になる距離。</summary>
    private static HomePlayContext ShallowFly()
        => new(Field,
            new HomePlaySituation(new Vector3D(0, 0, 40), 2.2, new Player { ArmStrength = 70 }.ToFielder().ThrowSpeedMps),
            new TacticsCoefficients(), 0.5, DefenseDepth.Normal, IsFly: true, FielderRole: FieldPosition.CenterField);

    private static readonly BaserunningCoefficients AlwaysWild =
        new() { DoubledOffThrowErrorBaseProb = 1.0, WildThrowAccuracySlope = 0.0 };

    [Fact]
    public void SecondBaseRunner_WildReturn_TakesThird_FielderCharged()
    {
        var rng = new Xoshiro256Random(31);
        for (var i = 0; i < 100; i++)
        {
            var r2 = new Player { Name = "R2", Speed = 40 };
            var bases = new BaseState { Second = r2 };
            var (runs, extraOuts, _, _, _, moves) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.InPlayOut, new Player(), 0, AlwaysWild, rng,
                collectMoves: true, ShallowFly(), r2StealBreak: true);
            var w = Assert.Single(moves, m => ReferenceEquals(m.Runner, r2));
            Assert.Equal(FieldPosition.CenterField, w.WildThrowBy);
            Assert.Equal((2, 3), (w.FromBase, w.ToBase));
            Assert.False(w.Out);
            Assert.NotNull(w.DoubledOffThrowArriveSeconds);
            Assert.True(TimelineBuilder.IsWildReturnThrow(w));
            Assert.Equal(0, runs);
            Assert.Equal(0, extraOuts);
            Assert.Same(r2, bases.Third);
            Assert.Null(bases.Second);
        }
    }

    [Fact]
    public void ThirdBaseRunner_WildReturn_Scores()
    {
        var rng = new Xoshiro256Random(32);
        for (var i = 0; i < 100; i++)
        {
            var r3 = new Player { Name = "R3", Speed = 40 };
            var bases = new BaseState { Third = r3 };
            var (runs, extraOuts, _, _, _, moves) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.InPlayOut, new Player(), 0, AlwaysWild, rng,
                collectMoves: true, ShallowFly(), r3StealBreak: true);
            var w = Assert.Single(moves, m => ReferenceEquals(m.Runner, r3));
            Assert.Equal(FieldPosition.CenterField, w.WildThrowBy);
            Assert.Equal((3, 4), (w.FromBase, w.ToBase));
            Assert.Equal(1, runs);
            Assert.Equal(0, extraOuts);
            Assert.Null(bases.Third);
        }
    }

    [Fact]
    public void SecondBaseRunner_WildReturn_NextBaseTaken_StaysWithoutAnError()
    {
        var rng = new Xoshiro256Random(33);
        for (var i = 0; i < 100; i++)
        {
            var r2 = new Player { Name = "R2", Speed = 40 };
            var r3 = new Player { Name = "R3", Speed = 40 };
            var bases = new BaseState { Second = r2, Third = r3 };
            var (_, extraOuts, _, _, _, moves) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.InPlayOut, new Player(), 0, AlwaysWild, rng,
                collectMoves: true, ShallowFly(), r2StealBreak: true);
            var m2 = Assert.Single(moves, m => ReferenceEquals(m.Runner, r2));
            Assert.Equal((2, 2), (m2.FromBase, m2.ToBase));
            Assert.False(m2.Out);
            Assert.Null(m2.WildThrowBy);
            Assert.Equal(0, extraOuts);
            Assert.Same(r2, bases.Second);
        }
    }

    [Fact]
    public void WildReturn_RunnersBehindAlsoMoveUpOneBase()
    {
        // 判断事項③A「その塁の走者と後ろの走者が1つずつ」（issue #2360）: 三塁走者への戻し送球が抜けたら、
        // 三塁走者は生還し、二塁・一塁の走者も1つずつ進む（後ろの走者は送球に関係なく塁に居た）。
        var rng = new Xoshiro256Random(36);
        for (var i = 0; i < 100; i++)
        {
            var r1 = new Player { Name = "R1", Speed = 40 };
            var r2 = new Player { Name = "R2", Speed = 40 };
            var r3 = new Player { Name = "R3", Speed = 40 };
            var bases = new BaseState { First = r1, Second = r2, Third = r3 };
            var (runs, extraOuts, _, _, _, moves) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.InPlayOut, new Player(), 0, AlwaysWild, rng,
                collectMoves: true, ShallowFly(), r3StealBreak: true);
            var w = Assert.Single(moves, m => ReferenceEquals(m.Runner, r3) && m.WildThrowBy is not null);
            Assert.Equal((3, 4), (w.FromBase, w.ToBase));
            Assert.Equal(1, runs);
            Assert.Equal(0, extraOuts);
            Assert.Same(r2, bases.Third);
            Assert.Same(r1, bases.Second);
            Assert.Null(bases.First);
            // 後ろの走者の move は押し上げの印つき（悪送球が無かった場合の塁＝元の塁）
            var m2 = Assert.Single(moves, m => ReferenceEquals(m.Runner, r2));
            Assert.True(m2.PushedByThrowError);
            Assert.Equal(2, m2.WithoutErrorBase);
            var m1 = Assert.Single(moves, m => ReferenceEquals(m.Runner, r1));
            Assert.Equal(1, m1.WithoutErrorBase);
        }
    }

    [Fact]
    public void WildReturn_RunnersBehind_SameBasesWithoutCollectingMoves()
    {
        // 走者の動きを集めない呼び出し（統計の試合）でも、塁は同じに進む
        var a = new Xoshiro256Random(37);
        var b = new Xoshiro256Random(37);
        for (var i = 0; i < 50; i++)
        {
            Player r1 = new() { Name = "R1", Speed = 40 }, r2 = new() { Name = "R2", Speed = 40 }, r3 = new() { Name = "R3", Speed = 40 };
            var withMoves = new BaseState { First = r1, Second = r2, Third = r3 };
            var without = new BaseState { First = r1, Second = r2, Third = r3 };
            BaserunningModel.ApplyDetailed(withMoves, PlateAppearanceResult.InPlayOut, new Player(), 0, AlwaysWild, a,
                collectMoves: true, ShallowFly(), r3StealBreak: true);
            BaserunningModel.ApplyDetailed(without, PlateAppearanceResult.InPlayOut, new Player(), 0, AlwaysWild, b,
                collectMoves: false, ShallowFly(), r3StealBreak: true);
            Assert.Equal((withMoves.First, withMoves.Second, withMoves.Third), (without.First, without.Second, without.Third));
        }
    }

    [Fact]
    public void NoWildReturn_WhenProbabilityIsZero()
    {
        var c = new BaserunningCoefficients { DoubledOffThrowErrorBaseProb = 0.0 };
        var rng = new Xoshiro256Random(34);
        for (var i = 0; i < 200; i++)
        {
            var bases = new BaseState { Second = new Player { Speed = 40 }, Third = new Player { Speed = 40 } };
            var (_, _, _, _, _, moves) = BaserunningModel.ApplyDetailed(
                bases, PlateAppearanceResult.InPlayOut, new Player(), 0, c, rng,
                collectMoves: true, ShallowFly(), r3StealBreak: true);
            Assert.DoesNotContain(moves, m => m.WildThrowBy is not null);
        }
    }

    [Fact]
    public void WildReturn_SameRandomDraws_AsAContestedReturn()
    {
        // 悪送球の判定は勝負に使った逸れで決める＝乱数を足さない。悪送球の有無で後ろの乱数列がずれない。
        var a = new Xoshiro256Random(35);
        var b = new Xoshiro256Random(35);
        var off = new BaserunningCoefficients { DoubledOffThrowErrorBaseProb = 0.0 };
        for (var i = 0; i < 50; i++)
        {
            BaserunningModel.ApplyDetailed(new BaseState { Second = new Player { Speed = 40 } },
                PlateAppearanceResult.InPlayOut, new Player(), 0, AlwaysWild, a, collectMoves: true, ShallowFly(), r2StealBreak: true);
            BaserunningModel.ApplyDetailed(new BaseState { Second = new Player { Speed = 40 } },
                PlateAppearanceResult.InPlayOut, new Player(), 0, off, b, collectMoves: true, ShallowFly(), r2StealBreak: true);
        }
        Assert.Equal(a.NextDouble(), b.NextDouble());
    }

    [Fact]
    public void GameRecords_RunsOnWildReturns_AreNeitherSacFliesNorRbi_AndErrorsMatch()
    {
        // 戻し送球の悪送球を多めにした試合で、チーム計と個人の失策が一致し、試合が最後まで回る。
        var c = new BaserunningCoefficients { DoubledOffThrowErrorBaseProb = 0.6 };
        var wildRuns = 0;
        for (ulong seed = 1; seed <= 200; seed++)
        {
            var r = AnalyticsObservationTests.Play(seed, ctx => ctx with { Baserunning = c });
            Assert.Equal(r.AwayErrors, r.AwayFielding.Sum(l => l.Errors));
            Assert.Equal(r.HomeErrors, r.HomeFielding.Sum(l => l.Errors));
            foreach (var e in r.Log.Where(e => e.RunsScored > e.Rbi && e.Result == PlateAppearanceResult.InPlayOut))
            {
                wildRuns++;
                // 悪送球で還った点は打点にならない。還った点がすべて悪送球ぶんなら犠飛でもない。
                if (e.Rbi == 0) Assert.False(e.IsSacFly, $"seed={seed} 悪送球だけで入った点が犠飛になっている");
            }
        }
        // 実測 12件（シード1〜200。めずらしい場面なので、100試合だと判定が少し変わるだけで2〜7件とぶれる）。下限は実測の半分以下。
        Assert.True(wildRuns >= 5, $"悪送球で生還した打席 {wildRuns} 件（検査が空振り）");
    }
}
