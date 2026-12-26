using System.Collections.Generic;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Analytics.Metrics;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;
using KokoSim.Engine.Stats;
using Xunit;
using R = KokoSim.Engine.Match.AtBat.PlateAppearanceResult;

namespace KokoSim.Engine.Tests.Analytics;

/// <summary>
/// 守備の指標 H1〜H7（issue #2071・設計書24 §3.3・2026-12-08 オーナー承認）。自校（先攻）の守備＝裏の打席。
/// 遊撃手6番・二塁手4番・中堅手8番・捕手2番。
/// </summary>
public sealed class FieldingMetricTests
{
    /// <summary>このクラスが手計算で突き合わせている守備の指標（MetricTests が全指標の手計算の取りこぼしを見るのに使う）。</summary>
    public static readonly string[] HandComputedIds = { "H1", "H2", "H3", "H4", "H5", "H6", "H7", "H8" };

    private const int Short = 6, Second = 4, Center = 8, Catcher = 2;

    private static BattedBallEvent Ball(BattedBallClass cls, FieldPosition by, int byId, R result, double? margin, FieldPosition resp, int respId,
        double ev = 130, double hang = 1.0)
        => new(ev, 5, 0, cls, 160, 0.8, 0, 0.8, by, byId, 0, 30, 30, hang, false, result, margin, resp, respId);

    private static PlateAppearanceEvent Def(BattedBallEvent ball, bool first = false, int outsBefore = 0, int outs = -1) => new()
    {
        Inning = 1, IsTop = false, BatterOrder = 1, BatterId = 70, PitcherId = 1,
        BatterSide = Handedness.Right, PitcherThrows = Handedness.Right, Result = ball.Result, BattedBall = ball,
        BaseFirstBefore = first, OutsBefore = outsBefore, Outs = outs >= 0 ? outs : ball.Result == R.InPlayOut ? 1 : 0,
    };

    private static MetricCalculator Calc()
    {
        var g = MetricTestData.Game(MetricTestData.Header(),
            // 1: 際どいゴロ（余裕 +0.10）を遊撃手が自分でアウト。初速155。
            Def(Ball(BattedBallClass.Grounder, FieldPosition.Shortstop, Short, R.InPlayOut, 0.10, FieldPosition.Shortstop, Short, ev: 155)),
            // 2: 際どいゴロ（−0.20）が遊撃手の横を抜けて左前。
            Def(Ball(BattedBallClass.Grounder, FieldPosition.LeftField, 7, R.Single, -0.20, FieldPosition.Shortstop, Short)),
            // 3: 平凡なゴロ（+1.00）を遊撃手がアウト＝難しい打球に入らない。
            Def(Ball(BattedBallClass.Grounder, FieldPosition.Shortstop, Short, R.InPlayOut, 1.00, FieldPosition.Shortstop, Short)),
            // 4: 遊撃手の担当の際どいゴロ（+0.25）を二塁手が回り込んでアウト＝遊撃手のアウトではない。
            Def(Ball(BattedBallClass.Grounder, FieldPosition.SecondBase, Second, R.InPlayOut, 0.25, FieldPosition.Shortstop, Short)),
            // 5: 際どいゴロ（−0.10）を遊撃手が捕ったが内野安打。
            Def(Ball(BattedBallClass.Bouncer, FieldPosition.Shortstop, Short, R.Single, -0.10, FieldPosition.Shortstop, Short)),
            // 6: 一塁走者あり・0アウトのゴロを遊撃手が併殺に。
            Def(Ball(BattedBallClass.Grounder, FieldPosition.Shortstop, Short, R.InPlayOut, 0.80, FieldPosition.Shortstop, Short), first: true, outs: 2),
            // 7: 旧セーブの打球（平均の余裕が無い）＝難しい打球に数えない。
            Def(Ball(BattedBallClass.Grounder, FieldPosition.Shortstop, Short, R.InPlayOut, null, FieldPosition.Shortstop, Short) with { ResponsibleBy = null, ResponsibleId = null }),
            // 8・9: 中堅手の際どいフライ。滞空4.5秒は捕った、3.0秒は落として二塁打。
            Def(Ball(BattedBallClass.Fly, FieldPosition.CenterField, Center, R.InPlayOut, 0.10, FieldPosition.CenterField, Center, hang: 4.5)),
            Def(Ball(BattedBallClass.Fly, FieldPosition.CenterField, Center, R.Double, 0.20, FieldPosition.CenterField, Center, hang: 3.0)))
        with
        {
            // 捕手2番が受けた盗塁の企図3回・刺したのは1回。先攻の盗塁（自校の走者）は数えない。
            BaseRunning = new List<BaseRunningEvent>
            {
                new(0, 1, false, 71, 1, Catcher, StealTarget.Second, false, false),
                new(1, 1, false, 72, 1, Catcher, StealTarget.Second, true, false),
                new(2, 1, false, 73, 1, Catcher, StealTarget.Third, true, false),
                new(3, 1, true, 5, 50, 99, StealTarget.Second, false, false),
            },
        };
        return new MetricCalculator(MetricTestData.Store(g));
    }

