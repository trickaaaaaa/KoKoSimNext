using System.Globalization;
using System.Text;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Roster;

namespace KokoSim.Balance;

/// <summary>
/// 相手校（AI校）の控えに捕手がいない学校の割合の計測（issue #3254・#3038 項目3の切り出し）。測るだけで係数も選び方も変えない。
/// 控え野手は <see cref="AiTeamBuilder"/> が FielderScore 上位から守備位置を見ずに取る。先発の捕手が怪我・退場したとき
/// 控えに捕手がいないと誰かが代わりに捕手をやる＝その割合を強さ別に出す。実ゲームと同じ永続ロスター
/// （<see cref="AiRosterFactory.Bootstrap"/>＋<see cref="AiTeamBuilder.Build"/>）で組む。
/// </summary>
public static class AiBenchCatcherProbe
{
    private static readonly double[] Strengths = { 25, 35, 45, 55, 65, 75 };
    private static readonly int[] Thresholds = { 30, 40, 50, 60 };

    public static string Report(int schools, ulong seed)
    {
        var c = CultureInfo.InvariantCulture;
        var deps = new AiRosterDeps();
        var sb = new StringBuilder();
        sb.AppendLine("# 相手校の控えに捕手がいない学校の割合（issue #3254）");
        sb.AppendLine();
        sb.AppendLine(c, $"- 強さ {Strengths.Length} 段 × {schools} 校（Bootstrap 直後・1年目）／ 係数: C#既定 ／ seed引数 {seed}（学校IDの開始位置）");
        sb.AppendLine("- 「ラベル捕手」＝控えの Position（最良適性の守備位置）が捕手。「適性N以上」＝控えの誰かの捕手適性が N 以上");
        sb.AppendLine();
        sb.Append("| 強さ | 校数 | 控え人数(平均) | ラベル捕手なし |");
        foreach (var t in Thresholds) sb.Append(c, $" 捕手適性{t}以上なし |");
        sb.AppendLine();
        sb.Append("|---|---|---|---|");
        foreach (var _ in Thresholds) sb.Append("---|");
        sb.AppendLine();

        var allNoLabel = 0;
        var allTotal = 0;
        var allNoApt = new int[Thresholds.Length];
        foreach (var s in Strengths)
        {
            var noLabel = 0;
            var noApt = new int[Thresholds.Length];
            var benchSum = 0;
            for (var k = 0; k < schools; k++)
            {
                var id = (int)(seed % 1000) + k + 1;
                var school = new School { Id = id, Name = "架空" + id, PrefectureId = 13, Strength = s, Fame = 45 };
                var team = AiTeamBuilder.Build(AiRosterFactory.Bootstrap(school, 1, deps), school, 1, deps);
                var bench = team.Reserves.Where(p => p.Position != FieldPosition.Pitcher).ToList();
                benchSum += bench.Count;
                if (!bench.Any(p => p.Position == FieldPosition.Catcher)) noLabel++;
                for (var i = 0; i < Thresholds.Length; i++)
                    if (!bench.Any(p => CatcherApt(p) >= Thresholds[i])) noApt[i]++;
            }
            allNoLabel += noLabel;
            allTotal += schools;
            sb.Append(c, $"| {s:0} | {schools} | {(double)benchSum / schools:0.0} | {Pct(noLabel, schools)} |");
            for (var i = 0; i < Thresholds.Length; i++)
            {
                allNoApt[i] += noApt[i];
                sb.Append(c, $" {Pct(noApt[i], schools)} |");
            }
            sb.AppendLine();
        }
        sb.Append(c, $"| 全体 | {allTotal} | - | {Pct(allNoLabel, allTotal)} |");
        for (var i = 0; i < Thresholds.Length; i++) sb.Append(c, $" {Pct(allNoApt[i], allTotal)} |");
        sb.AppendLine();
        return sb.ToString();
    }

    private static int CatcherApt(KokoSim.Engine.Players.Player p)
        => p.PositionAptitudes is { } a && a.Count > (int)FieldPosition.Catcher ? a[(int)FieldPosition.Catcher] : 0;

    private static string Pct(int n, int total)
        => string.Create(CultureInfo.InvariantCulture, $"{n}/{total} ({100.0 * n / System.Math.Max(1, total):0.0}%)");
}
