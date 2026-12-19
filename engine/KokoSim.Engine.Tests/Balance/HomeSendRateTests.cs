using System.Collections.Generic;
using System.Linq;
using KokoSim.Balance;
using KokoSim.Config;
using KokoSim.Engine.Match.Game;
using Xunit;

namespace KokoSim.Engine.Tests.Balance;

/// <summary>
/// 単打の二塁走者が還る率（issue #2333・2026-12-13 オーナー決定）と、三塁で止まった率（issue #2368）のアウト数別の帯。
/// 目標は 0アウト5割・1アウト6割・2アウト8割。観測は <see cref="HomeThrowProbe"/>（AsyncLocal＝この試合にだけ届く）。
/// </summary>
[Trait("Category", "Heavy")] // 2000試合のフルゲーム。日常ループでは除外
public sealed class HomeSendRateTests
{
    [Fact]
    public void SingleSecondRunner_ScoresLessOftenWithFewerOuts_WithinBands()
    {
        var targets = BalanceTargetsLoader.LoadGameFromFile(
            BalanceRegressionTests.FindDataFile("balance-targets.yaml"));

        var samples = new List<HomeThrowSample>();
        var gate = new object();
        HomeThrowProbe.Sink = x => { lock (gate) samples.Add(x); };
        try
        {
            GameSimulation.Run(2000, 42UL, coefficientsPath: null, useTacticsBrain: true);
        }
        finally
        {
            HomeThrowProbe.Sink = null;
        }

        var single = samples.Where(x => x.Scene == HomeThrowScene.Single && x.FromBase == 2 && x.RunnerSeconds > 0).ToList();
        double ScoreRate(int outs)
        {
            var xs = single.Where(x => x.Outs == outs).ToList();
            Assert.True(xs.Count >= 500, $"{outs}アウトの機会が少ない（{xs.Count}）");
            return (double)xs.Count(x => x.Sent && x.Outcome != HomePlayResolver.HomeThrowOutcome.OutAtHome) / xs.Count;
        }

        var r0 = ScoreRate(0); var r1 = ScoreRate(1); var r2 = ScoreRate(2);
        Assert.True(targets.SingleSecondScoresNoOut.Contains(r0), $"0アウトの生還率 {r0:P1} が帯外");
        Assert.True(targets.SingleSecondScoresOneOut.Contains(r1), $"1アウトの生還率 {r1:P1} が帯外");
        Assert.True(targets.SingleSecondScoresTwoOut.Contains(r2), $"2アウトの生還率 {r2:P1} が帯外");
        double HeldRate(int outs)
        {
            var xs = single.Where(x => x.Outs == outs).ToList();
            return (double)xs.Count(x => !x.Sent) / xs.Count;
        }

        var h0 = HeldRate(0); var h1 = HeldRate(1); var h2 = HeldRate(2);
        Assert.True(targets.SingleSecondHeldNoOut.Contains(h0), $"0アウトで三塁に止まった率 {h0:P1} が帯外");
        Assert.True(targets.SingleSecondHeldOneOut.Contains(h1), $"1アウトで三塁に止まった率 {h1:P1} が帯外");
        Assert.True(targets.SingleSecondHeldTwoOut.Contains(h2), $"2アウトで三塁に止まった率 {h2:P1} が帯外");
        // アウト数が多いほど還る（0アウトは後ろの打者が還せるので最も慎重）
        Assert.True(r0 < r1 && r1 < r2, $"アウト数の順に並んでいない（{r0:P1}／{r1:P1}／{r2:P1}）");
    }
}