    private static double? V(MetricCalculator c, string id, int player)
        => c.Evaluate(id, new AnalyticsQuery(new PlayerKey(MatchRecordBook.ManagerKey, player))).Value;

    [Fact]
    public void HardPlays_CountTheResponsibleFielder_AndCreditOnlyOwnOuts()
    {
        var c = Calc();
        Assert.Equal(1.0 / 4, V(c, "H1", Short));        // 1・2・4・5 が分母、自分のアウトは1だけ
        Assert.Null(V(c, "H1", Second));                  // 二塁手には担当の打球が無い（4 は遊撃手の担当）
        Assert.Equal(1.0, V(c, "H3", Short));            // 初速150以上は1だけ
        Assert.Equal(1.0 / 2, V(c, "H2", Center));       // 8・9
        Assert.Equal(1.0, V(c, "H4", Center));           // 滞空4秒以上は8だけ
    }

    [Fact]
    public void DoublePlay_InfieldHit_AndCaughtStealing()
    {
        var c = Calc();
        Assert.Equal(1.0, V(c, "H5", Short));            // 機会は6だけ
        Assert.Equal(1.0 / 5, V(c, "H6", Short));        // 自分が処理した内野ゴロ 1・3・5・6・7 のうち内野安打は5
        Assert.Equal(1.0 / 3, V(c, "H7", Catcher));
        Assert.Equal(MetricState.Insufficient,
            c.Evaluate("H7", new AnalyticsQuery(new PlayerKey(MatchRecordBook.ManagerKey, Catcher))).State);   // 企図5未満
    }

    private static PitchEvent Edge(PitchKind kind, int catcher = Catcher, double? probability = 0.5)
        => MetricTestData.P(kind, z: false) with { CatcherId = catcher, EdgeStrikeProbability = probability };

    private static MetricCalculator EdgeCalc(int calledStrikes, int balls)
    {
        var pitches = new List<PitchEvent>();
        for (var i = 0; i < calledStrikes; i++) pitches.Add(Edge(PitchKind.CalledStrike));
        for (var i = 0; i < balls; i++) pitches.Add(Edge(PitchKind.Ball));
        // 数えない球: 縁の球でない（確率なし）・別の捕手が受けた・ゾーンの縁でのスイング。
        pitches.Add(Edge(PitchKind.CalledStrike, probability: null));
        pitches.Add(Edge(PitchKind.Ball, probability: null));
        pitches.Add(Edge(PitchKind.CalledStrike, catcher: 9));
        pitches.Add(Edge(PitchKind.Ball, catcher: 9));
        var pa = MetricTestData.Pa(null, pitches.ToArray()) with { IsTop = false };
        return new MetricCalculator(MetricTestData.Store(MetricTestData.Game(MetricTestData.Header(), pa)));
    }

    /// <summary>H8（フレーミング・issue #2072）を手計算と突き合わせる＝分子はストライクの判定、分母は縁の見逃し（確率あり）だけ。</summary>
    [Fact]
    public void H8_EdgeStrikeRate_MatchesHandComputedValue()
    {
        var q = new AnalyticsQuery(new PlayerKey(MatchRecordBook.ManagerKey, Catcher));
        var v = EdgeCalc(calledStrikes: 45, balls: 15).Evaluate("H8", q);
        Assert.Equal(MetricState.Normal, v.State);
        Assert.Equal(45, v.Numerator);
        Assert.Equal(60, v.Denominator);
        Assert.Equal(0.75, v.Value);
        // 下限（縁の見逃し50）に届かなければサンプル不足。
        Assert.Equal(MetricState.Insufficient, EdgeCalc(calledStrikes: 30, balls: 10).Evaluate("H8", q).State);
    }

    [Fact]
    public void Catalog_HasEightFielderMetrics()
    {
        // H8 EdgeStrikeRate は捕手のフレーミング（issue #2072）。
        Assert.Equal(HandComputedIds,
            System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(MetricCatalog.Default.For(MetricSubject.Fielder), d => d.Id)));
    }
}
