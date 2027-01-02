using System;
using System.Threading.Tasks;
using KokoSim.Balance;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using Xunit;

namespace KokoSim.Engine.Tests.Balance;

/// <summary>
/// 際どい球の判定（フレーミング・issue #2072）の完了条件の見張り: 平均の捕手（フレーミング0）のとき、縁から ±帯の見送りの
/// ストライク率（2ストライク／それ以外）と K%・BB%・見逃し三振率が、帯なし（旧コード＝機械判定・<c>umpire_edge_band_m: 0</c>）と
/// ほぼ同じ。補正2本（<c>umpire_edge_bias_*</c>）はこれを合わせた値＝配球・打者判断の変更で見送りの分布が動くと、ここが先に赤くなる
/// （そのときは補正を測り直す）。帯なしと帯ありは途中から展開が分かれるので、幅は揺れ込みで置く。
/// </summary>
[Trait("Category", "Heavy")]
public sealed class UmpireEdgeNeutralTests
{
    private const int Games = 3000;
    private const ulong Seed = 2072;

    private sealed class Tally
    {
        public long Pa, K, Bb, LookingK;
        public readonly long[] Takes = new long[2], Strikes = new long[2];

        public void Merge(Tally o)
        {
            Pa += o.Pa; K += o.K; Bb += o.Bb; LookingK += o.LookingK;
            for (var i = 0; i < 2; i++) { Takes[i] += o.Takes[i]; Strikes[i] += o.Strikes[i]; }
        }

        public double Rate(int i) => (double)Strikes[i] / Takes[i];
    }

    private static Tally Run(double bandM)
    {
        var ctx = GameSimulation.BuildContext(null) with { Weather = null };
        ctx = ctx with { Batting = ctx.Batting with { UmpireEdgeBandM = bandM } };
        var root = new Xoshiro256Random(Seed);
        var forks = new IRandomSource[Games];
        for (var i = 0; i < Games; i++) forks[i] = root.Fork((ulong)i);
        var total = new Tally();
        Parallel.For(0, Games, () => new Tally(), (i, _, t) =>
        {
            var g = forks[i];
            var away = GameSimulation.GenerateTeam(g, "遠征校");
            var home = GameSimulation.GenerateTeam(g, "地元校");
            var r = GameEngine.Play(away, home, ctx, g);
            foreach (var e in r.Log)
            {
                t.Pa++;
                if (e.Result == PlateAppearanceResult.Strikeout)
                {
                    t.K++;
                    if (e.PitchLog is { Count: > 0 } l && l[l.Count - 1].Kind == PitchKind.CalledStrike) t.LookingK++;
                }
                if (e.Result == PlateAppearanceResult.Walk && !e.IntentionalWalk) t.Bb++;
                if (e.PitchLog is null) continue;
                foreach (var p in e.PitchLog)
                {
                    // 帯の中の見送り（機械判定の世界でも同じ物差し＝既定の帯の幅で数える）。バントの見送り・ピッチアウトは判定の対象外。
                    if (p.Kind is not (PitchKind.CalledStrike or PitchKind.Ball) || p.Pitchout
                        || p.Sign is PitchBattingOverride.Bunt or PitchBattingOverride.SafetyBunt or PitchBattingOverride.Squeeze) continue;
                    if (!UmpireCall.InBand(ctx.StrikeZone.SignedEdgeDistanceM(p.LocationX, p.LocationY), new KokoSim.Engine.Match.Batting.BattingCoefficients())) continue;
                    var k = p.StrikesBefore >= 2 ? 0 : 1;
                    t.Takes[k]++;
                    if (p.Kind == PitchKind.CalledStrike) t.Strikes[k]++;
                }
            }
            return t;
        }, t => { lock (total) total.Merge(t); });
        return total;
    }

    [Fact]
    public void AverageCatcher_MatchesTheMechanicalCall()
    {
        var old = Run(0.0);
        var now = Run(new KokoSim.Engine.Match.Batting.BattingCoefficients().UmpireEdgeBandM);
        Assert.True(now.Takes[0] > 1000 && now.Takes[1] > 5000, $"帯の見送りが少なすぎる {now.Takes[0]}/{now.Takes[1]}");
        // 帯の中のストライク率（カウントごと）: 補正で合わせた量。2ストライクは数が少ないので幅を広めに。
        Assert.InRange(now.Rate(0) - old.Rate(0), -0.02, 0.02);
        // ±1→±1.5ポイント（2027-01-02 オーナー承認・issue #3683）: 本当のずれは +0.8ポイント（12,000試合・#3683 の前後で同じ）で、種しだいで1を越えていた
        Assert.InRange(now.Rate(1) - old.Rate(1), -0.015, 0.015);
        // 打席の結果（完了条件＝旧コードとほぼ同じ・12/10 試作の差 ±0.2pt 程度）。
        double R(long n, long d) => (double)n / d;
        Assert.InRange(R(now.K, now.Pa) - R(old.K, old.Pa), -0.004, 0.004);
        Assert.InRange(R(now.Bb, now.Pa) - R(old.Bb, old.Pa), -0.004, 0.004);
        Assert.InRange(R(now.LookingK, now.Pa) - R(old.LookingK, old.Pa), -0.003, 0.003);
    }
}
