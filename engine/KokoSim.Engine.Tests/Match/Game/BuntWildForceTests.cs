using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 送りバントの封殺の送球の悪送球（issue #2327 A4・設計書14 §P1-6c）。前の走者を刺しにいった送球が抜けたら、
/// 全員生きてさらに1つずつ進む（打者は二塁まで）。記録は犠打＋送球した野手の失策。スクイズの送球には入れない。
/// </summary>
public sealed class BuntWildForceTests
{
    private static readonly FieldGeometry Field = new();
    private static readonly KokoSim.Engine.Match.Fielding.FieldingCoefficients FieldingCoeff = new();
    private static readonly IReadOnlyList<Fielder> Fielders = Field.StandardAlignment();
    private static readonly PitcherAttributes Pitcher = PitcherAttributes.LeagueAverage;

    /// <summary>投手前の強いバント＋前の走者を必ず狙う（撮影用の強制発動と同じ）。</summary>
    private static BaserunningCoefficients ForceAttempt(double wildProb)
        => ForcedOutcomes.Apply(new BaserunningCoefficients(), ForcedOutcome.BuntForceOutAtSecond)
            with { BuntForceThrowErrorBaseProb = wildProb, WildThrowAccuracySlope = 0.0 };

    private static BuntResult Resolve(BaserunningCoefficients c, IRandomSource rng, bool wild, Player? r1, Player? r2 = null, Player? r3 = null)
        => BuntResolver.Resolve(new Player { Bunt = 70 }, Pitcher, 0.0, 0.0, false, r1, r2, r3, Field, Fielders, FieldingCoeff, c, rng,
            out _, out _, wildForceThrows: wild);

    [Fact]
    public void WildForceThrow_ReplacesTheForcePlay_WhenProbabilityIsOne()
    {
        var c = ForceAttempt(1.0);
        var rng = new Xoshiro256Random(41);
        var wild = 0;
        for (var i = 0; i < 300; i++)
        {
            var r = Resolve(c, rng, wild: true, new Player { Speed = 50 });
            Assert.NotEqual(BuntResult.ForceOutAtSecond, r); // 狙った封殺は全部抜ける
            if (r == BuntResult.WildForceAtSecond) wild++;
        }
        Assert.True(wild > 100, $"二塁封殺の送球が抜けない（{wild}）");
    }

    [Fact]
    public void NoWildForceThrow_ForSqueezeOrWhenOff()
    {
        var rng = new Xoshiro256Random(42);
        for (var i = 0; i < 300; i++)
        {
            Assert.False(Resolve(ForceAttempt(1.0), rng, wild: false, new Player { Speed = 50 }).IsWildForce()); // スクイズ側（引数なし）
            Assert.False(Resolve(ForceAttempt(0.0), rng, wild: true, new Player { Speed = 50 }).IsWildForce());
        }
    }

    [Fact]
    public void WildForceThrow_DrawsNoExtraRandomNumbers()
    {
        var a = new Xoshiro256Random(43);
        var b = new Xoshiro256Random(43);
        for (var i = 0; i < 100; i++)
        {
            Resolve(ForceAttempt(1.0), a, wild: true, new Player { Speed = 50 });
            Resolve(ForceAttempt(0.0), b, wild: true, new Player { Speed = 50 });
        }
        Assert.Equal(a.NextDouble(), b.NextDouble());
    }

    [Fact]
    public void ApplyBuntWildForce_EveryoneTakesAnExtraBase()
    {
        var batter = new Player { Name = "B" };
        var r1 = new Player { Name = "R1" };
        var r2 = new Player { Name = "R2" };
        var r3 = new Player { Name = "R3" };
        var bases = new BaseState { First = r1, Second = r2, Third = r3 };
        var scorers = BaserunningModel.ApplyBuntWildForce(bases, batter);
        Assert.Equal(new[] { r3, r2 }, scorers);
        Assert.Same(r1, bases.Third);
        Assert.Same(batter, bases.Second);
        Assert.Null(bases.First);

        var b2 = new BaseState { First = r1 };
        Assert.Empty(BaserunningModel.ApplyBuntWildForce(b2, batter));
        Assert.Same(r1, b2.Third);
        Assert.Same(batter, b2.Second);
    }

