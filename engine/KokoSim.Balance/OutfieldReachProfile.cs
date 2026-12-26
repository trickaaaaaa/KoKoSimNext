using System.Globalization;
using System.Text;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;

namespace KokoSim.Balance;

public static partial class AtBatSimulation
{
    /// <summary>
    /// 外野手の到達の実測（issue #1802）。飛球・ライナー（<see cref="FieldingPlay.IsFly"/>）のうち
    /// 外野の深さ（<see cref="FieldingCoefficients.InfieldDepthM"/>超）に落ちる／捕られる打球を、
    /// 「捕球に必要な距離」×「滞空時間」の格子に積んで、各マスの捕球率を出す。
    ///
    /// <para>この2軸（distance needed × opportunity time）は MLB Statcast の Catch Probability モデルと
    /// 同じ軸＝実測の参考値と直接比べられる（出典は <see cref="OutfieldReachProfile.ToMarkdown"/> に記載）。
    /// 「向き」は最寄りの定位置から見た落下点の方向を、定位置→本塁の逆（外向き半径）となす角で
    /// 前（charge・本塁寄り）/後（back・フェンス寄り）/横 の3つに分ける。<c>--csv</c> で1打球1行の生データも出せる
    /// （Statcast の個別の参考点のそばを細かく比べるため）。</para>
    /// </summary>
    public sealed record OutfieldReachProfile
    {
        public const double TimeBinWidthSeconds = 0.5;
        public const double TimeBinMinSeconds = 1.5;
        public const int TimeBinCount = 9; // 1.5〜6.0s

        public const double DistBinWidthM = 3.0;
        public const int DistBinCount = 11; // 0〜33m

        /// <summary>0=前（charge）, 1=後（back）, 2=横。</summary>
        public const int DirCount = 3;

        public static readonly string[] DirLabels = { "前(charge)", "後(back)", "横" };

        /// <summary>[timeBin, distBin, dir] 機会の総数。</summary>
        public required int[,,] Opportunities { get; init; }
        /// <summary>[timeBin, distBin, dir] 捕球できた数。</summary>
        public required int[,,] Caught { get; init; }

        /// <summary>[dir] 総数・捕球数（方向別の全体率）。</summary>
        public required int[] DirTotal { get; init; }
        public required int[] DirCaught { get; init; }

        /// <summary>距離の階級の見出し。最後の階級は範囲の外（33m以上）も入るので「〜」で書く（issue #3093）。</summary>
        public static string DistLabel(int di)
            => di == DistBinCount - 1
                ? $"{di * DistBinWidthM:F0}m〜"
                : $"{di * DistBinWidthM:F0}-{(di + 1) * DistBinWidthM:F0}m";

        /// <summary>滞空時間の階級の見出し。両端の階級は範囲の外も入る（最初は「〜2.0」・最後は「5.5〜」）。</summary>
        public static string TimeLabel(int t)
            => t == 0 ? $"〜{TimeBinMinSeconds + TimeBinWidthSeconds:F1}"
             : t == TimeBinCount - 1 ? $"{TimeBinMinSeconds + t * TimeBinWidthSeconds:F1}〜"
             : $"{TimeBinMinSeconds + t * TimeBinWidthSeconds:F1}-{TimeBinMinSeconds + (t + 1) * TimeBinWidthSeconds:F1}";

        private static double Rate(int a, int b) => b > 0 ? (double)a / b : double.NaN;

