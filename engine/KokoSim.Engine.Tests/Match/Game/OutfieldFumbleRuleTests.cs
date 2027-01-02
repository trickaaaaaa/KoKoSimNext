using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Players;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 安打を外野手が弾いても、だれも余分に進んでいなければ失策ではない（公認野球規則 9.12・issue #3527）。以前は弾いたら必ず
/// 失策が付き、「エラー」と出ていた。
/// </summary>
public sealed class OutfieldFumbleRuleTests
{
    private readonly ITestOutputHelper _out;
    public OutfieldFumbleRuleTests(ITestOutputHelper output) => _out = output;

    /// <summary>外野手がよく弾く設定で実際に試合を回し、弾いた安打を全部見る。</summary>
    [Fact]
    public void AnErrorIsCharged_OnlyWhenSomeoneTookAnExtraBase()
    {
        var ctx = new GameContext { CaptureTimelines = true };
        ctx = ctx with { Fielding = ctx.Fielding with { OutfieldFumbleBaseProb = 0.4, ErrorMaxProb = 0.5 } };
        int errors = 0, clean = 0, cleanAlone = 0, runnerOnly = 0;
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var r = GameEngine.Play(DeterminismCards.Team("A"), DeterminismCards.Team("H"), ctx, new Xoshiro256Random(seed));
            foreach (var e in r.Log)
            {
                if (e.Timeline?.OutfieldFumbleAt is null || !e.Result.IsHit()) continue;
                Assert.True(e.Timeline.FumbledCatch, "弾いて拾い直す絵が出ない");
                var shown = e.Timeline.Judgements.Any(j => j.Kind == JudgementKind.Error);
                // だれも余分に進んでいない単打: 打者は一塁、走者は押し出された1つだけ（または止まったまま）
                var nobodyGained = e.Result == PlateAppearanceResult.Single && e.OutsThisPa == 0
                    && e.RunsScored == (e.BaseThirdBefore ? 1 : 0) && e.BaseFirstAfter
                    && e.BaseSecondAfter == e.BaseFirstBefore && e.BaseThirdAfter == e.BaseSecondBefore
                    // 落ちるか見て待っていた走者は、弾かなければ二塁で封殺されえた（外野ゴロ #1130）＝アウトを1つ失った失策は正しい
                    && !e.Timeline.Runners.Any(l => l.Label.StartsWith("走") && l.From == l.To && l.T0 > 1.0 && l.T1 - l.T0 > 0.5);
                if (nobodyGained)
                {
                    Assert.True(e.ErrorKind is null, $"seed {seed}: だれも余分に進んでいないのに失策（{e.Inning}回）");
                    if (!e.BaseFirstBefore && !e.BaseSecondBefore && !e.BaseThirdBefore) cleanAlone++;
                }
                if (e.ThrowErrors.Count == 0) Assert.Equal(e.ErrorKind == FieldingErrorKind.Fumble, shown);   // 記録と「エラー」の表示がそろう（悪送球の「エラー」は別）
                if (e.ErrorKind == FieldingErrorKind.Fumble) errors++; else clean++;
                // 打者は単打のまま、走者だけが余分に進んだ失策（拾い直す間に走られた）
                if (e.ErrorKind == FieldingErrorKind.Fumble && e.Result == PlateAppearanceResult.Single && e.BaseFirstAfter) runnerOnly++;
            }
            // 試合の失策の合計も、打席の記録とそろう
            Assert.Equal(r.Log.Sum(e => (e.Result == PlateAppearanceResult.ReachedOnError || e.ErrorKind == FieldingErrorKind.Fumble ? 1 : 0) + e.ThrowErrors.Count),
                r.AwayErrors + r.HomeErrors);
        }
        _out.WriteLine($"失策 {errors}・失策でない {clean}（うち走者なしの単打 {cleanAlone}）・走者だけが進んだ失策 {runnerOnly}");
        Assert.True(errors >= 20 && clean >= 20 && cleanAlone >= 10 && runnerOnly >= 5, $"場面が足りない: 失策 {errors}・失策でない {clean}・走者なし {cleanAlone}・走者だけ {runnerOnly}");
    }

    private static readonly Player Batter = P("打者"), Runner = P("走者");
    private static Player P(string name) => new() { Name = name, Position = Engine.Match.Field.FieldPosition.LeftField };

    private static bool Cost(BaseState fumbled, BaseState clean, RunnerMove? scored = null)
        => OutfieldFumbleRule.CostABase(new[] { Batter, Runner, null }, fumbled, scored is null ? new List<RunnerMove>() : new List<RunnerMove> { scored }, clean, new List<RunnerMove>());

    [Fact]
    public void ComparesEveryRunnerWithTheCleanPlay()
    {
        Assert.False(Cost(new BaseState { First = Batter, Second = Runner }, new BaseState { First = Batter, Second = Runner }));
        Assert.True(Cost(new BaseState { Second = Batter }, new BaseState { First = Batter }));                                    // 打者が二塁へ
        Assert.True(Cost(new BaseState { First = Batter, Third = Runner }, new BaseState { First = Batter, Second = Runner }));    // 走者が1つ多く
        Assert.True(Cost(new BaseState { First = Batter }, new BaseState { First = Batter, Third = Runner }, new RunnerMove(Runner, 2, 4, false)));   // 走者が生還
        Assert.True(Cost(new BaseState { First = Batter, Third = Runner }, new BaseState { First = Batter }));                     // 弾かなければ刺されていた
        Assert.False(Cost(new BaseState { First = Batter }, new BaseState { First = Batter, Third = Runner }));                    // 欲張って刺された＝得をしていない
    }

    [Fact]
    public void RandomTape_LeavesTheGameStreamUntouched_AndReplaysTheSameLuck()
    {
        var plain = new Xoshiro256Random(7); var tape = new RandomTape(new Xoshiro256Random(7));
        double[] Draw(IRandomSource r) => new[] { r.NextDouble(), r.NextGaussian(2.0, 3.0), r.NextInt(0, 100), r.NextDouble() };
        var first = Draw(plain);
        Assert.Equal(first, Draw(tape));
        var replay = tape.Replay(1);
        var again = Draw(replay);
        for (var i = 0; i < first.Length; i++) Assert.Equal(first[i], again[i], 12);
        // 控えより多く引いても続けられ、元の列は進まない
        replay.NextDouble();
        Assert.Equal(plain.NextDouble(), tape.NextDouble());
        // 標準偏差が違っても、同じ運（平均から何倍ずれるか）になる
        var scaled = tape.Replay(1);
        scaled.NextDouble();
        Assert.Equal(10.0 + 5.0 * (first[1] - 2.0) / 3.0, scaled.NextGaussian(10.0, 5.0), 9);
    }
}
