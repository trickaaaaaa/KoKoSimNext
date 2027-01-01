using System.Threading.Tasks;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 一塁走者のみ・2死未満の内野ゴロで守備が「併殺を狙う／一塁だけ取る」をどう選ぶかの実測
/// （issue double-play-attempt-threshold, 2026-08-18）。
/// 旧 <c>DoublePlayAttemptMinRelaySuccess=0.80</c> では転送で刺せる見込みが6〜8割ある併殺まで「確実な一塁」へ逃げ、
/// 一塁走者あり内野ゴロの半分以上（実測 60%）で走者を二塁へ進めていた。実物の内野は封殺が取れる限りまず二塁へ投げ、
/// 転送負けは FC（二塁封殺のみ）として残る。0.55 で 一塁のみ ≈33%／併殺 ≈33%（ゴロアウト比 ≈41%）／FC ≈13%（当時の値）。
/// 0.55→0.65（issue double-play-per-game-band-review, 2026-08-30）: 併殺/試合の参考帯を高校野球の失策率実測
/// （issue #123）ベースへ再校正した追従で、一塁のみ ≈44%／併殺 ≈37%（ゴロアウト比）／FC ≈10% へ変化（当時の値）。
/// ※上の内訳は当時の実測で、いまは当てはまらない。#797（二塁封殺だけも選ぶ）と #2431（きわどければ一塁へ投げる）で大きく変わり、
/// いまの検査の範囲は、一塁のみ＝全打席（内野安打・失策を含む Total）の 15%未満／二塁封殺のみ（FC 含む）＝ゴロアウトの 30〜70%／
/// 併殺＝ゴロアウトの 22〜55%（#2431 直後の実測は 36%→52%）。分母が違う点に注意（一塁のみだけ Total 比）。
/// 内訳の点推定値はここに書かない（#2431 で併殺が増えた分、二塁封殺のみは #2061 時点の ≈64% より下がっている）。
/// 係数を動かすときは、上の当時の値でなく本クラスの検査（<see cref="RunnerOnFirst_InfieldGrounder_DefenseUsuallyGoesForTwo"/>）の範囲と、
/// CI の Heavy の出力（<c>DP/groundouts=…</c>）を見ること。
/// 6000試合×2校（強さ50同士・采配無し）＝Category=Heavy。並列化の作法は <see cref="RunnerConservationTests"/> と同じ。
/// </summary>
[Trait("Category", "Heavy")]
public sealed class GroundBallDoublePlayDecisionTests
{
    private readonly ITestOutputHelper _out;
    public GroundBallDoublePlayDecisionTests(ITestOutputHelper o) { _out = o; }

    private static bool Infield(FieldPosition p) => p is FieldPosition.Pitcher or FieldPosition.Catcher
        or FieldPosition.FirstBase or FieldPosition.SecondBase or FieldPosition.ThirdBase or FieldPosition.Shortstop;

    /// <summary>一塁走者のみ・2死未満の内野ゴロ（犠打を除く）の帰結内訳。</summary>
    internal sealed record Tally(int Dp, int FcOnly, int FirstOnly, int InfieldHit, int Error, int Other)
    {
        public int Total => Dp + FcOnly + FirstOnly + InfieldHit + Error + Other;
        public int GroundOuts => Dp + FcOnly + FirstOnly;
    }

    internal static (Tally Tally, double DpPerGame, double FcPerGame, double RunsPerTeam) Measure(
        double threshold, int games = 6000, ulong seedBase = 7100,   // 300試合だと、併殺の割合がシードで 46〜55% とぶれて範囲の端に来る。2000試合でも「一塁のみ」が 13.8〜15.3%（平均14.5%）とぶれる（issue #3651）
        double? forceOnlyMax = null)
    {
        var baseCtx = new GameContext();
        var ctx = baseCtx with { Baserunning = baseCtx.Baserunning with
        {
            DoublePlayAttemptMinRelaySuccess = threshold,
            DoublePlayForceOnlyMaxRunnerSuccess = forceOnlyMax ?? baseCtx.Baserunning.DoublePlayForceOnlyMaxRunnerSuccess,
        } };
        var perGame = new int[games][];
        var dps = new int[games];
        var fcs = new int[games];
        var runs = new int[games];
        Parallel.For(0, games, i =>
        {
            var local = new int[6];
            var rng = new Xoshiro256Random(seedBase + (ulong)i);
            var away = StrengthTeamFactory.Create(50, "A", rng);
            var home = StrengthTeamFactory.Create(50, "B", rng);
            var r = GameEngine.Play(away, home, ctx, rng);
            dps[i] = r.DoublePlayCount;
            fcs[i] = r.FieldersChoiceCount;
            runs[i] = r.AwayRuns + r.HomeRuns;
            foreach (var e in r.Log)
            {
                if (!(e.BaseFirstBefore && !e.BaseSecondBefore && !e.BaseThirdBefore)) continue;
                if (e.OutsBefore >= 2) continue;
                if (e.BattedIsFly || e.FieldedBy is not { } fb || !Infield(fb)) continue;
                if (e.Result is PlateAppearanceResult.Strikeout or PlateAppearanceResult.Walk or PlateAppearanceResult.HitByPitch) continue;
                if (e.IsSacBunt) continue;
                if (e.Result == PlateAppearanceResult.ReachedOnError) { local[4]++; continue; }
                if (e.Result.IsHit()) { local[3]++; continue; }
                if (e.Result != PlateAppearanceResult.InPlayOut) { local[5]++; continue; }
                if (e.OutsThisPa >= 2) { local[0]++; continue; }                                    // 併殺
                if (e.OutsThisPa == 1 && e.BaseFirstAfter && !e.BaseSecondAfter) { local[1]++; continue; } // 二塁封殺のみ（野選＋先の走者だけ封殺 #797）
                if (e.OutsThisPa == 1 && !e.BaseFirstAfter && e.BaseSecondAfter) { local[2]++; continue; } // 一塁アウトのみ（走者は二塁へ）
                local[5]++;
            }
            perGame[i] = local;
        });
        var acc = new int[6];
        long dpTotal = 0, fcTotal = 0, runsTotal = 0;
        for (var i = 0; i < games; i++)
        {
            for (var k = 0; k < 6; k++) acc[k] += perGame[i][k];
            dpTotal += dps[i]; fcTotal += fcs[i]; runsTotal += runs[i];
        }
        var t = new Tally(acc[0], acc[1], acc[2], acc[3], acc[4], acc[5]);
        return (t, (double)dpTotal / games, (double)fcTotal / games, runsTotal / (2.0 * games));
    }

