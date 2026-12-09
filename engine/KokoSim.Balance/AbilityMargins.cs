using System.Globalization;
using System.Text;
using KokoSim.Config;

namespace KokoSim.Balance;

/// <summary>
/// 能力感度の判定の余裕（issue #2216・<c>ability-sweep --margins</c>）。能力ごとに一番きわどい判定が、揺れ（1σ）の何倍の余裕で
/// 期待（yaml の <c>min</c>／<c>max_abs</c>）を満たしているかと、余裕が <see cref="TargetZ"/> 残る最小の試合数を出す。
/// yaml の <c>games:</c>（能力ごとの試合数）を決め直すときの表。揺れは、得点が <see cref="AbilityMetricMatrix.RunsDiffStdErr"/>
/// （√2×3.2÷√試合数）、指標が両端の標準誤差を合わせたもの。揺れは試合数の平方根に反比例するとして、ほかの試合数へ引き伸ばす。
/// </summary>
public static class AbilityMargins
{
    /// <summary>この倍率の余裕が残れば、1回の偶然の外れは約0.1%（片側）。</summary>
    public const double TargetZ = 3.0;

    /// <summary>試合数の段（この中から足りる最小を選ぶ）。1000 を超える段は、指標の見張りが無く得点だけで見る能力用（#2229）。</summary>
    public static readonly int[] GameSteps = { 250, 500, 750, 1000, 1500, 2000, 3000 };

    /// <summary>段の逆転（指標の期待）のある能力の試合数の下限。段の掃引の先頭を使い回すため、これより少なくできない（オーナー決定 2026-12-09）。</summary>
    public const int LadderFloor = 500;

    /// <summary>
    /// 1つの判定の余裕。<see cref="Slack"/>＝期待を満たしている量（効き−下限、不変は上限−|差|）、<see cref="Sigma"/>＝測った試合数での揺れ、
    /// <see cref="Z"/>＝Slack÷Sigma。<see cref="GamesForTarget"/>＝余裕が <see cref="TargetZ"/> になる試合数（満たしていなければ null）。
    /// </summary>
    public sealed record Row(string Ability, string Side, double Effect, double Limit, bool Invariant, int Games, double Sigma)
    {
        public double Slack => Invariant ? Limit - Math.Abs(Effect) : Effect - Limit;
        public double Z => Sigma > 0 ? Slack / Sigma : double.PositiveInfinity;
        public double? GamesForTarget => Slack > 0 && Sigma > 0 ? Games * Math.Pow(TargetZ * Sigma / Slack, 2) : null;

        /// <summary><paramref name="games"/> 試合で測ったときの余裕（揺れを試合数の平方根で引き伸ばす）。</summary>
        public double ZAt(int games) => Sigma > 0 ? Slack / (Sigma * Math.Sqrt((double)Games / games)) : double.PositiveInfinity;
    }

    /// <summary>判定ごとの余裕。揺れが出ない指標（値の出た組が足りない）は載せない。</summary>
    public static IReadOnlyList<Row> Compute(AbilitySweep.Result r, AbilitySensitivityTargets targets)
    {
        var cells = r.Abilities.ToDictionary(a => a.Condition.Id, a => (a.Low, a.High));
        var rows = new List<Row>();
        foreach (var v in AbilitySweep.Evaluate(r, targets))
        {
            if (double.IsNaN(v.Effect) || !cells.TryGetValue(v.Ability, out var c)) continue;
            double sigma;
            if (v.Side is "offense" or "defense")
            {
                sigma = AbilityMetricMatrix.RunsDiffStdErr(c.Low.Games);
            }
            else
            {
                var metricId = v.Side[(v.Side.IndexOf(':') + 1)..];
                if (AbilitySweep.StdErrOf(c.Low, metricId) is not { } a || AbilitySweep.StdErrOf(c.High, metricId) is not { } b) continue;
                sigma = Math.Sqrt(a * a + b * b);
            }
            rows.Add(new Row(v.Ability, v.Side, v.Effect, v.MinRuns, v.Invariant, c.Low.Games, sigma));
        }
        return rows;
    }

    /// <summary>能力ごとに一番きわどい判定（余裕の小さい順）。</summary>
    public static IReadOnlyList<Row> Tightest(IReadOnlyList<Row> rows)
        => rows.GroupBy(x => x.Ability).Select(g => g.OrderBy(x => x.Z).First()).OrderBy(x => x.Z).ToList();

    /// <summary>
    /// 余裕が <see cref="TargetZ"/> 残る最小の段（<see cref="GameSteps"/>）で、<paramref name="floor"/> 以上。一番上の段でも足りなければ null。
    /// </summary>
    public static int? SufficientStep(Row row, int floor = 0)
        => row.GamesForTarget is { } need ? GameSteps.Cast<int?>().FirstOrDefault(s => s >= need && s >= floor) : null;

    public static string Report(AbilitySweep.Result r, AbilitySensitivityTargets targets, int defaultGames)
    {
        var c = CultureInfo.InvariantCulture;
        var tight = Tightest(Compute(r, targets));
        var sb = new StringBuilder();
        sb.AppendLine("# 能力感度の判定の余裕（ability-sweep --margins・issue #2216）");
        sb.AppendLine();
        sb.AppendLine(c, $"- 測った試合数: {r.Games}・シード {r.Seed}。能力ごとに一番きわどい判定だけを出す（余裕の小さい順）。");
        sb.AppendLine(c, $"- 余裕＝（効き−下限）÷揺れ（不変は（上限−|差|）÷揺れ）。{TargetZ:0}σ あれば1回の偶然の外れは約0.1%。");
        sb.AppendLine(c, $"- 「yaml の試合数」は balance-targets.yaml の games:（無ければ検査の既定 {defaultGames}）。その試合数での余裕は揺れを試合数の平方根で引き伸ばした見込み。");
        sb.AppendLine(c, $"- 「足りる段」は {string.Join("/", GameSteps)} のうち余裕が 3σ 残る最小（段の逆転のある能力は {LadderFloor} 未満にしない）。");
        sb.AppendLine();
        sb.AppendLine("| 能力 | 一番きわどい判定 | 効き ／ 下限 | 揺れ | 余裕 | yaml の試合数 | その試合数での余裕 | 3σ に要る試合数 | 足りる段 |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|");
        foreach (var x in tight)
        {
            var hasExp = targets.Abilities.TryGetValue(x.Ability, out var exp);
            var yamlGames = hasExp && exp!.Games is { } g ? g : defaultGames;
            var floor = hasExp && exp!.Metrics.Count > 0 ? LadderFloor : 0;
            var zAt = x.ZAt(yamlGames);
            var need = x.GamesForTarget is { } n ? n.ToString("0", c) : "—（満たしていない）";
            var step = SufficientStep(x, floor) is { } s ? s.ToString(c) : $"{GameSteps[^1]} でも足りない";
            var limit = x.Invariant ? $"±{x.Limit.ToString("0.000", c)}" : x.Limit.ToString("0.000", c);
            var flag = zAt < TargetZ ? " ⚠" : "";
            sb.AppendLine(c, $"| {x.Ability} | {x.Side} | {x.Effect:+0.000;-0.000;0.000} ／ {limit} | {x.Sigma:0.000} | {x.Z:0.0}σ | {yamlGames} | {zAt:0.0}σ{flag} | {need} | {step} |");
        }
        sb.AppendLine();
        sb.AppendLine("⚠＝yaml の試合数で余裕が 3σ に届かない（試合数を上げるか、期待の下限を見直す）。");
        return sb.ToString();
    }
}
