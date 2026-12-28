using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Tactics;

/// <summary>
/// 采配システム（設計書09）: サイン・守備指示・配球方針・伝令・主将・DH・タイブレーク。
/// プレイヤーとAIが同じ ITacticsBrain を使う構造と、無指示時の従来挙動維持
/// （既存の固定値回帰テストが担保）を前提に、各判断と効果を検証する。
/// </summary>
public sealed class TacticsTests
{
    private static readonly TacticsCoefficients C = new();
    // 盗塁の始動・三盗の単体テストは表示能力を額面どおり効かせる（効き＝恒等）。既定の効きでは
    // 走力95 vs 肩20 が中庸に寄り「際どい/余裕」のしきい値前提が崩れる。
    private static readonly BaserunningCoefficients Br = new() { AbilityEffect = AbilityEffectCoefficients.Identity };

    // 引数は今の物差しの値（issue #1080）。選手には表示Lv（−Δ）で載せる＝閾値（TacticsCoefficients）は今の物差しのまま。
    private const int D = AbilityScale.Delta;

    private static Player P(int contact = 50, int power = 50, int bunt = 50, int speed = 50,
        int steal = 50, int arm = 50, int mental = 50, FieldPosition pos = FieldPosition.CenterField)
        => new()
        {
            Position = pos, Contact = contact - D, Power = power - D, Bunt = bunt - D,
            Speed = speed - D, Steal = steal - D, ArmStrength = arm - D, Mental = mental - D,
        };

    private static Player Pitcher(int control = 50, string name = "P")
        => new() { Name = name, Position = FieldPosition.Pitcher, Pitching = new PitcherAttributes { Control = control - D } };

    private static TacticsSituation Situation(
        int inning = 5, int outs = 0, int diff = 0,
        Player? first = null, Player? second = null, Player? third = null,
        Player? batter = null, Player? pitcher = null, Player? catcher = null,
        int pressure = 0, bool rattled = false, int offTo = 3, int defTo = 3, bool tieBreak = false)
        => new(inning, 9, outs, diff, first, second, third,
            batter ?? P(), pitcher ?? Pitcher(), catcher ?? P(pos: FieldPosition.Catcher),
            pressure, rattled, offTo, defTo, tieBreak);

    // ===== StandardTacticsBrain: 攻撃サイン =====

    // 送りバントの場面（issue #3435・オーナー決定 2026-12-29）: 1回から・無死が中心・大差では送らない・その打線で抜けた強打者には打たせる。

