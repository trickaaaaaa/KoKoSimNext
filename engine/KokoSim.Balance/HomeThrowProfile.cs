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
        sb.AppendLine();
        AppendSendStudy(sb, all);
        return sb.ToString();
    }

    // ── 送る判断と時計の内訳（issue #2333）。単打の二塁走者・長打の一塁走者・犠飛を、アウト数・走塁・見込み・
    //    方向で切り、走者と守備の秒の中央値を並べる。
    private static void AppendSendStudy(StringBuilder sb, List<HomeThrowSample> all)
    {
        var c = CultureInfo.InvariantCulture;
        var scenes = new (string Name, List<HomeThrowSample> Xs)[]
        {
            (SceneNames[0], all.Where(x => x.Scene == HomeThrowScene.Single && x.FromBase == 2 && x.RunnerSeconds > 0).ToList()),
            (SceneNames[1], all.Where(x => x.Scene == HomeThrowScene.Double && x.FromBase == 1 && x.RunnerSeconds > 0).ToList()),
            (SceneNames[2], all.Where(x => x.Scene == HomeThrowScene.TagUp && x.RunnerSeconds > 0).ToList()),
        };

        sb.AppendLine("# 送る判断と時計の内訳（issue #2333）");
        sb.AppendLine();
        sb.AppendLine("## アウト数別");
        sb.AppendLine();
        sb.AppendLine("| 場面 | アウト | 機会 | 送った率 | 三塁（手前）で止まった率 | 本塁で刺した（送った中） | 生還率（機会の中） |");
        sb.AppendLine("|---|---:|---:|---:|---:|---:|---:|");
        foreach (var (name, xs) in scenes)
            for (var o = 0; o <= 2; o++)
                SendRow(sb, name, o.ToString(c), xs.Where(x => x.Outs == o).ToList());
        sb.AppendLine();

        sb.AppendLine("## 走塁（Baserunning）別・単打の二塁走者");
        sb.AppendLine();
        sb.AppendLine("| 場面 | 走塁 | 機会 | 送った率 | 三塁で止まった率 | 本塁で刺した（送った中） | 生還率（機会の中） |");
        sb.AppendLine("|---|---:|---:|---:|---:|---:|---:|");
        int[] edges = { 0, 35, 45, 55, 65, 101 };
        for (var k = 0; k < edges.Length - 1; k++)
        {
            var lo = edges[k]; var hi = edges[k + 1];
            SendRow(sb, SceneNames[0], hi > 100 ? $"{lo}〜" : lo == 0 ? $"〜{hi - 1}" : $"{lo}〜{hi - 1}",
                scenes[0].Xs.Where(x => x.RunnerBaserunning >= lo && x.RunnerBaserunning < hi).ToList());
        }
        sb.AppendLine();

        sb.AppendLine("## 生還の見込み（送る判断に使う値）の分布");
        sb.AppendLine();
        sb.AppendLine("| 場面 | 〜0.3 | 0.3〜0.5 | 0.5〜0.7 | 0.7〜0.9 | 0.9〜0.97 | 0.97〜 | 見込みの中央値 |");
        sb.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|");
        double[] pe = { 0, 0.3, 0.5, 0.7, 0.9, 0.97, 1.01 };
        foreach (var (name, xs) in scenes)
        {
            var row = new StringBuilder(name).Append(" |");
            for (var k = 0; k < pe.Length - 1; k++)
            {
                var n = xs.Count(x => x.Probability >= pe[k] && x.Probability < pe[k + 1]);
                row.Append(c, $" {Rate(n, xs.Count):P0} |");
            }
            row.Append(c, $" {Median(xs.Select(x => x.Probability)):0.00} |");
            sb.AppendLine("| " + row);
        }
        sb.AppendLine();

        sb.AppendLine("## 走者と守備の秒の内訳（中央値・打った瞬間＝0秒）");
        sb.AppendLine();
        sb.AppendLine("margin＝（守備がタッチを終える秒 − 走者が本塁に着く秒）＋校正項。正＝セーフ寄り。見込み＝logistic(margin ÷ 幅)。");
        sb.AppendLine();
        sb.AppendLine("| 場面 | 方向 | 機会 | 捕った | 投げた | 本塁に届いた | タッチを終える | 走者が着く | 物理の差（守備−走者） | 校正項 | margin | 見込み | 生還率 |");
        sb.AppendLine("|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
        foreach (var (name, xs) in scenes)
        {
            TimeRow(sb, name, "全体", xs);
            TimeRow(sb, name, "左（左翼側）", xs.Where(x => Direction(x) < -15).ToList());
            TimeRow(sb, name, "中", xs.Where(x => Direction(x) >= -15 && Direction(x) <= 15).ToList());
            TimeRow(sb, name, "右（右翼側）", xs.Where(x => Direction(x) > 15).ToList());
        }
        sb.AppendLine();
        sb.AppendLine("方向は処理点の角度（本塁から見て中堅＝0°・左翼線−45°・右翼線＋45°）。単打は「左/中/右前」、外野の定位置かどうかは問わない。");
        sb.AppendLine();

        sb.AppendLine("## 物理の差（校正項を入れる前）の分布・単打の二塁走者");
        sb.AppendLine();
        sb.AppendLine("| 物理の差[s] | 機会 | 割合 | 送った率 | 生還率 |");
        sb.AppendLine("|---|---:|---:|---:|---:|");
        double[] de = { -9, -1.0, -0.6, -0.3, 0.0, 0.3, 0.6, 1.0, 9 };
        var single = scenes[0].Xs;
        for (var k = 0; k < de.Length - 1; k++)
        {
            var b = single.Where(x => Physical(x) >= de[k] && Physical(x) < de[k + 1]).ToList();
            var label = de[k] <= -9 ? $"〜{de[k + 1]:0.0}" : de[k + 1] >= 9 ? $"{de[k]:0.0}〜" : $"{de[k]:0.0}〜{de[k + 1]:0.0}";
            sb.AppendLine(c, $"| {label} | {b.Count} | {Rate(b.Count, single.Count):P0} | {Rate(b.Count(x => x.Sent), b.Count):P0} | {Rate(b.Count(Scored), b.Count):P0} |");
        }
        sb.AppendLine();
    }

    private static double Physical(HomeThrowSample x) => x.TagDoneAtSeconds - x.RunnerSeconds;

    private static double Direction(HomeThrowSample x)
    {
        // 処理点の向き（本塁から見て +Z＝中堅・−X＝左翼側）
        return Math.Atan2(x.FieldedX, x.FieldedZ) * 180.0 / Math.PI;
    }

    private static bool Scored(HomeThrowSample x) => x.Sent && !IsOut(x);

    private static void SendRow(StringBuilder sb, string name, string key, List<HomeThrowSample> xs)
    {
        var c = CultureInfo.InvariantCulture;
        var sent = xs.Count(x => x.Sent);
        var outs = xs.Count(x => x.Sent && IsOut(x));
        sb.AppendLine(c, $"| {name} | {key} | {xs.Count} | {Rate(sent, xs.Count):P1} | {Rate(xs.Count - sent, xs.Count):P1} | "
                         + $"{Rate(outs, sent):P1} | {Rate(sent - outs, xs.Count):P1} |");
    }

    private static void TimeRow(StringBuilder sb, string name, string dir, List<HomeThrowSample> xs)
    {
        var c = CultureInfo.InvariantCulture;
        if (xs.Count == 0) { sb.AppendLine(c, $"| {name} | {dir} | 0 | — | — | — | — | — | — | — | — | — | — |"); return; }
        sb.AppendLine(c, $"| {name} | {dir} | {xs.Count} | {Median(xs.Select(x => x.FieldedAtSeconds)):0.00} | {Median(xs.Select(x => x.ReleaseAtSeconds)):0.00} | "
                         + $"{Median(xs.Select(x => x.ArriveAtSeconds)):0.00} | {Median(xs.Select(x => x.TagDoneAtSeconds)):0.00} | {Median(xs.Select(x => x.RunnerSeconds)):0.00} | "
                         + $"{Median(xs.Select(Physical)):+0.00;-0.00} | {Median(xs.Select(x => x.BiasSeconds)):+0.00;-0.00} | {Median(xs.Select(x => x.MarginSeconds)):+0.00;-0.00} | "
                         + $"{Median(xs.Select(x => x.Probability)):0.00} | {Rate(xs.Count(Scored), xs.Count):P0} |");
    }

    private static double Median(IEnumerable<double> values)
    {
        var a = values.OrderBy(v => v).ToArray();
        if (a.Length == 0) return 0.0;
        return a.Length % 2 == 1 ? a[a.Length / 2] : (a[a.Length / 2 - 1] + a[a.Length / 2]) / 2.0;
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