        public string ToMarkdown()
        {
            var c = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();

            sb.AppendLine("## 方向別の全体捕球率（issue #1802・機会＝外野の深さに落ちた・捕られた飛球〔落ちた安打を含む〕／捕球＝アウトにした数）");
            sb.AppendLine();
            sb.AppendLine("外野の深さの飛球・ライナー（機会には落ちた安打も入る。「捕球」＝アウトにした数だけ）の捕球率。向きの全体率は母集団（距離・滞空の分布）の違いを含むので、");
            sb.AppendLine("向きそのものの差は下の「同じマスでの向き別捕球率」で見る。");
            sb.AppendLine();
            sb.AppendLine("| 向き | 機会 | 捕球 | 捕球率 |");
            sb.AppendLine("|---|---:|---:|---:|");
            for (var d = 0; d < DirCount; d++)
            {
                sb.AppendLine(c, $"| {DirLabels[d]} | {DirTotal[d]} | {DirCaught[d]} | {Rate(DirCaught[d], DirTotal[d]):P1} |");
            }
            sb.AppendLine();

            sb.AppendLine("## 距離×滞空時間の捕球率格子（方向計）");
            sb.AppendLine();
            sb.AppendLine("行＝捕球に詰める距離[m]（定位置からの直線距離）、列＝滞空時間[s]。");
            sb.AppendLine("MLB Statcast の Catch Probability と同じ2軸（distance needed × opportunity time。出典:");
            sb.AppendLine("[MLB Glossary: Catch Probability](https://www.mlb.com/glossary/statcast/catch-probability)）。");
            sb.AppendLine("Statcast の opportunity time は投球リリースから数えるため、接触basisの本表の滞空時間より");
            sb.AppendLine("0.4〜0.5秒ほど長く出る（投球の飛行時間ぶんが足される。Statcast の時間から引いて、この表の列を読む。例: 投球から 2.7秒 ≒ 打ってから 2.28秒）。");
            sb.AppendLine();
            sb.Append("| 距離\\\\滞空 |");
            for (var t = 0; t < TimeBinCount; t++)
                sb.Append(c, $" {TimeLabel(t)} |");
            sb.AppendLine();
            sb.Append("|---|");
            for (var t = 0; t < TimeBinCount; t++) sb.Append("---:|");
            sb.AppendLine();
            for (var di = 0; di < DistBinCount; di++)
            {
                sb.Append(c, $"| {DistLabel(di)} |");
                for (var t = 0; t < TimeBinCount; t++)
                {
                    var n = 0; var k = 0;
                    for (var d = 0; d < DirCount; d++) { n += Opportunities[t, di, d]; k += Caught[t, di, d]; }
                    if (n > 0) sb.Append(c, $" {Rate(k, n):P0}(n={n}) |");
                    else sb.Append(" - |");
                }
                sb.AppendLine();
            }
            sb.AppendLine();

            sb.AppendLine("## 同じマスでの向き別捕球率");
            sb.AppendLine();
            sb.AppendLine("上の「方向別の全体捕球率」は向きごとに打球の母集団（距離・滞空時間の分布）が違う交絡を");
            sb.AppendLine("含む（charge は短いライナー中心で元々きわどい球が多い）。同じ距離×滞空時間のマス内で");
            sb.AppendLine("前/後/横を比べれば交絡を除ける。各マス3方向とも n≥20 のものだけ出す。");
            sb.AppendLine();
            sb.AppendLine("| 距離 | 滞空 | 前(charge) | 後(back) | 横 |");
            sb.AppendLine("|---|---|---:|---:|---:|");
            for (var di = 0; di < DistBinCount; di++)
            {
                for (var t = 0; t < TimeBinCount; t++)
                {
                    if (Opportunities[t, di, 0] < 20 || Opportunities[t, di, 1] < 20 || Opportunities[t, di, 2] < 20) continue;
                    var distLabel = DistLabel(di);
                    var timeLabel = TimeLabel(t);
                    sb.AppendLine(c, $"| {distLabel} | {timeLabel} | "
                        + $"{Rate(Caught[t, di, 0], Opportunities[t, di, 0]):P0}(n={Opportunities[t, di, 0]}) | "
                        + $"{Rate(Caught[t, di, 1], Opportunities[t, di, 1]):P0}(n={Opportunities[t, di, 1]}) | "
                        + $"{Rate(Caught[t, di, 2], Opportunities[t, di, 2]):P0}(n={Opportunities[t, di, 2]}) |");
                }
            }
            sb.AppendLine();
            return sb.ToString();
        }
    }

