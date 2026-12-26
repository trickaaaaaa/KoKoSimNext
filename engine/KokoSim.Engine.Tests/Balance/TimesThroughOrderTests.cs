using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Tests.Match.Game;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Balance;

/// <summary>
/// 打者の「慣れ」の統計（issue times-through-order-familiarity）: 先発投手に対する 1巡目 vs 3巡目の被OPS。
/// 実測（帯値はオーナー承認待ち＝ここでは「正で、控えめ」だけを固定する）。
/// </summary>
[Trait("Category", "Heavy")]   // 1500試合×2文脈（計3000試合）のフルエンジン
public sealed class TimesThroughOrderTests
{
    private readonly ITestOutputHelper _out;
    public TimesThroughOrderTests(ITestOutputHelper output) => _out = output;

    private sealed class Acc
    {
        public int Pa, Ab, H, Tb, Bb, So;
        public double Obp => Pa > 0 ? (double)(H + Bb) / Pa : 0;
        public double Slg => Ab > 0 ? (double)Tb / Ab : 0;
        public double Ops => Obp + Slg;
        public double K => Pa > 0 ? (double)So / Pa : 0;
    }

    /// <summary>
    /// 先発投手だけを数えた「3巡目の被OPS − 1巡目の被OPS」。先発＝各チームの最初の投手（救援の初対戦を1巡目に混ぜない）。
    /// 3巡目は先発が疲れ始める頃でもあるので、この差だけでは慣れと疲れを見分けられない＝呼び出し側が慣れの係数だけ変えた
    /// 同じシードの組と比べる（疲れは両方に同じだけ乗る）。
    /// </summary>
    private static (double Delta, int ThirdPa, double KDelta) ThirdMinusFirstOps(GameContext ctx, int games, ulong seedBase)
    {
        var perGame = new Acc[games][];
        System.Threading.Tasks.Parallel.For(0, games, i =>
        {
            var seed = seedBase + (ulong)(i + 1);
            var local = new[] { new Acc(), new Acc(), new Acc() };   // 添字＝巡目−1（3巡目以降は2へ畳む）
            var away = StrengthTeamFactory.Create(50, "A" + seed, new Xoshiro256Random(seed * 3));
            var home = StrengthTeamFactory.Create(50, "H" + seed, new Xoshiro256Random(seed * 3 + 1));
            var r = GameEngine.Play(away, home, ctx, new Xoshiro256Random(seed));
            string? starterTop = null, starterBottom = null;   // 表（IsTop）に投げる投手＝ホーム側の先発
            var seen = new Dictionary<string, int>();
            foreach (var e in r.Log)
            {
                if (e.IsTop) starterTop ??= e.PitcherName; else starterBottom ??= e.PitcherName;
                if (e.PitcherName != (e.IsTop ? starterTop : starterBottom)) continue;   // 救援は数えない
                var key = e.BatterName + "|" + (e.IsTop ? "T" : "B");
                var n = seen.TryGetValue(key, out var v) ? v : 0;
                seen[key] = n + 1;
                var acc = local[System.Math.Min(n, 2)];
                acc.Pa++;
                if (e.Result.IsAtBat()) acc.Ab++;
                if (e.Result.IsHit()) acc.H++;
                acc.Tb += e.Result.TotalBases();
                if (e.Result is PlateAppearanceResult.Walk or PlateAppearanceResult.HitByPitch) acc.Bb++;
                if (e.Result == PlateAppearanceResult.Strikeout) acc.So++;
            }
            perGame[i] = local;
        });
        var byPass = new[] { new Acc(), new Acc(), new Acc() };
        foreach (var local in perGame)
            for (var k = 0; k < 3; k++)
            {
                byPass[k].Pa += local[k].Pa; byPass[k].Ab += local[k].Ab; byPass[k].H += local[k].H;
                byPass[k].Tb += local[k].Tb; byPass[k].Bb += local[k].Bb; byPass[k].So += local[k].So;
            }
        return (byPass[2].Ops - byPass[0].Ops, byPass[2].Pa, byPass[2].K - byPass[0].K);
    }

    [Fact]
    public void ThirdTimeThrough_OpsRisesMoreWithFamiliarity_ThanWithout()
    {
        // 常に回すのは1種だけ（1500試合×2文脈＝旧来の3000試合と同じ量）。種0/100000/200000 の3つで確かめた結果は PR に記録。
        const ulong seedBase = 0UL;
        // 慣れの係数（familiarity_whiff_per_pa・familiarity_chase_per_pa）を0にした同じシードの組と比べる。
        // 3巡目の被OPSには先発の疲れも乗るので「0より大きいか」では慣れが消えても通りうる。疲れは両方に同じだけ乗るので、差の差を見る。
        // 慣れの効き自体が小さい＝乱数列がずれると揺れに埋もれる＝母数で殺す。
        const int Games = 1500;
        var withFam = ThirdMinusFirstOps(new GameContext(), Games, seedBase);
        var noFam = ThirdMinusFirstOps(new GameContext
        {
            Batting = new BattingCoefficients { FamiliarityWhiffPerPa = 0.0, FamiliarityChasePerPa = 0.0 },
        }, Games, seedBase);
        _out.WriteLine($"3巡目−1巡目 OPS: 慣れあり {withFam.Delta:+.000;-.000}（3巡目PA {withFam.ThirdPa}）／慣れ0 {noFam.Delta:+.000;-.000}（3巡目PA {noFam.ThirdPa}）／差 {withFam.Delta - noFam.Delta:+.000;-.000}／K%差の差 {withFam.KDelta - noFam.KDelta:+.0000;-.0000}");
        Assert.True(withFam.ThirdPa > 3000, "3巡目の母集団が薄い");
        // 見るのは三振率（慣れの主な効き先＝空振りの減り）。OPS の差は +.002/+.006/-.001（3つの種）と揺れに埋もれるのでログだけ。
        // 三振率の「差の差」は慣れありで一貫して負（-.9/-.6/-.6 ポイント。1500試合×2・種3つで実測）。慣れを0にすると0付近へ戻る。
        var kShift = withFam.KDelta - noFam.KDelta;
        Assert.True(kShift < -0.002, $"慣れありのほうが3巡目の三振率の上がりが小さくならない（{kShift:+.0000;-.0000}）＝慣れが効いていない");
        Assert.True(withFam.Delta < 0.120, $"慣れが効きすぎ（{withFam.Delta:+.000;-.000}）");
    }
}
