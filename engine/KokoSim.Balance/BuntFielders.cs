using System.Globalization;
using System.Text;
using KokoSim.Balance.Calibration;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;

namespace KokoSim.Balance;

/// <summary>
/// バント処理の野手の内訳と、絵の上の走る速さ・犠打の結果を、係数の組ごとに並べる（issue #2304）。
/// 組は data/coefficients.yaml の写しの値を書き換えて渡す（`--set key=value;key=value` を `|` で区切って複数）。
/// </summary>
public static class BuntFielders
{
    /// <summary>
    /// <c>--set</c> のキーを YAML のパスに決める。節つき（<c>baserunning.wild_throw_scatter_sigma_m</c>）はそのまま、
    /// 名前だけは1か所に決まるときだけ通し、2か所以上なら候補を並べて止める（issue #2996）。
    /// </summary>
    public static string ResolvePath(string yaml, string key)
    {
        if (key.Contains('.')) return key;
        var paths = YamlScalarPatcher.PathsEndingWith(yaml, key);
        if (paths.Count == 0) throw new ArgumentException($"係数 {key} が見つからない");
        if (paths.Count > 1)
            throw new ArgumentException($"係数 {key} は {paths.Count} か所にある。節つきで指定する: {string.Join("／", paths)}");
        return paths[0];
    }

    public static string Run(int games, ulong seed, string baseYaml, IReadOnlyList<string> sets)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# バント処理の野手と犠打の結果（issue #2304・{games}試合・seed {seed}・采配AIあり）\n");
        sb.AppendLine("| 組 | 投手 | 捕手 | 一塁 | 三塁 | 投手の絵の速さ 中央値 | 走力を超える処理 | 犠打/試合 | 成功 | 封殺 | 内野安打 | スクイズ（打球）/試合 | 本塁で刺す |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|---|");
        var text = File.ReadAllText(baseYaml);
        foreach (var set in sets)
        {
            var yaml = text;
            foreach (var kv in set.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = kv.Split('=');
                var key = parts[0].Trim();
                yaml = YamlScalarPatcher.Write(yaml, ResolvePath(yaml, key), parts[1].Trim());
            }
            var tmp = Path.Combine(Path.GetTempPath(), $"bunt-fielders-{Guid.NewGuid():N}.yaml");
            File.WriteAllText(tmp, yaml);
            var samples = new List<BuntFieldingSample>();
            var gate = new object();
            BuntFieldingProbe.Sink = x => { lock (gate) samples.Add(x); };
            GameSimulation.Stats stats;
            try { stats = GameSimulation.Run(games, seed, tmp, useTacticsBrain: true); }
            finally { BuntFieldingProbe.Sink = null; File.Delete(tmp); }
            string Share(FieldPosition p) => samples.Count == 0 ? "-" : (samples.Count(x => x.Position == p) / (double)samples.Count).ToString("P0", CultureInfo.InvariantCulture);
            var pit = samples.Where(x => x.Position == FieldPosition.Pitcher).Select(x => x.DrawnSpeedMps).OrderBy(x => x).ToList();
            var over = samples.Count == 0 ? 0 : samples.Count(x => x.DrawnSpeedMps > x.SprintSpeedMps * 1.05) / (double)samples.Count;
            sb.AppendLine($"| {(set.Length == 0 ? "今" : set)} | {Share(FieldPosition.Pitcher)} | {Share(FieldPosition.Catcher)} | {Share(FieldPosition.FirstBase)} | {Share(FieldPosition.ThirdBase)} | "
                + $"{(pit.Count == 0 ? "-" : pit[pit.Count / 2].ToString("F1", CultureInfo.InvariantCulture))} m/s | {over:P0} | {stats.SacrificeBuntsPerGame:F2} | {stats.SacrificeBuntSuccessRate:P1} | {stats.BuntForceOutRate:P1} | {stats.BuntInfieldHitRate:P1} | {stats.TotalSqueezeBallInPlay / (double)games:F3} | {(stats.TotalSqueezeBallInPlay == 0 ? 0 : stats.TotalSqueezeRunnerOutAtHome / (double)stats.TotalSqueezeBallInPlay):P1} |");
        }
        return sb.ToString();
    }
}
