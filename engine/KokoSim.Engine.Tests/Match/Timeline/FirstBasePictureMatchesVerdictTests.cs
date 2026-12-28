using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Players;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// 一塁の絵と判定が一致する（issue: 判定境界の校正項を物理層へ移す）。
///
/// <para>従来は判定境界に <c>ForceOutMarginSeconds = 0.60</c> が乗っており、
/// <b>判定の秒は動くのに絵の秒には出ない</b>ため「送球が先に届いた絵なのにセーフ」が構造的に出ていた
/// （実測: 内野安打 1,374件のうち 1,147件＝83.5%・平均 0.37秒先着）。校正項を物理層のもたつき
/// （<c>InfieldHandleJitterMeanSeconds</c>）へ移し、判定を素のタイミング比較へ戻した結果、
/// <b>絵の先着＝判定</b>になる。ここはその不変を母集団で固定する。</para>
/// </summary>
public sealed class FirstBasePictureMatchesVerdictTests
{
    private readonly ITestOutputHelper _out;
    public FirstBasePictureMatchesVerdictTests(ITestOutputHelper output) => _out = output;

    /// <summary>
    /// 一塁送球が絡んだ内野ゴロで、タイムライン上の先着（送球到達 vs 打者の一塁到達）が
    /// 判定（アウト/内野安打）と1件も食い違わない。
    /// </summary>
    [Fact]
    public void ThrowArrivalOrder_NeverContradictsTheCall()
    {
        int outs = 0, hits = 0, contradictions = 0;
        int outChecked = 0, outContradictions = 0;
        double worstSafe = 0, worstOut = 0;

        foreach (var e in Plays())
        {
            if (e.Timeline is null) continue;
            if (e.Result == PlateAppearanceResult.ReachedOnError) continue;   // 受け手の捕球ミスは送球が先着してから弾く＝先着と判定は食い違わない（issue #1836）
            // 打者走者の一塁レッグ（"打" の最初のレッグ）と、一塁への送球
            var leg = e.Timeline.Runners.FirstOrDefault(r => r.Label == "打");
            var throwToFirst = e.Timeline.Ball.FirstOrDefault(
                b => b.Kind == BallSegmentKind.Throw && b.ToBase == "first");
            if (leg is null || throwToFirst is null) continue;

            var throwFirst = throwToFirst.T1 <= leg.T1;   // 絵の上で送球が先着したか
            var called = e.Result != PlateAppearanceResult.InPlayOut;   // 判定はセーフ側か

            if (called && throwFirst)
            {
                contradictions++;
                worstSafe = System.Math.Max(worstSafe, leg.T1 - throwToFirst.T1);
            }
            // アウト側: 打者が一塁でアウト（OutAtEnd）で、一塁への送球が1本だけの打席に限る。
            // 悪送球を拾い直してアウト（#815）など最初の送球でアウトになっていない打席は外す。
            if (!called && leg.OutAtEnd
                && e.Timeline.Ball.Count(b => b.Kind == BallSegmentKind.Throw && b.ToBase == "first") == 1)
            {
                outChecked++;
                if (leg.T1 < throwToFirst.T1)   // アウトなのに打者が先に着く絵
                {
                    outContradictions++;
                    worstOut = System.Math.Max(worstOut, throwToFirst.T1 - leg.T1);
                }
            }
            if (called) hits++; else outs++;
        }

        _out.WriteLine($"一塁の勝負 {outs + hits} 件（アウト {outs} / セーフ {hits}）＝食い違い {contradictions} 件"
                       + (contradictions > 0 ? $"・最悪 {worstSafe:F2}s 先着" : ""));

        Assert.True(outs + hits >= 500, $"一塁の勝負が {outs + hits} 件しか採れていない＝テストが空回り");
        // 食い違いを数えるのはセーフ側だけ＝セーフ（内野安打）が1件も採れないと0件で緑になる。
        Assert.True(hits >= 8, $"セーフ側が {hits} 件しか採れていない＝食い違いの検査が空回り");
        Assert.Equal(0, contradictions);

        _out.WriteLine($"アウト側の検査 {outChecked} 件＝食い違い {outContradictions} 件"
                       + (outContradictions > 0 ? $"・最悪 {worstOut:F2}s 打者が先着" : ""));
        Assert.True(outChecked >= 100, $"アウト側が {outChecked} 件しか採れていない＝検査が空回り");
        Assert.Equal(0, outContradictions);
    }