    [Fact]
    public void RunnerOnFirst_InfieldGrounder_DefenseUsuallyGoesForTwo()
    {
        var (t, dpg, fcg, rpt) = Measure(new BaserunningCoefficients().DoublePlayAttemptMinRelaySuccess);
        _out.WriteLine($"n={t.Total} DP={t.Dp} FConly={t.FcOnly} FirstOnly={t.FirstOnly} IFH={t.InfieldHit} E={t.Error} " +
                       $"| DP/groundouts={100.0 * t.Dp / t.GroundOuts:F1}% | DP/g={dpg:F2} FC/g={fcg:F2} runs/team={rpt:F2}");
        Assert.True(t.Total > 600, $"標本不足 n={t.Total}");
        // 「一塁アウトのみ（走者を二塁へ進める）」は、二塁封殺が危うい場面だけに限られる（issue #797）。
        // 旧来は併殺の見込みが薄いと二塁封殺が楽でも一塁へ投げており、内野ゴロの ≈49% がこれだった。
        // いまは「封殺が取れる限りまず二塁」＝先の走者だけ封殺（打者は一塁に残る）へ移る。
        Assert.True(t.FirstOnly < t.Total * 0.15, $"一塁のみ {t.FirstOnly}/{t.Total}={100.0 * t.FirstOnly / t.Total:F1}% が多すぎる（二塁封殺を捨てている）");
        // 併殺はゴロアウトの 22〜55%（当初 28〜45%・旧 21%、0.55 校正時は 35〜50%）。上限は「刺せない相手にも投げる」を防ぐ検収。
        // 下限は 30% だったが、issue #1640 で一塁手・三塁手を線寄り 1m・深く 2m へ下げた分だけ二塁への送球が延び
        // 29.4% になった。深く守れば併殺が減るのは自然な代償で試合の帯も満たすため、オーナー判断（2026-11-28）で 28% へ下げた。
        // issue #1789（2026-11-29・オーナー承認 案R）で内野の到達に加速を入れ、捕るまでが遅れて転送が間に合わない併殺が
        // 減った（実測 24.9%）。試合の併殺帯も同じ理由で下限 1.00→0.90 に張り直した。下限 28%→22%。
        // issue #2431（2026-12-20・オーナー承認）: 封殺のあと、一塁への転送の遅れが0.3秒以下の見込みなら投げて勝負するようにした。
        // 封殺だけで止まっていた場面の一部が併殺になり、実測 36%→52%。上限 45%→55%（1試合あたりの併殺・野選は許容帯の中）。
        var dpShare = (double)t.Dp / t.GroundOuts;
        Assert.InRange(dpShare, 0.22, 0.55);
        // 二塁封殺のみ（転送負けの野選＋先の走者だけ封殺）。旧来は野選の残差だけで 5〜20%、
        // issue #797 で旧「一塁のみ」の大半がここへ移る。
        // issue #2061（2026-12-05・オーナー判断）: main でもシードで 60〜67%（4シード平均 64.1%）と上限の手前にあり、
        // 生成が少し変わるだけで 65% を超えた（#2061 で 65.4%）。上限 65%→70%。
        // 2026-12-29: 二塁へ走りながら捕った二塁手・遊撃手が自分で踏むようになり、転送が早まって、封殺だけで終わる場面の一部が併殺へ移った
        // （300試合×10シードの平均で 34.2%→32.6%。併殺 48.8%→51.0%）。範囲は変えず、試合数を 300→2000 に増やした（上の Measure の games。issue #3651 で「一塁のみ」も同じ理由で 2000→6000）。
        Assert.InRange((double)t.FcOnly / t.GroundOuts, 0.30, 0.70);
    }

    [Fact]
    public void LegacyThreshold_WasTakingTheSureOutTooOften()
    {
        // 旧値 0.80 は「一塁のみ」が過半（回帰の対照。値の意味づけを固定する）。
        // 先の走者だけ封殺（issue #797）を止めた状態で測る＝当時の振る舞い。
        var (t, _, _, _) = Measure(0.80, games: 150, forceOnlyMax: 0.0);
        Assert.True(t.FirstOnly > t.Total * 0.50, $"旧値で一塁のみ {100.0 * t.FirstOnly / t.Total:F1}%（想定 >50%）");
    }
}