    private static int Bunts(TacticsSituation s, int n = 400)
        => Roll(new StandardTacticsBrain(C), s, n).Count(x => x == OffensiveSign.SacrificeBunt);

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(8)]
    public void Brain_SacBunt_FromTheFirstInning_WithNobodyOut(int inning)
    {
        Assert.InRange(Bunts(Situation(inning: inning, first: P())) / 400.0, C.SacBuntProb - 0.08, C.SacBuntProb + 0.08);
        Assert.InRange(Bunts(Situation(inning: inning, second: P())) / 400.0, C.SacBuntProb - 0.08, C.SacBuntProb + 0.08);
        Assert.Equal(0, Bunts(Situation(inning: inning)));                              // 走者なし
        Assert.Equal(0, Bunts(Situation(inning: inning, first: P(), third: P(bunt: 0), batter: P(bunt: 0))));   // 三塁走者がいる
    }

    [Fact]
    public void Brain_SacBunt_OnlyNowAndThenWithOneOut_NeverWithTwo()
    {
        var one = Bunts(Situation(inning: 3, outs: 1, first: P()), 2000) / 2000.0;
        Assert.InRange(one, C.SacBuntProb * C.SacBuntOneOutFactor * 0.6, C.SacBuntProb * C.SacBuntOneOutFactor * 1.4);
        Assert.Equal(0, Bunts(Situation(inning: 3, outs: 2, first: P())));
    }

    [Fact]
    public void Brain_SacBunt_NotWhenTheGameIsLopsided()
    {
        Assert.True(Bunts(Situation(first: P(), diff: C.SacBuntMaxAhead)) > 0);
        Assert.True(Bunts(Situation(first: P(), diff: -C.SacBuntMaxBehind)) > 0);
        Assert.Equal(0, Bunts(Situation(first: P(), diff: C.SacBuntMaxAhead + 1)));
        Assert.Equal(0, Bunts(Situation(first: P(), diff: -C.SacBuntMaxBehind - 1)));
    }

    /// <summary>強豪校の打線でも弱小校の打線でも、同じように「その中で抜けた打者」だけに打たせる（絶対値で決めると強豪校はほとんど送らない）。</summary>
    [Theory]
    [InlineData(25.0)]
    [InlineData(50.0)]
    [InlineData(80.0)]
    public void Brain_SacBunt_OnlySluggersOfThatLineupSwingAway(double lineupMean)
    {
        TacticsSituation With(double power) => Situation(first: P(), batter: new Player { Power = (int)power, Bunt = 20 }) with { OffenseLineupMeanPower = lineupMean };
        Assert.True(Bunts(With(lineupMean)) > 200);
        Assert.True(Bunts(With(lineupMean + C.SacBuntMaxAboveLineupMean)) > 200);
        Assert.Equal(0, Bunts(With(lineupMean + C.SacBuntMaxAboveLineupMean + 1)));
    }

    [Fact]
    public void Brain_TieBreak_BuntsMuchMoreOften()
    {
        var brain = new StandardTacticsBrain(C);
        var normal = Situation(inning: 8, outs: 0, first: P(), batter: P(power: 40, bunt: 60));
        var tb = Situation(inning: 10, outs: 0, first: P(), batter: P(power: 40, bunt: 60), tieBreak: true);
        var normalBunts = Roll(brain, normal, 300).Count(x => x == OffensiveSign.SacrificeBunt);
        var tbBunts = Roll(brain, tb, 300).Count(x => x == OffensiveSign.SacrificeBunt);
        Assert.True(tbBunts > normalBunts, $"タイブレークでバント増のはず: {tbBunts} <= {normalBunts}");
    }

    [Fact]
    public void Brain_Squeeze_OnlyLateCloseWithThirdRunner()
    {
        var brain = new StandardTacticsBrain(C);
        var s = Situation(inning: 9, outs: 1, third: P(), batter: P(bunt: 70));
        Assert.Contains(OffensiveSign.Squeeze, Roll(brain, s, 300));
        var early = Situation(inning: 3, outs: 1, third: P(), batter: P(bunt: 70));
        Assert.DoesNotContain(OffensiveSign.Squeeze, Roll(brain, early, 300));
    }

    [Fact]
    public void Brain_Squeeze_ReadsOpponentInfieldDepth()
    {
        // 内野が前進/後退なら仕掛けにくい（後退＝ゴロでも還れるので打たせる）。Normal が最も多い（設計書12 §5.2・issue #1491）。
        var brain = new StandardTacticsBrain(C);
        var s = Situation(inning: 9, outs: 1, third: P(), batter: P(bunt: 70));
        int Squeezes(DefenseDepth d) => Roll(brain, s with { OpponentInfield = d }, 2000).Count(x => x == OffensiveSign.Squeeze);
        var normal = Squeezes(DefenseDepth.Normal);
        var inn = Squeezes(DefenseDepth.In);
        var deep = Squeezes(DefenseDepth.Deep);
        Assert.True(inn < normal, $"前進守備でスクイズが減らない: {inn} >= {normal}");
        Assert.True(deep < inn, $"後退守備のほうが減るはず: {deep} >= {inn}");
        Assert.True(deep > 0, "後退でも完全には消えない（倍率0.3）");
    }

    [Fact]
    public void Brain_Squeeze_DefaultSituationIsUnchanged()
    {
        // OpponentInfield 未設定（Normal）は従来の確率そのまま＝RNG列も結果も不変。
        var brain = new StandardTacticsBrain(C);
        var s = Situation(inning: 9, outs: 1, third: P(), batter: P(bunt: 70));
        Assert.Equal(Roll(brain, s, 300), Roll(brain, s with { OpponentInfield = DefenseDepth.Normal }, 300));
    }

    /// <summary>
    /// 盗塁の「試みるか」判定は設計書15 Phase D-2d で CallOffense（打席頭一度）から
    /// IPitchTacticsBrain.CallPitchAction（毎球）へ移った。ここでは1球分の判定を200回振って確認する。
    /// </summary>
    [Fact]
    public void Brain_Steal_OnlyWhenSuccessLikely()
    {
        var brain = new StandardTacticsBrain(C);
        var fast = Situation(first: P(speed: 90, steal: 90), catcher: P(arm: 30, pos: FieldPosition.Catcher));
        Assert.True(StealAttemptCount(brain, fast, 200) > 0, "成功見込みが高い盗塁が一度も試みられない");
        var slow = Situation(first: P(speed: 30, steal: 30), catcher: P(arm: 80, pos: FieldPosition.Catcher));
        Assert.Equal(0, StealAttemptCount(brain, slow, 200));
    }

    // ===== StandardTacticsBrain: 盗塁の始動種別（設計書12 §5, G3b／設計書15 Phase D-2d で毎球判定へ） =====

    [Fact]
    public void Brain_StartType_MarginalSteal_SometimesGambles()
    {
        // 成功見込みが際どい盗塁（通常始動では心もとない）＝好ジャンプ・意表のギャンブルに賭ける。
        // 試みが発生するために StealMinSuccess 以上、ギャンブル対象になるために
        // GambleStartMaxSuccess(0.82) 未満の帯を狙う（設計書15 Phase D-2d で両判定が1メソッドに統合された）。
        // 見込みは読まれる確率込み（issue #838・AI が実際に比べる値）。
        // 走者は見込みが帯の真ん中に来る走力を探す（issue #2169: 走る線 0.65 で固定の 65/65 は余裕の側へ移った）。
        var brain = new StandardTacticsBrain(C, Br);
        var catcher = P(arm: 50, pos: FieldPosition.Catcher);
        var mid = (C.StealMinSuccess + C.GambleStartMaxSuccess) / 2.0;
        TacticsSituation s = default;
        var est = double.NaN;
        for (var lv = 30; lv <= 99; lv++)
        {
            var cand = Situation(first: P(speed: lv, steal: lv), catcher: catcher);
            var e = StealResolver.ExpectedSuccessProbability(cand.OnFirst!, catcher, cand.Pitcher, Br,
                receiver: cand.OpponentSecondBaseCover, firstBaseHeld: cand.OpponentFirstBaseHeld, readMultiplier: cand.OpponentReadMultiplier);
            if (double.IsNaN(est) || System.Math.Abs(e - mid) < System.Math.Abs(est - mid)) { est = e; s = cand; }
        }
        Assert.True(est >= C.StealMinSuccess && est < C.GambleStartMaxSuccess, $"前提: 際どい見込みのはず est={est}");
        Assert.True(GambleCount(brain, s, 300) > 0, "際どい盗塁でギャンブル始動が一度も出ない");
    }

    [Fact]
    public void Brain_StartType_ComfortableSteal_NeverGambles()
    {
        // 見込みが十分高い盗塁は通常始動で堅実に決める（無防備リスクを負わない）。
        var brain = new StandardTacticsBrain(C, Br);
        var runner = P(speed: 95, steal: 95);
        var catcher = P(arm: 20, pos: FieldPosition.Catcher);
        var est = StealResolver.ExpectedSuccessProbability(runner, catcher, Pitcher(), Br);
        Assert.True(est >= C.GambleStartMaxSuccess, $"前提: 余裕の見込みのはず est={est}");
        var s = Situation(first: runner, catcher: catcher);
        Assert.Equal(0, GambleCount(brain, s, 300));
    }

    [Fact]
    public void Brain_StartType_NoRunner_NeverAttemptsOrGambles()
    {
        // 走者なし＝試みる対象が無いので、始動種別を問う以前にそもそも試みが一度も発生しない。
        var empty = Situation();
        var brain = new StandardTacticsBrain(C);
        Assert.Equal(0, StealAttemptCount(brain, empty, 200));
        Assert.Equal(0, GambleCount(brain, empty, 200));
    }

    // ===== StandardTacticsBrain: 三盗（issue #67, design-14 未決A）・単独本盗は不採用（issue #788） =====

    [Fact]
    public void Brain_StealThird_OnlyWhenSecondOnlyOccupied()
    {
        var brain = new StandardTacticsBrain(C, Br);
        var runner = P(speed: 95, steal: 95);
        var weakCatcher = P(arm: 20, pos: FieldPosition.Catcher);
        var second = Situation(outs: 0, second: runner, catcher: weakCatcher);
        Assert.True(StealTargetCount(brain, second, StealTarget.Third, 400) > 0, "三盗候補で一度も企図されない");

        // 一塁も埋まっていれば三盗でなく重盗（issue #2430・別の係数）。重盗を切れば何も出ない。
        var withFirst = Situation(outs: 0, first: P(), second: runner, catcher: weakCatcher);
        Assert.Equal(0, StealTargetCount(new StandardTacticsBrain(C with { DoubleStealProb = 0.0 }, Br), withFirst, StealTarget.Third, 400));

        // 三塁も埋まっている（=一・三塁の重盗の塁状況）と三盗は出ない。
        var withThird = Situation(outs: 0, second: runner, third: P(), catcher: weakCatcher);
        Assert.Equal(0, StealTargetCount(brain, withThird, StealTarget.Third, 400));
    }

    [Fact]
    public void Brain_StealThird_RespectsOutsAndScoreDiffLimits()
    {
        var brain = new StandardTacticsBrain(C, Br);
        var runner = P(speed: 95, steal: 95);
        var weakCatcher = P(arm: 20, pos: FieldPosition.Catcher);
        var tooManyOuts = Situation(outs: C.StealThirdMaxOuts + 1, second: runner, catcher: weakCatcher);
        Assert.Equal(0, StealTargetCount(brain, tooManyOuts, StealTarget.Third, 400));

        var blowout = Situation(outs: 0, diff: C.StealThirdMaxDiffAbs + 5, second: runner, catcher: weakCatcher);
        Assert.Equal(0, StealTargetCount(brain, blowout, StealTarget.Third, 400));
    }

    // ===== 一・二塁の重盗（issue #2430） =====

    /// <summary>勝負するのは二塁走者＝二塁走者が速ければ仕掛け、遅ければ一塁走者がどれだけ速くても仕掛けない。</summary>
    [Fact]
    public void Brain_DoubleSteal_DependsOnTheLeadRunner()
    {
        var brain = new StandardTacticsBrain(C, Br);
        var fast = P(speed: 95, steal: 95);
        var slow = P(speed: 20, steal: 20);
        var weakCatcher = P(arm: 20, pos: FieldPosition.Catcher);
        Assert.True(StealTargetCount(brain, Situation(outs: 0, first: slow, second: fast, catcher: weakCatcher), StealTarget.Third, 400) > 0,
            "足の速い二塁走者でも重盗が出ない");
        var slowLead = Situation(outs: 0, first: fast, second: slow, catcher: weakCatcher);
        foreach (var target in new[] { StealTarget.Second, StealTarget.Third })
            Assert.Equal(0, StealTargetCount(brain, slowLead, target, 400));
    }

    /// <summary>1アウトまで・僅差だけ。三塁が埋まっていれば（満塁）仕掛けない。三盗の係数には左右されない。</summary>
    [Fact]
    public void Brain_DoubleSteal_RespectsOutsScoreDiffAndThirdBase()
    {
        var brain = new StandardTacticsBrain(C with { StealThirdProb = 0.0 }, Br);
        var fast = P(speed: 95, steal: 95);
        var weakCatcher = P(arm: 20, pos: FieldPosition.Catcher);
        int Count(int outs, int diff = 0, Player? third = null) => StealTargetCount(
            brain, Situation(outs: outs, diff: diff, first: P(), second: fast, third: third, catcher: weakCatcher), StealTarget.Third, 400);
        Assert.True(Count(C.DoubleStealMaxOuts) > 0, "1アウトで出ない");
        Assert.Equal(0, Count(C.DoubleStealMaxOuts + 1));
        Assert.Equal(0, Count(0, diff: C.DoubleStealMaxDiffAbs + 1));
        Assert.Equal(0, Count(0, third: P()));
    }

    /// <summary>単独の本盗は採用しない（issue #788）: 三塁のみ在塁では、俊足・弱肩捕手・僅差でも盗塁を企図しない。</summary>
    [Fact]
    public void Brain_NeverStealsHome_WhenOnlyThirdIsOccupied()
    {
        var brain = new StandardTacticsBrain(C, Br);
        var runner = P(speed: 95, steal: 95);
        var weakCatcher = P(arm: 20, pos: FieldPosition.Catcher);
        var third = Situation(outs: 0, third: runner, catcher: weakCatcher);
        foreach (var target in new[] { StealTarget.Second, StealTarget.Third, StealTarget.Home })
            Assert.Equal(0, StealTargetCount(brain, third, target, 600));
    }

    private static int StealTargetCount(StandardTacticsBrain brain, TacticsSituation s, StealTarget target, int n)
    {
        var c = 0;
        for (ulong i = 0; i < (ulong)n; i++)
        {
            var d = brain.CallPitchAction(new PitchTacticsSituation(s, 0, 0, 0, null), new Xoshiro256Random(i));
            if (d?.StealAttempt is not null && d.Value.StealTarget == target) c++;
        }
        return c;
    }

    private static int StealAttemptCount(StandardTacticsBrain brain, TacticsSituation s, int n)
    {
        var c = 0;
        for (ulong i = 0; i < (ulong)n; i++)
        {
            var d = brain.CallPitchAction(new PitchTacticsSituation(s, 0, 0, 0, null), new Xoshiro256Random(i));
            if (d?.StealAttempt is not null) c++;
        }
        return c;
    }

    private static int GambleCount(StandardTacticsBrain brain, TacticsSituation s, int n)
    {
        var g = 0;
        for (ulong i = 0; i < (ulong)n; i++)
        {
            var d = brain.CallPitchAction(new PitchTacticsSituation(s, 0, 0, 0, null), new Xoshiro256Random(i));
            if (d?.StealAttempt == StartType.Gamble) g++;
        }
        return g;
    }

    private static List<OffensiveSign> Roll(StandardTacticsBrain brain, TacticsSituation s, int n)
    {
        var list = new List<OffensiveSign>(n);
        for (ulong i = 0; i < (ulong)n; i++)
        {
            list.Add(brain.CallOffense(s, new Xoshiro256Random(i)));
        }
        return list;
    }

    // ===== StandardTacticsBrain: 守備指示 =====

    [Fact]
    public void Brain_Defense_InfieldIn_WithThirdRunnerLateClose()
    {
        var brain = new StandardTacticsBrain(C);
        var s = Situation(inning: 9, outs: 1, diff: 0, third: P());
        var d = brain.CallDefense(s, new Xoshiro256Random(1));
        Assert.Equal(DefenseDepth.In, d.Infield);
    }

    [Fact]
    public void Brain_Defense_OutfieldDeep_VsSlugger()
    {
        var brain = new StandardTacticsBrain(C);
        var d = brain.CallDefense(Situation(batter: P(power: 85)), new Xoshiro256Random(1));
        Assert.Equal(DefenseDepth.Deep, d.Outfield);
        Assert.Equal(PitchPolicy.KeepLow, d.Policy); // 強打者には低め徹底
    }

    /// <summary>
    /// 外野後退の相対基準（issue #976 追補・オーナー決定 ①）: 強打者ぞろいの打線（平均パワー84）では、絶対基準（72）を超えていても
    /// その打線の中で抜けていない打者には下がらない。打線の中で抜けた強打者（平均＋10以上）には下がる。打線の平均が無い（0）ときは従来どおり。
    /// </summary>
    [Fact]
    public void Brain_Defense_OutfieldDeep_IsRelativeToTheLineup()
    {
        var brain = new StandardTacticsBrain(C);
        var strongLineup = Situation(batter: P(power: 85)) with { OffenseLineupMeanPower = 84.0 - D };
        Assert.Equal(DefenseDepth.Normal, brain.CallDefense(strongLineup, new Xoshiro256Random(1)).Outfield);
        var standout = Situation(batter: P(power: 95)) with { OffenseLineupMeanPower = 84.0 - D };
        Assert.Equal(DefenseDepth.Deep, brain.CallDefense(standout, new Xoshiro256Random(1)).Outfield);
        var averageLineup = Situation(batter: P(power: 75)) with { OffenseLineupMeanPower = 50.0 - D };
        Assert.Equal(DefenseDepth.Deep, brain.CallDefense(averageLineup, new Xoshiro256Random(1)).Outfield);
        var belowAbsolute = Situation(batter: P(power: 70)) with { OffenseLineupMeanPower = 40.0 - D };
        Assert.Equal(DefenseDepth.Normal, brain.CallDefense(belowAbsolute, new Xoshiro256Random(1)).Outfield);
    }

    /// <summary>
    /// 外野前進は非力な打者にも出す（issue #1925）: 実測（AtBatResolver.ResolveDetailed・同じ乱数の対で
    /// Normal/In を比較）で OutfieldInMaxPower(=13・采配の物差し) 以下は前進が得。しきい値超は普通のまま。
    /// </summary>
    [Fact]
    public void Brain_Defense_OutfieldIn_VsWeakBatter()
    {
        var brain = new StandardTacticsBrain(C);
        var weak = brain.CallDefense(Situation(batter: P(power: 5)), new Xoshiro256Random(1));
        Assert.Equal(DefenseDepth.In, weak.Outfield);

        var atThreshold = brain.CallDefense(Situation(batter: P(power: C.OutfieldInMaxPower)), new Xoshiro256Random(1));
        Assert.Equal(DefenseDepth.In, atThreshold.Outfield);

        var justAbove = brain.CallDefense(Situation(batter: P(power: C.OutfieldInMaxPower + 1)), new Xoshiro256Random(1));
        Assert.Equal(DefenseDepth.Normal, justAbove.Outfield);
    }

    [Fact]
    public void Brain_Defense_GearPushInCrunch_CoastWithBigLead()
    {
        var brain = new StandardTacticsBrain(C);
        var crunch = Situation(inning: 9, diff: 0, second: P());
        Assert.Equal(PitcherGear.Push, brain.CallDefense(crunch, new Xoshiro256Random(1)).Gear);
        var blowout = Situation(inning: 5, diff: -6); // 守備側6点リード
        Assert.Equal(PitcherGear.Coast, brain.CallDefense(blowout, new Xoshiro256Random(1)).Gear);
    }

    // ===== 敬遠（design-14 P1-3） =====

    [Fact]
    public void Brain_IntentionalWalk_ZeroProb_NeverWalksNorDrawsRng()
    {
        var brain = new StandardTacticsBrain(C with { IntentionalWalkProb = 0.0 });
        // 打線で抜けた強打者＝送りバントの場面でない（バントシフトの抽選も入らない）。
        var s = Situation(inning: 9, diff: 0, second: P(), batter: P(power: 95)) with { OffenseLineupMeanPower = 50 };
        for (ulong seed = 1; seed <= 50; seed++)
        {
            var rng = new Xoshiro256Random(seed);
            var before = rng.CaptureState();
            Assert.False(brain.CallDefense(s, rng).IntentionalWalk);
            Assert.Equal(before, rng.CaptureState()); // 確率0なら乱数を引かない
        }
    }

    [Fact]
    public void Brain_IntentionalWalk_Default_WalksAtAboutTheDefaultProb()
    {
        Assert.True(C.IntentionalWalkProb > 0.0, "既定の敬遠確率が0（既定で敬遠が出ない）");
        var brain = new StandardTacticsBrain(C);
        var s = Situation(inning: 9, diff: 0, second: P(), batter: P(power: 95));
        const int n = 1000;
        var walks = 0;
        for (ulong seed = 1; seed <= n; seed++)
            if (brain.CallDefense(s, new Xoshiro256Random(seed)).IntentionalWalk) walks++;
        var rate = walks / (double)n;
        Assert.InRange(rate, C.IntentionalWalkProb - 0.06, C.IntentionalWalkProb + 0.06);
    }

    [Fact]
    public void Brain_IntentionalWalk_NeverWithRunnerOnFirst()
    {
        var forced = C with { IntentionalWalkProb = 1.0 };
        var brain = new StandardTacticsBrain(forced);
        var s = Situation(inning: 9, diff: 0, first: P(), second: P(), batter: P(power: 95));
        Assert.False(brain.CallDefense(s, new Xoshiro256Random(1)).IntentionalWalk);
    }

    [Fact]
    public void Brain_IntentionalWalk_FiresForSluggerWithFirstBaseOpen()
    {
        var forced = C with { IntentionalWalkProb = 1.0 };
        var brain = new StandardTacticsBrain(forced);
        var slugger = Situation(inning: 9, diff: 0, second: P(), batter: P(power: 95));
        Assert.True(brain.CallDefense(slugger, new Xoshiro256Random(1)).IntentionalWalk);

        var average = Situation(inning: 9, diff: 0, second: P(), batter: P(power: 50));
        Assert.False(brain.CallDefense(average, new Xoshiro256Random(1)).IntentionalWalk);
    }

    // ===== 陣形→初期守備位置（効果は幾何から出る） =====

    [Fact]
    public void Alignment_DefaultTactics_ReturnsSameInstance()
    {
        var fielders = new FieldGeometry().StandardAlignment();
        Assert.Same(fielders, AlignmentTactics.Adjust(fielders, DefensiveTactics.Default, C));
    }

    [Fact]
    public void Alignment_InfieldIn_MovesInfieldersCloser_OutfieldUntouched()
    {
        var field = new FieldGeometry();
        var normal = field.StandardAlignment();
        var adjusted = AlignmentTactics.Adjust(normal, new DefensiveTactics { Infield = DefenseDepth.In }, C);
        var ss0 = normal.First(f => f.Position == FieldPosition.Shortstop).Location;
        var ss1 = adjusted.First(f => f.Position == FieldPosition.Shortstop).Location;
        Assert.True(ss1.Z < ss0.Z);
        var cf0 = normal.First(f => f.Position == FieldPosition.CenterField).Location;
        var cf1 = adjusted.First(f => f.Position == FieldPosition.CenterField).Location;
        Assert.Equal(cf0.Z, cf1.Z, 9);
    }

    // ===== バントシフトは攻撃側の送りバント判断の鏡（issue #1234） =====

    private static int BuntShifts(TacticsSituation s, int n = 300)
    {
        var brain = new StandardTacticsBrain(C with { BuntShiftProb = 1.0 });
        var c = 0;
        for (ulong i = 0; i < (ulong)n; i++)
            if (brain.CallDefense(s, new Xoshiro256Random(i)).BuntShift) c++;
        return c;
    }

    [Fact]
    public void Defense_BuntShift_NotWhenOffenseWouldNotBunt()
    {
        // 攻撃が送りバントしない場面（大差・打線で抜けた強打者・三塁走者あり）ではシフトを敷かない。
        var s = Situation(inning: 3, first: P()) with { OffenseLineupMeanPower = 40 };
        Assert.Equal(300, BuntShifts(s));
        Assert.Equal(0, BuntShifts(s with { ScoreDiff = C.SacBuntMaxAhead + 1 }));
        Assert.Equal(0, BuntShifts(s with { ScoreDiff = -C.SacBuntMaxBehind - 1 }));
        Assert.Equal(0, BuntShifts(s with { Batter = new Player { Power = 40 + (int)C.SacBuntMaxAboveLineupMean + 1 } }));
        Assert.Equal(0, BuntShifts(s with { OnThird = P() }));
    }

    /// <summary>1死から送ることは少ないので、1死ではシフトを敷かない（issue #3435）。</summary>
    [Fact]
    public void Defense_BuntShift_OnlyWithNobodyOut()
    {
        Assert.Equal(300, BuntShifts(Situation(inning: 3, outs: 0, first: P())));
        Assert.Equal(0, BuntShifts(Situation(inning: 3, outs: 1, first: P())));
    }

    [Fact]
    public void Defense_BuntShift_StillSet_WhenOffenseMayBunt()
    {
        foreach (var diff in new[] { -C.SacBuntMaxBehind, 0, C.SacBuntMaxAhead })
        {
            var s = Situation(inning: 8, first: P(), batter: P(power: 40, bunt: 60), diff: diff);
            Assert.True(BuntShifts(s) > 0, $"diff={diff}");
        }
    }

    [Fact]
    public void Alignment_BuntShift_ChargesCorners()
    {
        var field = new FieldGeometry();
        var normal = field.StandardAlignment();
        var adjusted = AlignmentTactics.Adjust(normal, new DefensiveTactics { BuntShift = true }, C);
        foreach (var pos in new[] { FieldPosition.FirstBase, FieldPosition.ThirdBase })
        {
            var before = normal.First(f => f.Position == pos).Location;
            var after = adjusted.First(f => f.Position == pos).Location;
            // 投球の前に約24m（標準×0.78）へ出る（issue #2388）。バントのときは構えを見てさらに走れる距離だけ詰める。
            Assert.True(after.Z < before.Z * 0.9, $"{pos} がチャージしていない");
        }
    }

    // ===== 配球方針→自動配球の重み =====

    [Fact]
    public void Directive_FastballHeavy_RaisesFastballShare()
    {
        var pitcher = new PitcherAttributes
        {
            Repertoire = new[] { PitchSlot.FastballOf(50), new PitchSlot { Type = PitchType.Curve, Power = 50, Sharpness = 50 } },
        };
        var auto = CountFastballs(pitcher, null);
        var heavy = CountFastballs(pitcher, C.DirectiveFor(PitchPolicy.FastballHeavy, Handedness.Right));
        Assert.True(heavy > auto + 200, $"直球中心で増えていない: {heavy} vs {auto}");
    }

    private static int CountFastballs(PitcherAttributes pitcher, PitchDirective? d)
    {
        var rng = new Xoshiro256Random(7);
        var zone = new StrikeZone();
        var n = 0;
        for (var i = 0; i < 2000; i++)
        {
            if (PitchSelection.Select(pitcher, zone, new(), new(), rng, PitcherGear.Normal, d).Type == PitchType.Fastball) n++;
        }
        return n;
    }

    [Fact]
    public void Directive_KeepLow_LowersAim_InsideShiftsByHandedness()
    {
        var pitcher = PitcherAttributes.LeagueAverage;
        var zone = new StrikeZone();
        double MeanY(PitchDirective? d)
        {
            var rng = new Xoshiro256Random(11);
            var sum = 0.0;
            for (var i = 0; i < 1500; i++) sum += PitchSelection.Select(pitcher, zone, new(), new(), rng, PitcherGear.Normal, d).AimY;
            return sum / 1500;
        }
        Assert.True(MeanY(C.DirectiveFor(PitchPolicy.KeepLow, Handedness.Right)) < MeanY(null) - 0.10);

        double MeanX(PitchDirective? d)
        {
            var rng = new Xoshiro256Random(13);
            var sum = 0.0;
            for (var i = 0; i < 1500; i++) sum += PitchSelection.Select(pitcher, zone, new(), new(), rng, PitcherGear.Normal, d).AimX;
            return sum / 1500;
        }
        Assert.True(MeanX(C.DirectiveFor(PitchPolicy.InsideAttack, Handedness.Right)) < -0.05); // 右打者の内角=三塁側
        Assert.True(MeanX(C.DirectiveFor(PitchPolicy.InsideAttack, Handedness.Left)) > 0.05);
    }

    // ===== 「待て」サイン: 初球は必ず見送り =====

    [Fact]
    public void TakeSign_FirstPitchNeverSwung_SoAtLeastTwoPitches()
    {
        var batter = new BatterAttributes();
        var pitcher = PitcherAttributes.LeagueAverage;
        var take = new AtBatContext { TakeFirstPitch = true };
        var minPitches = int.MaxValue;
        for (ulong s = 0; s < 300; s++)
        {
            var r = AtBatResolver.ResolveDetailed(batter, pitcher, take, new Xoshiro256Random(s));
            minPitches = System.Math.Min(minPitches, r.Pitches);
        }
        Assert.True(minPitches >= 2, $"初球見送りなら最少2球のはず: {minPitches}");
    }

    // ===== 伝令・動揺・主将（TeamState） =====

    private static Team TeamOf(string name, Player? captain = null, IReadOnlyList<Player>? bullpen = null)
    {
        var order = new List<Player>
        {
            P(pos: FieldPosition.Catcher), P(pos: FieldPosition.FirstBase), P(pos: FieldPosition.SecondBase),
            P(pos: FieldPosition.ThirdBase), P(pos: FieldPosition.Shortstop), P(pos: FieldPosition.LeftField),
            captain ?? P(pos: FieldPosition.CenterField), P(pos: FieldPosition.RightField),
            Pitcher(name: name + "P"),
        };
        return new Team
        {
            Name = name, BattingOrder = order, PitcherSlot = 8,
            Reserves = bullpen ?? System.Array.Empty<Player>(), Captain = captain,
        };
    }

    [Fact]
    public void Timeouts_ThreePerGame()
    {
        var st = new TeamState(TeamOf("A"));
        Assert.True(st.TryUseDefenseTimeout());
        Assert.True(st.TryUseDefenseTimeout());
        Assert.True(st.TryUseDefenseTimeout());
        Assert.False(st.TryUseDefenseTimeout()); // 3回で尽きる
        Assert.True(st.TryUseOffenseTimeout());  // 攻守は別勘定
    }

    // 高校野球特別規則 15(2)②(3)②: 延長回は「それ以前の回数に関係なく、1イニングにつき1回だけ」。
    // 9回までの残りは持ち越さず、延長の回で使わなかった分も次の回へ繰り越さない＝残りは常に1以下。
    [Fact]
    public void Timeouts_ExtraInning_OnePerInning_RegardlessOfEarlierCount()
    {
        var unused = new TeamState(TeamOf("A"));   // 9回まで1回も使っていない
        unused.ResetExtraInningTimeouts();
        Assert.Equal(1, unused.OffenseTimeoutsLeft);
        Assert.Equal(1, unused.DefenseTimeoutsLeft);
        unused.ResetExtraInningTimeouts();         // 延長の回で使わなくても次の回は1のまま
        Assert.Equal(1, unused.OffenseTimeoutsLeft);
        Assert.Equal(1, unused.DefenseTimeoutsLeft);

        var spent = new TeamState(TeamOf("B"));    // 9回までに使い切った
        for (var i = 0; i < 3; i++) { spent.TryUseDefenseTimeout(); spent.TryUseOffenseTimeout(); }
        spent.ResetExtraInningTimeouts();
        Assert.True(spent.TryUseDefenseTimeout());
        Assert.False(spent.TryUseDefenseTimeout()); // その回は1回だけ
        spent.ResetExtraInningTimeouts();
        Assert.Equal(1, spent.DefenseTimeoutsLeft); // 次の回でまた1回
    }

    [Fact]
    public void Rattled_ConsecutiveBaserunners_SetsAndClears()
    {
        // recoveryOuts=99 で自然回復（issue #73）を無効化し、発生・伝令解除・連続カウントのリセットだけを見る。
        const int noRecovery = 99;
        var st = new TeamState(TeamOf("A"));
        st.NotePitchingResult(PlateAppearanceResult.Single, 3, 0, noRecovery);
        st.NotePitchingResult(PlateAppearanceResult.Walk, 3, 0, noRecovery);
        Assert.False(st.PitcherRattled);
        st.NotePitchingResult(PlateAppearanceResult.Single, 3, 0, noRecovery);
        Assert.True(st.PitcherRattled);
        st.ClearRattled(); // 伝令で解除
        Assert.False(st.PitcherRattled);
        // アウトで連続カウントはリセットされる。
        st.NotePitchingResult(PlateAppearanceResult.Single, 3, 0, noRecovery);
        st.NotePitchingResult(PlateAppearanceResult.InPlayOut, 3, 1, noRecovery);
        st.NotePitchingResult(PlateAppearanceResult.Single, 3, 0, noRecovery);
        st.NotePitchingResult(PlateAppearanceResult.Single, 3, 0, noRecovery);
        Assert.False(st.PitcherRattled);
    }

    [Fact]
    public void Rattled_MentalRaisesThreshold_HigherMentalHarderToRattle()
    {
        var lowThreshold = C.RattledThresholdFor(0);
        var baseThreshold = C.RattledThresholdFor(50);
        var highThreshold = C.RattledThresholdFor(100);
        Assert.Equal(C.RattledConsecutiveBaserunners, baseThreshold); // 精神力50は従来と同値
        Assert.True(highThreshold > baseThreshold); // 精神力が高いほど動揺しにくい
        Assert.True(lowThreshold < baseThreshold);  // 精神力が低いほど動揺しやすい
    }

    /// <summary>
    /// 精神力75（50も）はoffsetがちょうど±0.5になる。既定の<c>Math.Round</c>は偶数丸めでoffset=0のまま
    /// 精神力50と同値になり、「精神力が高い/低いほど動揺しにくい/しやすい」が効かない区間ができる（issue #1211）。
    /// 期待は必ず精神力の向きに丸まる（<c>MidpointRounding.AwayFromZero</c>）。
    /// </summary>
    [Fact]
    public void Rattled_MentalHalfIntegerTie_RoundsAwayFromZero_NotBankersRounding()
    {
        var baseThreshold = C.RattledThresholdFor(50);
        Assert.True(C.RattledThresholdFor(75) > baseThreshold); // offset=+0.5 → 旧コードは0（動かない）
        Assert.True(C.RattledThresholdFor(25) < baseThreshold); // offset=-0.5 → 旧コードは0（動かない）
    }

    [Fact]
    public void Rattled_RecoversNaturallyAfterEnoughOuts()
    {
        var st = new TeamState(TeamOf("A"));
        st.NotePitchingResult(PlateAppearanceResult.Single, 3, 0, 2);
        st.NotePitchingResult(PlateAppearanceResult.Single, 3, 0, 2);
        st.NotePitchingResult(PlateAppearanceResult.Single, 3, 0, 2);
        Assert.True(st.PitcherRattled);
        st.NotePitchingResult(PlateAppearanceResult.InPlayOut, 3, 1, 2);
        Assert.True(st.PitcherRattled); // まだ1アウトなので継続
        st.NotePitchingResult(PlateAppearanceResult.InPlayOut, 3, 1, 2);
        Assert.False(st.PitcherRattled); // 2アウト目で自然回復
    }

    [Fact]
    public void Rattled_DoesNotRecoverOnOutsThatAllowedRuns()
    {
        var st = new TeamState(TeamOf("A"));
        for (int i = 0; i < 3; i++) st.NotePitchingResult(PlateAppearanceResult.Single, 3, 0, 2);
        Assert.True(st.PitcherRattled);
        st.NotePitchingResult(PlateAppearanceResult.InPlayOut, 3, 1, 2, runsThisPa: 1); // 犠飛
        st.NotePitchingResult(PlateAppearanceResult.InPlayOut, 3, 1, 2, runsThisPa: 1); // ゴロの間の生還
        Assert.True(st.PitcherRattled);
        st.NotePitchingResult(PlateAppearanceResult.InPlayOut, 3, 1, 2);
        Assert.True(st.PitcherRattled); // 数え直し＝無失点の1アウト目
        st.NotePitchingResult(PlateAppearanceResult.InPlayOut, 3, 1, 2);
        Assert.False(st.PitcherRattled);
    }

    [Fact]
    public void Rattled_RecoveryProgressResetsOnNewBaserunner()
    {
        var st = new TeamState(TeamOf("A"));
        st.NotePitchingResult(PlateAppearanceResult.Single, 3, 0, 2);
        st.NotePitchingResult(PlateAppearanceResult.Single, 3, 0, 2);
        st.NotePitchingResult(PlateAppearanceResult.Single, 3, 0, 2);
        Assert.True(st.PitcherRattled);
        st.NotePitchingResult(PlateAppearanceResult.InPlayOut, 3, 1, 2); // 1アウト進捗
        st.NotePitchingResult(PlateAppearanceResult.Single, 3, 0, 2);    // 出塁で回復進捗リセット
        Assert.True(st.PitcherRattled);
        st.NotePitchingResult(PlateAppearanceResult.InPlayOut, 3, 1, 2); // 1アウト目（リセット後）
        Assert.True(st.PitcherRattled);
        st.NotePitchingResult(PlateAppearanceResult.InPlayOut, 3, 1, 2); // 2アウト目でようやく回復
        Assert.False(st.PitcherRattled);
    }

    [Fact]
    public void Captain_OnFieldFullEffect_BenchReduced_NoneIdentity()
    {
        var captain = P(mental: 80);
        captain = captain with { Leadership = 80 }; // 統率力 = 80×80/100 = 64
        var onField = new TeamState(TeamOf("A", captain: captain));
        var expected = 1.0 + 64.0 * C.CaptainPresencePerPower;
        Assert.Equal(expected, onField.CaptainPresenceMultiplier(C), 9);

        // ベンチ在籍は大きく減衰（issue #860: 0ではなくCaptainBenchFactor分は残る）。
        var benchTeam = TeamOf("B", bullpen: new[] { captain with { Pitching = PitcherAttributes.LeagueAverage } });
        var benchCaptain = benchTeam.Reserves[0];
        var bench = new TeamState(benchTeam with { Captain = benchCaptain });
        Assert.Equal(1.0 + 64.0 * C.CaptainPresencePerPower * C.CaptainBenchFactor,
            bench.CaptainPresenceMultiplier(C), 9);

        // 主将がいないチームは恒等（1.0）。
        Assert.Equal(1.0, new TeamState(TeamOf("C")).CaptainPresenceMultiplier(C));
    }

    [Fact]
    public void Captain_PresenceMultiplier_DropsToBenchFactor_WhenSubstitutedOut()
    {
        // issue #860 完了条件: 「在場で倍率が付く／退くと消える」。退場後もCaptainBenchFactor分は残る
        // （0ではない。2026-11-10 監督決定＝Bの伝令ボーナスと両取りできる設計）。
        var captain = P(mental: 80);
        captain = captain with { Leadership = 80 }; // 統率力 = 64
        var sub = P(mental: 50, pos: FieldPosition.CenterField);
        var team = TeamOf("A", captain: captain, bullpen: new[] { sub });
        var state = new TeamState(team);
        var onField = 1.0 + 64.0 * C.CaptainPresencePerPower;
        Assert.Equal(onField, state.CaptainPresenceMultiplier(C), 9);

        Assert.True(state.SubstituteForTest(6, sub)); // TeamOf: captainはスロット6(既定CenterField)
        var benched = 1.0 + 64.0 * C.CaptainPresencePerPower * C.CaptainBenchFactor;
        Assert.Equal(benched, state.CaptainPresenceMultiplier(C), 9);
    }

    [Fact]
    public void Captain_PresenceMultiplier_StaysOnField_WhenDefensivePositionChanges()
    {
        // issue #2527: 守備位置の入れ替えで実体の Position が変わっても、出場中なら在場の倍率のまま。
        var captain = P(mental: 80);
        captain = captain with { Leadership = 80 };
        var state = new TeamState(TeamOf("A", captain: captain));
        var onField = 1.0 + 64.0 * C.CaptainPresencePerPower;
        var slot = 6; // TeamOf: captainはスロット6
        var other = slot == 5 ? 4 : 5;
        Assert.True(state.SwapDefensivePositions(slot, other));
        Assert.Equal(onField, state.CaptainPresenceMultiplier(C), 9);
    }

    [Fact]
    public void Captain_PresenceMultiplier_OnField_WhenBenchCaptainEntersAtOtherPosition()
    {
        // issue #2527: 控えの主将が別の守備位置の枠へ入っても在場の倍率になる。
        var captain = P(mental: 80, pos: FieldPosition.LeftField);
        captain = captain with { Leadership = 80 };
        var starter = P(mental: 50, pos: FieldPosition.CenterField);
        var team = TeamOf("A", bullpen: new[] { captain }) with { Captain = captain };
        var state = new TeamState(team);
        var benched = 1.0 + 64.0 * C.CaptainPresencePerPower * C.CaptainBenchFactor;
        Assert.Equal(benched, state.CaptainPresenceMultiplier(C), 9);
        Assert.True(state.SubstituteForTest(6, captain));
        Assert.Equal(1.0 + 64.0 * C.CaptainPresencePerPower, state.CaptainPresenceMultiplier(C), 9);
    }

    [Fact]
    public void CaptainMessenger_ExceedsNormalCap()
    {
        // issue #860 B: 伝令役が主将なら通常上限(MessengerFactorMax=1.4)を超えて効く。
        var captain = new Player
        {
            Name = "主将", Grade = 3, Leadership = 80, Mental = 80 - D,
        }.WithAxes(Personality.HotBlood);
        var twin = captain with { Name = "双子" }; // 同じ能力値でも「主将本人」でなければボーナス無し
        var receiver = new Player { Name = "r", Grade = 1 }; // 学年を外して同学年ボーナスを避ける
        var pc = new PersonalityCoefficients();

        var withoutCaptainArg = TimeoutMessenger.Factor(captain, receiver, toPitcher: true, C, pc);
        // 1 + 0.18(統率) + 0.08(3年) + 0.054(熱血＝献身95→投手 d0.9×0.06) = 1.314（通常上限1.4未満）
        Assert.Equal(1.314, withoutCaptainArg, 10);

        var withCaptainArg = TimeoutMessenger.Factor(captain, receiver, toPitcher: true, C, pc, captain);
        Assert.Equal(2.274, withCaptainArg, 10); // 1.314 + 統率力64×0.015 = 2.274（通常上限1.4を超える）
        Assert.True(withCaptainArg > C.MessengerFactorMax);

        // 同じ能力値でも主将本人でなければボーナスは乗らない。
        Assert.Equal(withoutCaptainArg, TimeoutMessenger.Factor(twin, receiver, toPitcher: true, C, pc, captain), 10);
    }

    [Fact]
    public void BenchCaptain_WhoPitchedAndLeft_StillGetsCaptainBonusAsMessenger()
    {
        // 控え投手の主将が登板→降板（写しが退いた選手の一覧に入る）→伝令役に選んでも主将の上乗せが付く。
        var captain = Pitcher(name: "主将投手") with { Leadership = 80, Mental = 80 - D };
        var next = Pitcher(name: "次の投手");
        var team = TeamOf("A", bullpen: new[] { captain, next }) with { Captain = captain };
        var state = new TeamState(team);
        Assert.True(state.ChangePitcherTo(captain));
        Assert.True(state.ChangePitcherTo(next));

        var cand = state.MessengerCandidates.First(p => p.Name == "主将投手");
        Assert.False(ReferenceEquals(cand, captain)); // 写しになっている
        state.StartDefenseCalm(3, cand);
        Assert.True(state.DefenseMessengerIsBenchCaptain);

        // 主将でない同じ能力の選手には付かない（名前違い）。
        var other = Pitcher(name: "別人") with { Leadership = 80, Mental = 80 - D };
        var team2 = TeamOf("B", bullpen: new[] { other, next }) with { Captain = captain };
        var s2 = new TeamState(team2);
        s2.ChangePitcherTo(other); s2.ChangePitcherTo(next);
        s2.StartDefenseCalm(3, s2.MessengerCandidates.First(p => p.Name == "別人"));
        Assert.False(s2.DefenseMessengerIsBenchCaptain);
    }

    [Fact]
    public void AiPick_PrefersBenchCaptain_OverHigherPlainFactorReserve()
    {
        // issue #860 B: AiPickはFactorの比較だけで選ぶので、主将ボーナスが乗れば自動でベンチの主将を選ぶ
        // （AI監督側の特別分岐は不要＝「AiPickが係数最大の控えを選ぶので自動で主将を走らせる」の検証）。
        var captain = new Player { Name = "主将", Grade = 2, Leadership = 55, Mental = 70 }; // 単体では平凡な係数
        var rival = new Player { Name = "ライバル", Grade = 3, Leadership = 99 }.WithAxes(Personality.HotBlood);
        var receiver = new Player { Name = "r", Grade = 1 };
        var pc = new PersonalityCoefficients();

        // 主将ボーナス抜きならrivalの方が係数が高い（通常の人選）。
        Assert.True(TimeoutMessenger.Factor(rival, receiver, true, C, pc)
            > TimeoutMessenger.Factor(captain, receiver, true, C, pc));

        // captainを渡すと主将ボーナスが乗り、rivalを上回って選ばれる。
        var picked = TimeoutMessenger.AiPick(new[] { rival, captain }, receiver, true, 80, C, pc, captain);
        Assert.Same(captain, picked);
    }

    [Fact]
    public void Multiplier_RattledAmplifiesNegativeOnly()
    {
        var pc = new PressureCoefficients();
        var calm = PressureModel.Multiplier(20, 8, pc);
        var rattled = PressureModel.Multiplier(20, 8, pc, negativeAmplify: C.RattledNegativeAmplify);
        Assert.True(rattled < calm);
        Assert.Equal(PressureModel.Multiplier(100, 8, pc),
                     PressureModel.Multiplier(100, 8, pc, negativeAmplify: C.RattledNegativeAmplify), 9);
    }

    // ===== 試合統合: 采配Brainつきでも決定論、サインが試合を変える =====

    [Fact]
    public void Game_WithBrains_IsDeterministic()
    {
        Team Build(string n) => TeamOf(n) with { Tactics = new StandardTacticsBrain(C) };
        var ctx = new GameContext();
        for (ulong s = 0; s < 5; s++)
        {
            var a = GameEngine.Play(Build("A"), Build("H"), ctx, new Xoshiro256Random(s));
            var b = GameEngine.Play(Build("A"), Build("H"), ctx, new Xoshiro256Random(s));
            Assert.Equal(a.AwayRuns, b.AwayRuns);
            Assert.Equal(a.HomeRuns, b.HomeRuns);
            Assert.Equal(a.TotalPitches, b.TotalPitches);
            Assert.Equal(a.Log.Count, b.Log.Count);
        }
    }

    [Fact]
    public void Game_BrainsChangeOutcomes()
    {
        var ctx = new GameContext();
        var differs = false;
        for (ulong s = 0; s < 20 && !differs; s++)
        {
            var plain = GameEngine.Play(TeamOf("A"), TeamOf("H"), ctx, new Xoshiro256Random(s));
            var brainy = GameEngine.Play(
                TeamOf("A") with { Tactics = new StandardTacticsBrain(C) },
                TeamOf("H") with { Tactics = new StandardTacticsBrain(C) },
                ctx, new Xoshiro256Random(s));
            differs = plain.TotalPitches != brainy.TotalPitches || plain.TotalRuns != brainy.TotalRuns;
        }
        Assert.True(differs, "采配が一切試合に影響していない");
    }

    /// <summary>敬遠テスト専用: 最初の CallDefense 呼び出しのみ IntentionalWalk を強制する（design-14 P1-3）。
    /// 毎打席強制すると outs が一切進まず半イニングが終わらないため、1回きりに限定して安全に検証する。</summary>
    private sealed class ForcedIntentionalWalkBrain : ITacticsBrain
    {
        private readonly StandardTacticsBrain _inner = new(new TacticsCoefficients());
        private bool _used;

        public OffensiveSign CallOffense(in TacticsSituation s, IRandomSource rng) => _inner.CallOffense(s, rng);

        public DefensiveTactics CallDefense(in TacticsSituation s, IRandomSource rng)
        {
            var d = _inner.CallDefense(s, rng);
            if (!_used) { _used = true; d = d with { IntentionalWalk = true }; }
            return d;
        }

        public bool CallOffenseTimeout(in TacticsSituation s, IRandomSource rng) => false;
        public bool CallDefenseTimeout(in TacticsSituation s, IRandomSource rng) => false;
        public Player? CallPinchHit(in SubstitutionSituation s, IRandomSource rng) => null;
        public (Player Runner, Player Sub)? CallPinchRun(in SubstitutionSituation s, IRandomSource rng) => null;
        public (Player Out, Player Sub)? CallDefensiveSub(in SubstitutionSituation s, IRandomSource rng) => null;
        public PitchingChangeDecision? CallPitchingChange(in PitchingChangeSituation s, IRandomSource rng)
            => s.FatigueTriggered || s.AtWeeklyLimit ? new PitchingChangeDecision(PitchingChangeReason.Fatigue) : null;
    }

    /// <summary>内野の深さ読みの配線テスト用: 守備側は常に指定の内野深さを返し、攻撃側は受け取った深さを記録する。</summary>
    private sealed class DepthBrain : ITacticsBrain
    {
        private readonly StandardTacticsBrain _inner = new(new TacticsCoefficients());
        private readonly DefenseDepth? _infield;
        public readonly HashSet<DefenseDepth> Seen = new();
        public DepthBrain(DefenseDepth? infield = null) => _infield = infield;

        public OffensiveSign CallOffense(in TacticsSituation s, IRandomSource rng)
        {
            Seen.Add(s.OpponentInfield);
            return _inner.CallOffense(s, rng);
        }

        public DefensiveTactics CallDefense(in TacticsSituation s, IRandomSource rng)
        {
            var d = _inner.CallDefense(s, rng);
            return _infield is { } depth ? d with { Infield = depth } : d;
        }

        public bool CallOffenseTimeout(in TacticsSituation s, IRandomSource rng) => false;
        public bool CallDefenseTimeout(in TacticsSituation s, IRandomSource rng) => false;
        public Player? CallPinchHit(in SubstitutionSituation s, IRandomSource rng) => null;
        public (Player Runner, Player Sub)? CallPinchRun(in SubstitutionSituation s, IRandomSource rng) => null;
        public (Player Out, Player Sub)? CallDefensiveSub(in SubstitutionSituation s, IRandomSource rng) => null;
        public PitchingChangeDecision? CallPitchingChange(in PitchingChangeSituation s, IRandomSource rng)
            => s.FatigueTriggered || s.AtWeeklyLimit ? new PitchingChangeDecision(PitchingChangeReason.Fatigue) : null;
    }

    [Theory]
    [InlineData(DefenseDepth.In)]
    [InlineData(DefenseDepth.Deep)]
    public void Game_OffenseSeesDefenseInfieldDepth(DefenseDepth depth)
    {
        // 守備（後攻）が決めた内野の深さが、攻撃（先攻）の CallOffense の状況へ届く（設計書12 §5.2・issue #1491）。
        var offense = new DepthBrain();
        GameEngine.Play(TeamOf("A") with { Tactics = offense }, TeamOf("H") with { Tactics = new DepthBrain(depth) },
            new GameContext(), new Xoshiro256Random(7));
        // 先攻の攻撃が向き合う守備は後攻だけ＝見える深さは後攻が指示した値だけ。
        Assert.Contains(depth, offense.Seen);
        Assert.DoesNotContain(depth == DefenseDepth.In ? DefenseDepth.Deep : DefenseDepth.In, offense.Seen);
    }

    [Fact]
    public void Game_OffenseSeesPlayersStandingInfieldDepth()
    {
        // プレイヤーの常時方針（内野後退）も、brain の判断より優先された深さで攻撃側へ見える。
        var offense = new DepthBrain();
        var home = TeamOf("H") with { Tactics = new DepthBrain() };
        var prog = new MatchProgression(TeamOf("A") with { Tactics = offense }, home, new GameContext(), 7UL);
        prog.SetStandingDefense(teamIsAway: false, policy: null, gear: null, infield: DefenseDepth.Deep, outfield: null);
        while (prog.Advance()) { }
        Assert.Contains(DefenseDepth.Deep, offense.Seen);
    }

    [Fact]
    public void IntentionalWalk_WhenCalled_ProducesAWalkForTheLeadoffBatter()
    {
        // 最初の CallDefense（先攻1番打者の初打席）だけを強制するので、その打席は必ず四球になる。
        // 通算成績には以降の通常打席も混ざるため、Walks>=1（打数には含めない）だけを厳密に検証する。
        var away = TeamOf("A");
        var home = TeamOf("H") with { Tactics = new ForcedIntentionalWalkBrain() };
        var r = GameEngine.Play(away, home, new GameContext(), new Xoshiro256Random(5));
        var leadoff = r.AwayBatting[0];
        Assert.True(leadoff.Walks >= 1, "強制敬遠が四球として記録されていない");
    }

    // ===== DH（設計書09 §6） =====

    private static Team DhTeam(string name)
    {
        var order = new List<Player>
        {
            P(pos: FieldPosition.Catcher), P(pos: FieldPosition.FirstBase), P(pos: FieldPosition.SecondBase),
            P(pos: FieldPosition.ThirdBase), P(pos: FieldPosition.Shortstop), P(pos: FieldPosition.LeftField),
            P(pos: FieldPosition.CenterField), P(pos: FieldPosition.RightField),
            P(contact: 70, power: 80) with { Name = name + "DH" }, // 守備に就かない打撃専門
        };
        return new Team
        {
            Name = name, BattingOrder = order, DhSlot = 8,
            StartingPitcher = Pitcher(name: name + "SP"),
            Reserves = new[] { Pitcher(name: name + "RP") },
        };
    }

    [Fact]
    public void Dh_PitcherNeverBats_DhBats_AlignmentStillNine()
    {
        var away = DhTeam("A");
        var r = GameEngine.Play(away, TeamOf("H"), new GameContext(), new Xoshiro256Random(3));
        // 打撃成績にDHが居て、投手は打席に立たない。
        Assert.Contains(r.AwayBatting, l => l.Name == "ADH" && l.PlateAppearances > 0);
        Assert.DoesNotContain(r.AwayBatting, l => l.Name is "ASP" or "ARP");
        // 投手成績は先発から記録される。
        Assert.Equal("ASP", r.AwayPitching[0].Name);
        // 守備は9人（DH除外＋投手追加）。
        Assert.Equal(9, new TeamState(away).DefensiveAlignment(new FieldGeometry()).Count);
    }

    [Fact]
    public void Captain_AsDh_GetsFullPresenceMultiplier()
    {
        // issue #2986: DH の主将も「試合に出ている」＝底上げは満額（ベンチの3割ではない）。
        var captain = P(contact: 70, power: 80, mental: 80) with { Name = "ADH", Leadership = 80 };
        var team = DhTeam("A");
        var order = team.BattingOrder.ToList();
        order[8] = captain;
        var state = new TeamState(team with { BattingOrder = order, Captain = captain });
        Assert.Equal(1.0 + 64.0 * C.CaptainPresencePerPower, state.CaptainPresenceMultiplier(C), 9);
    }

    [Fact]
    public void Dh_RequiresStartingPitcher()
        => Assert.Throws<System.ArgumentException>(() => new TeamState(DhTeam("A") with { StartingPitcher = null }));

    // ===== タイブレーク（設計書09 §7） =====

    [Fact]
    public void TieBreak_ExtraInnings_ScoreMuchMore()
    {
        // 無死一・二塁スタートの直接効果＝延長イニングの得点率が跳ね上がることを検証する。
        // 10回表・同点の場面から始め（ScenarioStart・設計書17 §3.4）、その半回の得点だけを数える。
        // 走者は宣言しない＝タイブレークが有効ならエンジンが自分で無死一・二塁を置く配線も通る。
        // 旧形は試合を丸ごと1500試合×2回して延長にもつれるのを待っていた（CPU換算約330秒）。
        // 決定論を保った並列化（シードは添字から確定、チーム生成は試合ローカル、集計は整数部分和）。
        const int samples = 2000;
        double ExtraRunRate(GameContext ctx)
        {
            var start = new KokoSim.Engine.Debugging.ScenarioStart { Inning = 10, IsTop = true };
            long runs = 0;
            System.Threading.Tasks.Parallel.For(0, samples,
                () => 0L,
                (s, _, local) =>
                {
                    var p = GameEngine.NewProgress(TeamOf("A"), TeamOf("H"), ctx, new Xoshiro256Random((ulong)s),
                        scenarioStart: start);
                    foreach (var _x in GameEngine.Steps(p)) { /* drain */ }
                    return local + GameEngine.BuildResult(p).AwayLineScore[9];
                },
                local => System.Threading.Interlocked.Add(ref runs, local));
            return (double)runs / samples;
        }

        var plainRate = ExtraRunRate(new GameContext { MaxInnings = 10 });
        var tbRate = ExtraRunRate(new GameContext { MaxInnings = 10, TieBreakEnabled = true, TieBreakStartInning = 10 });
        Assert.True(plainRate > 0, "通常の延長回で1点も入らない（テスト前提が崩れている）");
        // 1.5→1.4: 初球・序盤カウントの見送り（issue #683）で延長の通常回の得点率が上がり、比は約1.46倍。タイブレークの効きは健在。
        Assert.True(tbRate > plainRate * 1.4, $"タイブレークで延長の得点率が上がるはず: tb={tbRate:F3} plain={plainRate:F3}");
    }

    // ===== YAML駆動（不変条件#4） =====

    [Fact]
    public void CoefficientsYaml_LoadsPressureAndTactics()
    {
        var path = TestData.Find("coefficients.yaml");
        var b = KokoSim.Config.CoefficientsLoader.LoadFromFile(path);
        Assert.Equal(new PressureCoefficients().MultiplierSlope, b.Pressure.MultiplierSlope, 9);
        Assert.Equal(new TacticsCoefficients().SacBuntProb, b.Tactics.SacBuntProb, 9);
        Assert.Equal(new TacticsCoefficients().TimeoutDurationPa, b.Tactics.TimeoutDurationPa);
        Assert.Equal(new TacticsCoefficients().CaptainPresencePerPower, b.Tactics.CaptainPresencePerPower, 9);
    }

    [Fact]
    public void TieBreak_PreviousBatterMapping()
    {
        var team = TeamOf("A");
        var st = new TeamState(team);
        st.NextBatter(); // 1番消費 → 次は2番
        // 次打者=2番(index1)。前打者=1番、前々打者=9番(投手スロット=現投手)。
        Assert.Equal(team.BattingOrder[0], st.PreviousBatter(1));
        Assert.Equal(st.CurrentPitcher, st.PreviousBatter(2));
    }
}