    /// <summary>
    /// セーフの際どさが一様でない（案B＝表示側のガードでは、境界の帯が一律 0.2 秒差へ潰れていた）。
    /// もたつきが実際の秒として払われるので、走者が勝つ量はプレーごとに散る。
    /// </summary>
    [Fact]
    public void SafeMargins_AreNotAllTheSame()
    {
        // 内野安打（失策を除く）は 50 試合で 7 件前後しか採れない。分位を見るには足りないので、シードを増やして並列に回す
        // （issue #1836。同じシードは同じ試合＝並列でも結果は決まる）。
        // 試合は全員50のチーム同士の共有の試合群（issue #2174 案4）から取る。
        var games = AllFiftyTimelineGames.Games(300);
        var perSeed = new List<double>[games.Length];
        Parallel.For(0, games.Length, i =>
        {
            var list = new List<double>();
            foreach (var e in games[i])
            {
                if (e.Timeline is null || e.Result is PlateAppearanceResult.InPlayOut or PlateAppearanceResult.ReachedOnError) continue;
                var leg = e.Timeline.Runners.FirstOrDefault(x => x.Label == "打");
                var throwToFirst = e.Timeline.Ball.FirstOrDefault(
                    b => b.Kind == BallSegmentKind.Throw && b.ToBase == "first");
                if (leg is null || throwToFirst is null) continue;
                list.Add(throwToFirst.T1 - leg.T1);   // 正＝走者が勝った量
            }
            perSeed[i] = list;
        });
        var margins = perSeed.SelectMany(l => l).ToList();

        Assert.True(margins.Count >= 30, $"内野安打が {margins.Count} 件しか採れていない");
        margins.Sort();
        var p10 = margins[margins.Count / 10];
        var p90 = margins[margins.Count * 9 / 10];
        _out.WriteLine($"走者の勝ち幅[s]: p10 {p10:F2} / p50 {margins[margins.Count / 2]:F2} / p90 {p90:F2}");

        Assert.True(p10 > 0, "セーフなのに走者が勝っていない（判定と絵が食い違っている）");
        Assert.True(p90 - p10 > 0.25,
            $"勝ち幅が {p90 - p10:F2}s に潰れている＝際どさの濃淡が失われている（案Bの症状）");
    }

    /// <summary>
    /// アウト側の手組み（issue #3300）: 足の速い打者＋遠い一塁カバーでも、送球は打者の一塁到達より前に着く絵になる。
    /// 受け手を待つ「間」の上限（走者到達の少し前）が効かないと、送球が打者の後ろへ延びて「アウトなのに打者が先着」になる。
    /// 共有の50試合ではこの組み合わせが出ない（変異で赤くならなかった）ので、打球を手で組む。
    /// </summary>
    [Fact]
    public void OutPicture_FastBatterFarCover_ThrowStillArrivesBeforeBatter()
    {
        var field = new FieldGeometry();
        var fielders = field.StandardAlignment()
            .Select(f => f.Position == FieldPosition.FirstBase
                ? f with { Location = new KokoSim.Engine.Core.Vector3D(f.Location.X, f.Location.Y, f.Location.Z + 25.0) }
                : f)
            .ToList();
        var play = Fielding.FieldingPlayFixtures.InfieldGrounder(
            FieldPosition.SecondBase, throwArriveSeconds: 2.0, batterToFirstSeconds: 2.6);
        var tl = TimelineBuilder.BuildBattedBall(play, fielders, field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));

        var leg = tl.Runners.First(r => r.Label == "打");
        var thr = tl.Ball.Single(b => b.Kind == BallSegmentKind.Throw && b.ToBase == "first");
        Assert.True(thr.T1 <= leg.T1, $"アウトなのに打者が先に着く絵: 送球 {thr.T1:F2}s / 打者 {leg.T1:F2}s");
    }

    // ---- 補助 ----

    private static IEnumerable<PlayLogEntry> Plays()
    {
        // issue #1802: 外野の判定の見直しで40試合の件数が下限を割ったので 40→50。issue #3434 で内野安打が減ったので 50→80。試合は共有の試合群（issue #2174 案4）。
        return AllFiftyTimelineGames.Plays(80);
    }


}
