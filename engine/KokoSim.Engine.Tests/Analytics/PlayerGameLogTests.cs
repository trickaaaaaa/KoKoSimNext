using System.Linq;
using KokoSim.Engine.Analytics.Metrics;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Season;
using Xunit;
using static KokoSim.Engine.Tests.Analytics.MetricTestData;
using R = KokoSim.Engine.Match.AtBat.PlateAppearanceResult;

namespace KokoSim.Engine.Tests.Analytics;

/// <summary>試合ごとの行（直近の試合・登板の記録。issue #1969・#1960）と、打球の一覧。</summary>
public sealed class PlayerGameLogTests
{
    [Fact]
    public void BatterRow_HasTheScoreAndTheBattingLine()
    {
        var calc = new MetricCalculator(Store(Sample()));
        var row = Assert.Single(calc.GameLog(new AnalyticsQuery(Batter)));

        Assert.Equal((TournamentKind.Summer, 2, 0), (row.Kind!.Value, row.OwnRuns, row.OpponentRuns));
        var b = row.Batting!;
        Assert.Equal((1, 12, 7, 4, 1, 4, 2, 1, 1, 2), (b.Games, b.PlateAppearances, b.AtBats, b.Hits, b.HomeRuns, b.Rbi, b.Walks, b.HitByPitches, b.StrikeOuts, b.Runs!.Value));
        Assert.Null(row.Pitching);
    }

    [Fact]
    public void PitcherRow_HasStarterOutsPitchesAndRuns()
    {
        var calc = new MetricCalculator(Store(Sample()));
        var row = Assert.Single(calc.GameLog(new AnalyticsQuery(Pitcher)));

        Assert.Equal((0, 2), (row.OwnRuns, row.OpponentRuns));
        var p = row.Pitching!;
        // 12打席のアウト5＋盗塁死1＝6。球は19（バントの構えの球も実際の球数に入る）。
        Assert.Equal((true, 6, 19, 4, 1, 3, 4, 3), (p.Started, p.Outs, p.Pitches, p.Hits, p.StrikeOuts, p.WalksAndHitBatters, p.Runs, p.EarnedRuns));
        Assert.Null(row.Batting);
    }

    [Fact]
    public void Rows_AreNewestFirstAndFollowTheScope()
    {
        var older = Game(Header(seq: 1, kind: TournamentKind.Summer), Pa(R.Single, P(PitchKind.InPlay, true)));
        var practice = Game(Header(seq: 2, kind: null), Pa(R.Strikeout, P(PitchKind.SwingingStrike, true)));
        var newer = Game(Header(seq: 3, kind: TournamentKind.Autumn), Pa(R.Walk, P(PitchKind.Ball, false)));
        var calc = new MetricCalculator(Store(older, practice, newer));

        var all = calc.GameLog(new AnalyticsQuery(Batter));
        Assert.Equal(new TournamentKind?[] { TournamentKind.Autumn, null, TournamentKind.Summer }, all.Select(r => r.Kind).ToArray());

        var official = calc.GameLog(new AnalyticsQuery(Batter) { Scope = AnalyticsScope.Official });
        Assert.Equal(2, official.Count);
        Assert.Single(calc.GameLog(new AnalyticsQuery(Batter), limit: 1));
    }

    [Fact]
    public void BattedBalls_AreTheFairBallsInPlay()
    {
        var calc = new MetricCalculator(Store(Sample()));
        // 打球6（バントとファウルフライを除く＝R5。MetricTestData の Sample と同じ）
        Assert.Equal(6, calc.BattedBalls(new AnalyticsQuery(Batter)).Count);
    }

    [Fact]
    public void PitchMovements_AreArmSideCentimetres()
    {
        var calc = new MetricCalculator(Store(Sample()));
        var moves = calc.PitchMovements(new AnalyticsQuery(Pitcher));

        // 19球からバントの構えの1球を除いた18球（R4）。右投手は横変化の符号を返して投げ手側を＋にする。
        Assert.Equal(18, moves.Count);
        var fastball = moves.First(m => m.Type == KokoSim.Engine.Players.PitchType.Fastball);
        Assert.Equal((30.0, 40.0), (System.Math.Round(fastball.ArmSideCm, 6), System.Math.Round(fastball.VerticalCm, 6)));
    }

    [Fact]
    public void BatterSideSplits_MatchTheRightAndLeftBatterMetrics()
    {
        var calc = new MetricCalculator(Store(Sample()));
        var q = new AnalyticsQuery(Pitcher);
        // 対右打者の被打率は D11（右打者被打率）と同じ値・同じ分母になる。Sample は全打席が右打席＝左は「なし」。
        var right = calc.Evaluate("D10", q with { Splits = new[] { Engine.Analytics.Splits.AnalyticsSplits.VsRightBatter } });
        var d11 = calc.Evaluate("D11", q);
        Assert.Equal((d11.Value, d11.Denominator), (right.Value, right.Denominator));
        var left = calc.Evaluate("D10", q with { Splits = new[] { Engine.Analytics.Splits.AnalyticsSplits.VsLeftBatter } });
        Assert.Equal(MetricState.None, left.State);
    }
}
