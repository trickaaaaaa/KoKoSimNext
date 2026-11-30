using System.Globalization;
using System.Text;
using KokoSim.Engine.Match.Game;

namespace KokoSim.Balance;

/// <summary>
/// 外野からの本塁送球の内訳（issue #1862）。フルゲームを回し、本塁への突入1件ごとに
/// 「送った／自重した・直接返球か中継か・送球の距離と肩・結果」を数える。
/// 観測は <see cref="HomeThrowProbe"/> から受ける（乱数を引かず結果を変えない）。
/// </summary>
public static class HomeThrowProfile
{
    private static readonly string[] SceneNames = { "単打（二塁→本塁）", "長打（一塁→本塁）", "犠飛（三塁のタッチアップ）" };
    private static readonly double[] DistanceEdgesM = { 0, 50, 60, 70, 80, 90, 999 };
    private static readonly double[] SpeedEdgesMps = { 0, 28, 30, 32, 34, 36, 999 };

    public static string Run(int games, ulong seed, string? coefficientsPath, bool useTacticsBrain)
    {
        var samples = new List<HomeThrowSample>();
        var gate = new object();
        HomeThrowProbe.Sink = x => { lock (gate) samples.Add(x); };
        try
        {
            GameSimulation.Run(games, seed, coefficientsPath, useTacticsBrain: useTacticsBrain);
        }
        finally
        {
            HomeThrowProbe.Sink = null;
        }
        return Report(samples, games, seed, useTacticsBrain);
    }

    private static string Report(List<HomeThrowSample> all, int games, ulong seed, bool tactics)
    {
        var c = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine("# 外野からの本塁送球の内訳（issue #1862）");
        sb.AppendLine();
        sb.AppendLine(c, $"{games} 試合・seed {seed}・采配AI {(tactics ? "あり" : "なし")}。本塁への突入（走者が本塁を狙える場面）{all.Count} 件。");
        sb.AppendLine("「主な場面」は単打の二塁走者・長打の一塁走者・犠飛の三塁走者だけを数える（それ以外の走者は下の全体に含む）。");
        sb.AppendLine();

        sb.AppendLine("## 場面別");
        sb.AppendLine();
        sb.AppendLine("| 場面 | 突入の機会 | 送った | 送った率 | 直接返球 | 中継 | 直接の割合 | 本塁で刺した | 補殺率（送った中） | 生還率（機会の中） |");
        sb.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
        Row(sb, "全体", all);
        Row(sb, SceneNames[0], all.Where(x => x.Scene == HomeThrowScene.Single && x.FromBase == 2).ToList());
        Row(sb, SceneNames[1], all.Where(x => x.Scene == HomeThrowScene.Double && x.FromBase == 1).ToList());
        Row(sb, SceneNames[2], all.Where(x => x.Scene == HomeThrowScene.TagUp).ToList());
        sb.AppendLine();
        sb.AppendLine("- 直接返球／中継は、その送球が中継を挟むか（`HomePlayResolver.NeedsRelay`）。自重した機会にも「投げたらどちらだったか」を数える");
        sb.AppendLine("- 本塁で刺した＝本塁での憤死（悪送球でセーフになったものは含まない）");
        sb.AppendLine();

        var sent = all.Where(x => x.Sent).ToList();
        sb.AppendLine("## 送球の距離別（送った送球）");
        sb.AppendLine();
        sb.AppendLine("| 距離 | 送球 | 直接返球 | 直接の割合 | 本塁で刺した | 補殺率 |");
        sb.AppendLine("|---|---:|---:|---:|---:|---:|");
        for (var k = 0; k < DistanceEdgesM.Length - 1; k++)
        {
            var lo = DistanceEdgesM[k]; var hi = DistanceEdgesM[k + 1];
            var b = sent.Where(x => x.DistanceM >= lo && x.DistanceM < hi).ToList();
            var direct = b.Count(x => !x.HasRelay);
            var outs = b.Count(IsOut);
            sb.AppendLine(c, $"| {Label(lo, hi, "m")} | {b.Count} | {direct} | {Rate(direct, b.Count):P0} | {outs} | {Rate(outs, b.Count):P1} |");
        }
        sb.AppendLine();

        sb.AppendLine("## 肩（送球速度）別の直接返球の割合（送った送球・距離帯ごと）");
        sb.AppendLine();
        var head = new StringBuilder("| 送球速度 | 送球 |");
        var line = new StringBuilder("|---|---:|");
        for (var k = 0; k < DistanceEdgesM.Length - 1; k++)
        {
            head.Append(c, $" {Label(DistanceEdgesM[k], DistanceEdgesM[k + 1], "m")} |");
            line.Append("---:|");
        }
        sb.AppendLine(head.ToString());
        sb.AppendLine(line.ToString());
        for (var j = 0; j < SpeedEdgesMps.Length - 1; j++)
        {
            var slo = SpeedEdgesMps[j]; var shi = SpeedEdgesMps[j + 1];
            var bySpeed = sent.Where(x => x.ThrowSpeedMps >= slo && x.ThrowSpeedMps < shi).ToList();
            var row = new StringBuilder(string.Create(c, $"| {Label(slo, shi, "m/s")} | {bySpeed.Count} |"));
            for (var k = 0; k < DistanceEdgesM.Length - 1; k++)
            {
                var lo = DistanceEdgesM[k]; var hi = DistanceEdgesM[k + 1];
                var b = bySpeed.Where(x => x.DistanceM >= lo && x.DistanceM < hi).ToList();
                row.Append(b.Count == 0 ? " — |" : string.Create(c, $" {Rate(b.Count(x => !x.HasRelay), b.Count):P0}（{b.Count}） |"));
            }
            sb.AppendLine(row.ToString());
        }
        sb.AppendLine();
        sb.AppendLine("送球速度の目安: 肩20≈28m/s・肩50≈32m/s・肩80≈36m/s（`FielderAttributes.ThrowSpeedMps`）。");
        return sb.ToString();
    }

    private static void Row(StringBuilder sb, string name, List<HomeThrowSample> xs)
    {
        var c = CultureInfo.InvariantCulture;
        var sent = xs.Where(x => x.Sent).ToList();
        var direct = sent.Count(x => !x.HasRelay);
        var relay = sent.Count - direct;
        var outs = sent.Count(IsOut);
        var scored = sent.Count - outs;
        sb.AppendLine(c, $"| {name} | {xs.Count} | {sent.Count} | {Rate(sent.Count, xs.Count):P1} | {direct} | {relay} | "
                         + $"{Rate(direct, sent.Count):P1} | {outs} | {Rate(outs, sent.Count):P1} | {Rate(scored, xs.Count):P1} |");
    }

    private static bool IsOut(HomeThrowSample x) => x.Outcome == HomePlayResolver.HomeThrowOutcome.OutAtHome;
    private static double Rate(int n, int d) => d == 0 ? 0.0 : (double)n / d;
    private static string Label(double lo, double hi, string unit)
        => hi >= 999 ? string.Create(CultureInfo.InvariantCulture, $"{lo:0}{unit}〜")
            : lo <= 0 ? string.Create(CultureInfo.InvariantCulture, $"〜{hi:0}{unit}")
            : string.Create(CultureInfo.InvariantCulture, $"{lo:0}〜{hi:0}{unit}");
}