    [Theory]
    [InlineData(BuntResult.WildForceAtSecond)]
    [InlineData(BuntResult.WildForceAtThird)]
    public void Timeline_ThrowGetsPast_NoOut_BatterEndsAtSecond(BuntResult result)
    {
        var c = new BaserunningCoefficients();
        var batter = new Player { Name = "B", Speed = 50 };
        var r1 = new Player { Name = "R1", Speed = 50 };
        var r2 = result == BuntResult.WildForceAtThird ? new Player { Name = "R2", Speed = 50 } : null;
        var bases = new BaseState { First = r1, Second = r2 };
        BaserunningModel.ApplyBuntWildForce(bases, batter);
        var tl = TimelineBuilder.BuildBunt(batter, Fielders, result, r1, r2, null,
            bases.First, bases.Second, bases.Third, c, Field);
        tl = TimelineBuilder.AppendWildBuntForce(tl, Field, result, null);

        Assert.DoesNotContain(tl.Judgements, j => j.Kind == JudgementKind.Out);
        Assert.Contains(tl.Judgements, j => j.Kind == JudgementKind.Error);
        Assert.Contains(tl.Ball, s => s.MissedBy is not null);
        var second = new TimelinePoint(Field.SecondBase.X, Field.SecondBase.Z);
        var batterLast = tl.Runners.Where(l => l.Label == "打").OrderBy(l => l.T1).Last();
        Assert.Equal(second, batterLast.To);
        var r1Last = tl.Runners.Where(l => l.Label == "走1").OrderBy(l => l.T1).Last();
        Assert.Equal(new TimelinePoint(Field.ThirdBase.X, Field.ThirdBase.Z), r1Last.To);
        Assert.Equal("犠打（失策）", tl.Result);
    }

    [Theory]
    [InlineData(BuntResult.WildForceAtSecond)]
    [InlineData(BuntResult.WildForceAtThird)]
    [InlineData(BuntResult.WildForceAtHome)]
    public void Timeline_RunnersGoBaseToBase_NeverCutAcrossTheDiamond(BuntResult result)
    {
        // 2つ進む走者を1本の直線で描くと、一塁→三塁がマウンドの上を、二塁→本塁が投手板の上を横切る（issue #2359）。
        // 走者のレッグはどれも隣の塁まで（塁間より長い直線が無い）で、中間の塁を通る。
        var c = new BaserunningCoefficients();
        var batter = new Player { Name = "B", Speed = 50 };
        var r1 = new Player { Name = "R1", Speed = 50 };
        var r2 = result != BuntResult.WildForceAtSecond ? new Player { Name = "R2", Speed = 50 } : null;
        var r3 = result == BuntResult.WildForceAtHome ? new Player { Name = "R3", Speed = 50 } : null;
        var bases = new BaseState { First = r1, Second = r2, Third = r3 };
        BaserunningModel.ApplyBuntWildForce(bases, batter);
        var tl = TimelineBuilder.BuildBunt(batter, Fielders, result, r1, r2, r3,
            bases.First, bases.Second, bases.Third, c, Field);
        tl = TimelineBuilder.AppendWildBuntForce(tl, Field, result, null);

        var baseLen = Field.BaseDistanceM;
        foreach (var leg in tl.Runners)
        {
            var len = Math.Sqrt(Math.Pow(leg.To.X - leg.From.X, 2) + Math.Pow(leg.To.Z - leg.From.Z, 2));
            Assert.True(len <= baseLen + 0.01, $"{leg.Label} が {leg.From}→{leg.To}（{len:F1}m）を一直線に走る");
        }
        // 一塁走者は二塁を通って三塁へ
        var r1Legs = tl.Runners.Where(l => l.Label == "走1").OrderBy(l => l.T0).ToList();
        Assert.Contains(r1Legs, l => l.To == new TimelinePoint(Field.SecondBase.X, Field.SecondBase.Z));
        Assert.Equal(new TimelinePoint(Field.ThirdBase.X, Field.ThirdBase.Z), r1Legs.Last().To);
        // レッグは時刻順につながる（前のレッグの終わり＝次の始まり）
        for (var i = 1; i < r1Legs.Count; i++)
        {
            Assert.Equal(r1Legs[i - 1].To, r1Legs[i].From);
            Assert.True(r1Legs[i].T0 >= r1Legs[i - 1].T1 - 1e-9);
        }
    }