    public static OutfieldReachProfile RunOutfieldReachProfile(
        int atBats, ulong seed, string? coefficientsPath = null, FieldGeometry? field = null, string? csvPath = null)
    {
        // 1打球1行の生データ（参考値の点のそばを細かく見るため。任意）。
        var rows = csvPath is null ? null : new System.Collections.Concurrent.ConcurrentBag<string>();
        var ctx = BuildContext(coefficientsPath, field);
        var root = new Xoshiro256Random(seed);
        var forks = new IRandomSource[atBats];
        for (var i = 0; i < atBats; i++) forks[i] = root.Fork((ulong)i);

        var outfieldStd = new List<Vector3D>();
        foreach (var f in ctx.Fielders)
        {
            if (f.Position is FieldPosition.LeftField or FieldPosition.CenterField or FieldPosition.RightField)
                outfieldStd.Add(f.Location);
        }

        const int timeBins = OutfieldReachProfile.TimeBinCount;
        const int distBins = OutfieldReachProfile.DistBinCount;
        const int dirs = OutfieldReachProfile.DirCount;
        var width = timeBins * distBins * dirs;
        var totalOpp = new int[width];
        var totalCaught = new int[width];
        var gate = new object();

        Parallel.For(0, atBats,
            () => (new int[width], new int[width]),
            (i, _, local) =>
            {
                var (localOpp, localCaught) = local;
                var rng = forks[i];
                var batter = SampleBatter(rng);
                var pitcher = SamplePitcher(rng);
                var detailed = AtBatResolver.ResolveDetailed(batter, pitcher, ctx, rng);
                if (detailed.Play is not { IsFly: true } play) return local;

                var range = Math.Sqrt(play.LandingX * play.LandingX + play.LandingZ * play.LandingZ);
                if (range <= ctx.Fielding.InfieldDepthM) return local; // 内野深さ以内は対象外（issue #1802は外野）

                // 最寄りの外野定位置。
                var best = outfieldStd[0];
                var bestD2 = double.MaxValue;
                foreach (var p in outfieldStd)
                {
                    var dx0 = play.LandingX - p.X;
                    var dz0 = play.LandingZ - p.Z;
                    var d2 = dx0 * dx0 + dz0 * dz0;
                    if (d2 < bestD2) { bestD2 = d2; best = p; }
                }

                var dx = play.LandingX - best.X;
                var dz = play.LandingZ - best.Z;
                var dist = Math.Sqrt(dx * dx + dz * dz);
                var radialLen = Math.Sqrt(best.X * best.X + best.Z * best.Z);
                var dir = 2; // 横（既定）
                if (radialLen > 1e-6 && dist > 1e-6)
                {
                    var radialUnitX = best.X / radialLen;
                    var radialUnitZ = best.Z / radialLen;
                    var along = dx * radialUnitX + dz * radialUnitZ; // +=後(back)寄り, -=前(charge)寄り
                    var cosAngle = along / dist;
                    if (cosAngle >= 0.70) dir = 1;      // 後（back・なす角約45°以内）
                    else if (cosAngle <= -0.70) dir = 0; // 前（charge）
                }

                var tb = Math.Clamp(
                    (int)((play.HangTimeSeconds - OutfieldReachProfile.TimeBinMinSeconds) / OutfieldReachProfile.TimeBinWidthSeconds),
                    0, timeBins - 1);
                var db = Math.Clamp((int)(dist / OutfieldReachProfile.DistBinWidthM), 0, distBins - 1);
                var idx = (tb * distBins + db) * dirs + dir;
                localOpp[idx]++;
                rows?.Add(string.Create(CultureInfo.InvariantCulture,
                    $"{i},{dist:F2},{play.HangTimeSeconds:F3},{dir},{(play.Result == BattedBallResult.Out ? 1 : 0)},{play.FielderRole},{play.CatchMarginSeconds:F3}"));
                if (play.Result == BattedBallResult.Out) localCaught[idx]++;
                return (localOpp, localCaught);
            },
            local =>
            {
                lock (gate)
                {
                    for (var k = 0; k < width; k++) { totalOpp[k] += local.Item1[k]; totalCaught[k] += local.Item2[k]; }
                }
            });

        var opp3 = new int[timeBins, distBins, dirs];
        var caught3 = new int[timeBins, distBins, dirs];
        var dirTotal = new int[dirs];
        var dirCaught = new int[dirs];
        for (var t = 0; t < timeBins; t++)
            for (var di = 0; di < distBins; di++)
                for (var d = 0; d < dirs; d++)
                {
                    var idx = (t * distBins + di) * dirs + d;
                    opp3[t, di, d] = totalOpp[idx];
                    caught3[t, di, d] = totalCaught[idx];
                    dirTotal[d] += totalOpp[idx];
                    dirCaught[d] += totalCaught[idx];
                }

        if (rows is not null)
        {
            var ordered = rows.OrderBy(r => int.Parse(r[..r.IndexOf(',')], CultureInfo.InvariantCulture));
            OutputFile.WriteAllLines(csvPath!, new[] { "ab,dist_m,hang_s,dir,caught,role,catch_margin_s" }.Concat(ordered));
        }

        return new OutfieldReachProfile
        {
            Opportunities = opp3,
            Caught = caught3,
            DirTotal = dirTotal,
            DirCaught = dirCaught,
        };
    }
}