    [Theory]
    [InlineData(BuntResult.WildForceAtSecond)]
    [InlineData(BuntResult.WildForceAtThird)]
    [InlineData(BuntResult.WildForceAtHome)]
    public void Timeline_ThrowerNeverBacksUpHisOwnWildThrow(BuntResult result)
    {
        // バントを処理して投げた野手（既定の絵では投手）が、自分の悪送球のカバーへ走って自分で拾わない（issue #2359）
        var c = new BaserunningCoefficients();
        var batter = new Player { Name = "B", Speed = 50 };
        var r1 = new Player { Name = "R1", Speed = 50 };
        var r2 = result != BuntResult.WildForceAtSecond ? new Player { Name = "R2", Speed = 50 } : null;
        var r3 = result == BuntResult.WildForceAtHome ? new Player { Name = "R3", Speed = 50 } : null;
        var bases = new BaseState { First = r1, Second = r2, Third = r3 };
        BaserunningModel.ApplyBuntWildForce(bases, batter);
        var tl = TimelineBuilder.BuildBunt(batter, Fielders, result, r1, r2, r3,
            bases.First, bases.Second, bases.Third, c, Field);
        var baseName = result switch { BuntResult.WildForceAtSecond => "second", BuntResult.WildForceAtThird => "third", _ => "home" };
        var thrower = tl.Ball.Last(s => s.Kind == BallSegmentKind.Throw && s.ToBase == baseName).FromRole;
        Assert.NotNull(thrower);
        tl = TimelineBuilder.AppendWildBuntForce(tl, Field, result, null);

        Assert.NotEqual(thrower, tl.ErrorPickupRole);
        var throwAt = tl.Ball.First(s => s.MissedBy is not null).T0;
        Assert.DoesNotContain(tl.Moves, m => m.Role == thrower && m.Task == FielderTask.Chase && m.T1 > throwAt);
    }

    [Fact]
    public void GameRecords_ErrorsMatch_WithWildBuntForceThrowsOn()
    {
        var c = new BaserunningCoefficients { BuntForceThrowErrorBaseProb = 0.8 };
        var wild = 0;
        for (ulong seed = 1; seed <= 80; seed++)
        {
            var r = AnalyticsObservationTests.Play(seed, ctx => ctx with { Baserunning = c });
            ErrorRecordChecks.AssertAgree(r);
            // 送りバントの封殺の送球が抜けた打席は、送球した野手の悪送球として記録に載る（issue #2360。分析の記録が野手なしにならない）
            foreach (var e in r.Log.Where(e => e.IsSacBunt && e.Result == KokoSim.Engine.Match.AtBat.PlateAppearanceResult.ReachedOnError))
            {
                wild++;
                Assert.NotNull(e.FieldedBy);
                Assert.NotNull(e.FieldedBySourceId);
                Assert.Equal(KokoSim.Engine.Match.Fielding.FieldingErrorKind.Throw, e.ErrorKind);
            }
        }
        Assert.True(wild > 0, "送りバントの封殺の送球が抜けた打席が1つも無い");
    }
    [Fact]
    public void ForceAttemptFailed_AllSafe_IsSacrificeNotHit()
    {
        // 前の走者を刺しにいって全員セーフ（issue #2614）: 打者は犠打（打数・安打なし）＝野選。投手に被安打を付けない。
        var c = new BaserunningCoefficients { BuntForceThrowErrorBaseProb = 0.0, BuntForceOutLeadRunnerSafeThreshold = 1.0 };
        var allSafe = 0;
        for (ulong seed = 1; seed <= 120; seed++)
        {
            var r = AnalyticsObservationTests.Play(seed, ctx => ctx with { Baserunning = c });
            foreach (var e in r.Log.Where(e => e.IsSacBunt && e.OutsThisPa == 0
                && e.Result == KokoSim.Engine.Match.AtBat.PlateAppearanceResult.InPlayOut))
                allSafe++;
            // 犠打の打席が安打として記録されることは無い
            Assert.DoesNotContain(r.Log, e => e.IsSacBunt && KokoSim.Engine.Match.AtBat.PlateAppearanceResultExtensions.IsHit(e.Result));
        }
        Assert.True(allSafe > 0, "封殺を狙って全員セーフの犠打が1つも無い");
    }
}
