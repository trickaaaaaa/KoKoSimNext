using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace KokoSim.Balance.Calibration;

/// <summary>
/// auto-calibrate（issue #2069）: 帯と係数の対応表（data/calibration-map.yaml）を読み、帯の中心に入るまで係数を探す。
/// 係数の差し替えは既存の <c>--coefficients</c> の経路（係数 YAML を読む <see cref="AtBatSimulation.Run"/>／
/// <see cref="GameSimulation.Run"/>）をそのまま使う＝値を書き換えた YAML の写しを作業ファイルに書いて渡すだけ。
/// 既定は差分を出すだけで、--apply のときだけ data/coefficients.yaml と C# 既定へ書く。
/// </summary>
public static class AutoCalibrateCommand
{
    public sealed record Options
    {
        public string? MapPath { get; init; }
        public string? CoefficientsPath { get; init; }
        public string? TargetsPath { get; init; }
        public IReadOnlyList<ulong> Seeds { get; init; } = new[] { 42UL };
        public int AtBats { get; init; } = 6000;
        public int Games { get; init; } = 400;
        public double? BudgetSec { get; init; }
        public string TrialsPath { get; init; } = "out/auto-calibrate-trials.json";
        public bool Resume { get; init; }
        public string ReportPath { get; init; } = "out/auto-calibrate.md";
        public bool Apply { get; init; }
        public bool Recenter { get; init; }
        public int MaxSweeps { get; init; } = 4;
        public int MaxEvals { get; init; } = 10;
        public IReadOnlySet<string>? Only { get; init; }
        /// <summary>最後の確かめ（帯の回帰テストと同じシード）。0 で省く。</summary>
        public int VerifyAtBats { get; init; } = 10000;
        public int VerifyGames { get; init; } = 1000;
    }

    /// <summary>確かめのシード（BalanceRegressionTests / GameRegressionTests と同じ）。</summary>
    private static readonly ulong[] VerifyAtBatSeeds = { 42, 7, 2024 };
    private static readonly ulong[] VerifyGameSeeds = { 42, 2024 };

    public const string Precondition =
        "> **前提: 能力感度の検査（`AbilitySensitivityTests`・設計書25＝効いていない／逆向き）が緑であること。**\n"
        + "> 赤のまま係数で帯を合わせると、能力の不具合を係数で隠すことになる（帯は通るが能力が効いていない）。\n";

    /// <summary>終了コード: 0＝全部の帯が帯の中／2＝時間切れ（--resume で続きから）／3＝人に戻す（届かない・入らない・確かめで外れた）。</summary>
    public static int Run(Options o)
    {
        var watch = Stopwatch.StartNew();
        var coeffPath = o.CoefficientsPath ?? FindRepoFile("data/coefficients.yaml");
        var mapPath = o.MapPath ?? FindRepoFile("data/calibration-map.yaml");
        var targetsPath = o.TargetsPath ?? FindRepoFile("data/balance-targets.yaml");
        var baseYaml = File.ReadAllText(coeffPath);

        var bands = CalibrationMap.Parse(File.ReadAllText(mapPath), File.ReadAllText(targetsPath));
        if (o.Only is { } only)
        {
            var unknown = only.Where(id => bands.All(b => b.Id != id && b.Metric != id)).ToList();
            if (unknown.Count > 0) throw new ArgumentException("--only に表に無い帯: " + string.Join(", ", unknown));
            bands = bands.Where(b => only.Contains(b.Id) || only.Contains(b.Metric)).ToList();
        }
        var initial = bands.ToDictionary(b => b.Knob.Path, b => YamlScalarPatcher.Read(baseYaml, b.Knob.Path), StringComparer.Ordinal);
        foreach (var b in bands)
        {
            var x = initial[b.Knob.Path];
            if (x < b.Knob.Min || x > b.Knob.Max)
                throw new ArgumentException($"{b.Knob.Path} の今の値 {x} が表の範囲 [{b.Knob.Min}, {b.Knob.Max}] の外（表を直す）");
        }

        var fingerprint = Fingerprint(baseYaml, o);
        var log = new TrialLog();
        var resumeNote = "なし（新しく探す）";
        if (o.Resume)
        {
            resumeNote = LoadTrials(o.TrialsPath, fingerprint, log);
        }
        var workYaml = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(o.TrialsPath)) ?? ".", "auto-calibrate.work.yaml");
        Directory.CreateDirectory(Path.GetDirectoryName(workYaml)!);

        IReadOnlyDictionary<string, double> Evaluate(string measure, IReadOnlyDictionary<string, double> knobs)
        {
            File.WriteAllText(workYaml, Patched(baseYaml, bands, knobs));
            return measure == "atbat" ? MeasureAtBat(workYaml, o.AtBats, o.Seeds) : MeasureGames(workYaml, o.Games, o.Seeds);
        }

        var calibrator = new AutoCalibrator(bands, initial, Evaluate, log, () => watch.Elapsed.TotalSeconds,
            new CalibrationOptions { MaxSweeps = o.MaxSweeps, MaxEvalsPerSearch = o.MaxEvals, Recenter = o.Recenter, BudgetSec = o.BudgetSec },
            onNewTrial: t =>
            {
                SaveTrials(o.TrialsPath, fingerprint, log);
                Console.WriteLine($"  試行 {log.Trials.Count}: {t.Measure} "
                    + string.Join(" ", t.Knobs.Select(k => $"{k.Key}={k.Value.ToString("R", CultureInfo.InvariantCulture)}"))
                    + $"（{watch.Elapsed.TotalSeconds:F0}秒）");
            });
        SaveTrials(o.TrialsPath, fingerprint, log);
        var result = calibrator.Run();
        var searchSec = watch.Elapsed.TotalSeconds;

        // 最後だけフルゲーム（と帯の回帰と同じシード・打席数）で確かめる。時間切れのときは省く（続きは --resume）
        Verification? verify = null;
        if (!result.TimedOut && !result.HasUnreachable && (o.VerifyAtBats > 0 || o.VerifyGames > 0))
        {
            Console.WriteLine("確かめ（帯の回帰と同じシード）を回しています…");
            verify = Verify(baseYaml, bands, result, workYaml, o);
        }
        if (File.Exists(workYaml)) File.Delete(workYaml);

        var engineRoot = Path.Combine(RepoRoot(coeffPath), "engine", "KokoSim.Engine");
        var changes = bands.Where(b => result.Final[b.Knob.Path] != result.Initial[b.Knob.Path]).ToList();
        var csharp = changes.ToDictionary(b => b.Knob.Path, b => CSharpDefaultLocator.Find(baseYaml, b.Knob.Path, engineRoot));

        var ok = result.AllInBand && !result.HasUnreachable && !result.TimedOut && (verify?.AllInBand ?? true);
        var applied = new List<string>();
        if (o.Apply)
        {
            if (!ok)
                applied.Add("**書き込まなかった**: すべての帯が帯の中に入った（確かめも含む）ときだけ書く。");
            else if (changes.Count == 0)
                applied.Add("動かした係数が無いので書き込むものは無い。");
            else
                applied.AddRange(ApplyChanges(coeffPath, baseYaml, changes, result, csharp));
        }

        var report = Report(o, coeffPath, mapPath, result, verify, changes, csharp, baseYaml, applied, resumeNote, searchSec,
            watch.Elapsed.TotalSeconds, log.Trials.Count);
        Console.Write(report);
        var dir = Path.GetDirectoryName(Path.GetFullPath(o.ReportPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(o.ReportPath, report);
        Console.WriteLine($"レポートを出力しました: {o.ReportPath}");

        if (result.TimedOut) return 2;
        return ok ? 0 : 3;
    }

    // ---------- 測る ----------

    private static string Patched(string baseYaml, IReadOnlyList<CalibrationBand> bands, IReadOnlyDictionary<string, double> knobs)
    {
        var y = baseYaml;
        foreach (var b in bands)
        {
            if (knobs.TryGetValue(b.Knob.Path, out var x)) y = YamlScalarPatcher.Write(y, b.Knob.Path, x.ToString("R", CultureInfo.InvariantCulture));
        }
        return y;
    }

    private static Dictionary<string, double> MeasureAtBat(string yamlPath, int atBats, IReadOnlyList<ulong> seeds)
    {
        var acc = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var seed in seeds)
        {
            var s = AtBatSimulation.Run(atBats, seed, yamlPath);
            Add(acc, "batting_average", s.Average);
            Add(acc, "strikeout_rate", s.StrikeoutRate);
            Add(acc, "walk_rate", s.WalkRate);
            Add(acc, "home_run_rate", s.HomeRunRate);
            Add(acc, "slugging", s.Slugging);
            Add(acc, "double_rate", s.DoubleRate);
            Add(acc, "triple_rate", s.TripleRate);
            Add(acc, "doubles_per_homerun", s.DoublesPerHomeRun);
        }
        return acc.ToDictionary(kv => kv.Key, kv => kv.Value / seeds.Count, StringComparer.Ordinal);
    }

    private static Dictionary<string, double> MeasureGames(string yamlPath, int games, IReadOnlyList<ulong> seeds)
    {
        var acc = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var seed in seeds)
        {
            var s = GameSimulation.Run(games, seed, yamlPath);
            Add(acc, "runs_per_team", s.AverageRunsPerTeam);
            Add(acc, "pitches_per_game", s.AveragePitchesPerGame);
            Add(acc, "innings_per_game", s.AverageInnings);
        }
        return acc.ToDictionary(kv => kv.Key, kv => kv.Value / seeds.Count, StringComparer.Ordinal);
    }

    private static void Add(Dictionary<string, double> acc, string k, double v) => acc[k] = acc.GetValueOrDefault(k) + v;

    // ---------- 確かめ ----------

    private sealed record Verification(
        IReadOnlyDictionary<string, (double Min, double Max, double Mean)> Before,
        IReadOnlyDictionary<string, (double Min, double Max, double Mean)> After,
        IReadOnlyList<CalibrationBand> Bands,
        string Conditions)
    {
        public bool AllInBand => Bands.All(b => !After.TryGetValue(b.Id, out var r) || (b.InBand(r.Min) && b.InBand(r.Max)));
    }

    private static Verification Verify(string baseYaml, IReadOnlyList<CalibrationBand> bands, CalibrationResult result,
        string workYaml, Options o)
    {
        Dictionary<string, (double, double, double)> Run(IReadOnlyDictionary<string, double> knobs)
        {
            File.WriteAllText(workYaml, Patched(baseYaml, bands, knobs));
            var perSeed = new Dictionary<string, List<double>>(StringComparer.Ordinal);
            void Put(IEnumerable<CalibrationBand> bs, Dictionary<string, double> m)
            {
                foreach (var b in bs)
                {
                    if (!perSeed.TryGetValue(b.Id, out var l)) perSeed[b.Id] = l = new List<double>();
                    l.Add(m[b.Metric]);
                }
            }
            if (o.VerifyAtBats > 0 && bands.Any(b => b.Measure == "atbat"))
                foreach (var seed in VerifyAtBatSeeds)
                    Put(bands.Where(b => b.Measure == "atbat"), MeasureAtBat(workYaml, o.VerifyAtBats, new[] { seed }));
            if (o.VerifyGames > 0 && bands.Any(b => b.Measure == "games"))
                foreach (var seed in VerifyGameSeeds)
                    Put(bands.Where(b => b.Measure == "games"), MeasureGames(workYaml, o.VerifyGames, new[] { seed }));
            return perSeed.ToDictionary(kv => kv.Key, kv => (kv.Value.Min(), kv.Value.Max(), kv.Value.Average()), StringComparer.Ordinal);
        }

        var after = Run(result.Final);
        var same = result.Final.All(kv => result.Initial[kv.Key] == kv.Value);
        var before = same ? after : Run(result.Initial);
        var cond = $"打席シム {o.VerifyAtBats:N0}打席×seed {string.Join("/", VerifyAtBatSeeds)}・"
            + $"フルゲーム {o.VerifyGames:N0}試合×seed {string.Join("/", VerifyGameSeeds)}";
        return new Verification(before.ToDictionary(kv => kv.Key, kv => kv.Value), after.ToDictionary(kv => kv.Key, kv => kv.Value), bands, cond);
    }

    // ---------- 書き込み ----------

    private static List<string> ApplyChanges(string coeffPath, string baseYaml, IReadOnlyList<CalibrationBand> changes,
        CalibrationResult result, IReadOnlyDictionary<string, CSharpDefaultLocator.Lookup> csharp)
    {
        var lines = new List<string>();
        // C# 側が書けないものが1つでもあれば YAML も書かない（片方だけ変えると CoefficientsDefaultsConsistencyTests が赤）
        var unresolved = changes.Where(b => csharp[b.Knob.Path].Found is null).ToList();
        if (unresolved.Count > 0)
        {
            lines.Add("**書き込まなかった**: C# 既定の場所を特定できない係数がある（下の差分の表を見て手で直す）: "
                + string.Join(", ", unresolved.Select(b => b.Knob.Path)));
            return lines;
        }
        var y = baseYaml;
        foreach (var b in changes)
        {
            var formatted = b.Knob.Format(result.Final[b.Knob.Path]);
            y = YamlScalarPatcher.Write(y, b.Knob.Path, formatted);
            var loc = csharp[b.Knob.Path].Found!;
            CSharpDefaultLocator.Rewrite(loc, formatted);
            lines.Add($"- `{b.Knob.Path}` → {formatted}（YAML と `{loc.TypeName}.{loc.PropertyName}`）");
        }
        File.WriteAllText(coeffPath, y);
        lines.Add("");
        lines.Add("書き込んだ。次に `dotnet test engine/ -c Release --filter \"FullyQualifiedName~CoefficientsDefaultsConsistencyTests\"`・"
            + "`bash tools/regen-determinism-baseline.sh`（試合の結果が変わるので指紋を作り直す）・Heavy を回す。"
            + "YAML・C# のコメントに経緯（issue 番号と前後の値）を1行足す。");
        return lines;
    }

    // ---------- 試行の記録（--resume） ----------

    private sealed class TrialFileDto
    {
        public string Fingerprint { get; set; } = "";
        public List<TrialDto> Trials { get; set; } = new();
    }

    private sealed class TrialDto
    {
        public string Measure { get; set; } = "";
        public Dictionary<string, double> Knobs { get; set; } = new();
        public Dictionary<string, double> Metrics { get; set; } = new();
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private static void SaveTrials(string path, string fingerprint, TrialLog log)
    {
        var dto = new TrialFileDto
        {
            Fingerprint = fingerprint,
            Trials = log.Trials.Select(t => new TrialDto
            {
                Measure = t.Measure,
                Knobs = t.Knobs.ToDictionary(k => k.Key, k => k.Value),
                Metrics = t.Metrics.ToDictionary(k => k.Key, k => k.Value),
            }).ToList(),
        };
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var tmp = full + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(dto, Json));
        File.Move(tmp, full, overwrite: true);
    }

    private static string LoadTrials(string path, string fingerprint, TrialLog log)
    {
        if (!File.Exists(path)) return $"記録 {path} が無いので新しく探す";
        var dto = JsonSerializer.Deserialize<TrialFileDto>(File.ReadAllText(path));
        if (dto is null) return $"記録 {path} が読めないので新しく探す";
        if (dto.Fingerprint != fingerprint)
            return $"記録 {path} は条件（係数 YAML・シード・打席数/試合数・engine）が違うので使わない＝新しく探す";
        foreach (var t in dto.Trials) log.Add(new TrialLog.Trial(t.Measure, t.Knobs, t.Metrics));
        return $"記録 {path} から {dto.Trials.Count} 件を読み直した";
    }

    /// <summary>記録が使えるかの指紋: 結果を左右するもの（係数 YAML・シード・打席数/試合数・engine と Balance のビルド）。
    /// 対応表・帯・探索の設定は含めない（同じ係数の組の測定値は変わらない）。</summary>
    private static string Fingerprint(string baseYaml, Options o)
    {
        var sb = new StringBuilder();
        sb.Append(baseYaml).Append('\n');
        sb.Append(string.Join(",", o.Seeds)).Append('|').Append(o.AtBats).Append('|').Append(o.Games).Append('|');
        sb.Append(typeof(KokoSim.Engine.Core.Xoshiro256Random).Assembly.ManifestModule.ModuleVersionId).Append('|');
        sb.Append(typeof(AtBatSimulation).Assembly.ManifestModule.ModuleVersionId).Append('|');
        // YAML を係数へ写す KokoSim.Config。中身だけの変更では Balance は再コンパイルされない（参照アセンブリが変わらない）ので別に入れる（issue #2996）
        sb.Append(typeof(KokoSim.Config.CoefficientsLoader).Assembly.ManifestModule.ModuleVersionId);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    // ---------- レポート ----------

    private static string StatusText(BandStatus s) => s switch
    {
        BandStatus.AlreadyInBand => "帯の中（動かさない）",
        BandStatus.Centered => "中心に入った",
        BandStatus.InBand => "帯の中（中心までは寄らず）",
        BandStatus.Unreachable => "**届かない**（人に戻す）",
        BandStatus.NotConverged => "**入らない**（探す回数の上限）",
        BandStatus.TimedOut => "**時間切れ**",
        _ => s.ToString(),
    };

    private static string Fmt(double? v, string metric) => v is not { } x ? "未測定"
        : metric.EndsWith("_rate", StringComparison.Ordinal)
            ? x.ToString("P2", CultureInfo.InvariantCulture)
            : x.ToString("0.000", CultureInfo.InvariantCulture);

    private static string Report(Options o, string coeffPath, string mapPath, CalibrationResult r, Verification? v,
        IReadOnlyList<CalibrationBand> changes, IReadOnlyDictionary<string, CSharpDefaultLocator.Lookup> csharp,
        string baseYaml, IReadOnlyList<string> applied, string resumeNote, double searchSec, double totalSec, int trialCount)
    {
        var c = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine("# 帯の係数探し（auto-calibrate・issue #2069）");
        sb.AppendLine();
        sb.Append(Precondition);
        sb.AppendLine();
        string verdict;
        if (r.TimedOut) verdict = "**時間切れ**。下の最良の値と残りのずれを見て、`--resume` で続きから探す。";
        else if (r.HasUnreachable) verdict = "**人に戻す（needs-human）**: 表の係数の範囲では届かない帯がある。範囲を広げる・別の係数を表に足すかは人が決める。";
        else if (!r.AllInBand) verdict = "**人に戻す（needs-human）**: 探す回数の上限までに帯へ入らなかった（帯どうしがぶつかっている疑い）。";
        else if (v is { AllInBand: false }) verdict = "**人に戻す（needs-human）**: 探索の条件では帯の中だが、確かめ（帯の回帰と同じ条件）で外れた。";
        else if (changes.Count == 0) verdict = "すべての帯が帯の中。動かす係数は無い。";
        else verdict = o.Apply ? "すべての帯が帯の中。下の値を書き込んだ。" : "すべての帯が帯の中。下の差分を `--apply` で書き込める。";
        sb.AppendLine("## 結論");
        sb.AppendLine();
        sb.AppendLine(verdict);
        sb.AppendLine();
        sb.AppendLine("## 条件");
        sb.AppendLine();
        sb.AppendLine(c, $"- 係数: `{Rel(coeffPath)}` ／ 対応表: `{Rel(mapPath)}`");
        sb.AppendLine(c, $"- 探索の測り方: 打席シム {o.AtBats:N0}打席・フルゲーム {o.Games:N0}試合 × seed {string.Join("/", o.Seeds)}（全試行で同じシード）");
        sb.AppendLine(c, $"- 狙い: 帯の中心 ±（半幅×許容の割合）。{(o.Recenter ? "--recenter: 帯の中でも中心へ寄せる" : "帯の外の帯だけ探す")}");
        sb.AppendLine(c, $"- 持ち時間: {(o.BudgetSec is { } bs ? bs.ToString("0", c) + "秒" : "無制限")} ／ 記録: `{o.TrialsPath}`（{resumeNote}）");
        sb.AppendLine(c, $"- 試行: 新しく回した {r.NewTrials} 回・前の記録から読み直した {r.ReplayedTrials} 回（記録の合計 {trialCount} 件）・{r.Sweeps} 周");
        sb.AppendLine(c, $"- 所要時間: 探索 {searchSec:F0}秒・全体 {totalSec:F0}秒");
        sb.AppendLine();
        sb.AppendLine("## 帯ごとの結果（探索の条件で測った値）");
        sb.AppendLine();
        sb.AppendLine("| 帯 | 帯の範囲（中心±許容） | 係数 | 係数 前→後 | 帯の値 前→後 | 状態 | 測った回数 | メモ |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|");
        foreach (var b in r.Bands)
        {
            var band = b.Band;
            var range = band.Metric.EndsWith("_rate", StringComparison.Ordinal)
                ? string.Format(c, "{0:P1}–{1:P1}（{2:P2}±{3:P2}）", band.BandMin, band.BandMax, band.Center, band.Tolerance)
                : string.Format(c, "{0:0.###}–{1:0.###}（{2:0.###}±{3:0.###}）", band.BandMin, band.BandMax, band.Center, band.Tolerance);
            sb.AppendLine(c, $"| {band.Id} | {range} | `{band.Knob.Path}`（{(band.Direction > 0 ? "上げると上がる" : "上げると下がる")}・{band.Knob.Format(band.Knob.Min)}〜{band.Knob.Format(band.Knob.Max)}） "
                + $"| {band.Knob.Format(b.KnobBefore)} → {band.Knob.Format(b.KnobAfter)} | {Fmt(b.MetricBefore, band.Metric)} → {Fmt(b.MetricAfter, band.Metric)} "
                + $"| {StatusText(b.Status)} | {b.Evaluations} | {b.Note ?? ""} |");
        }
        sb.AppendLine();
        if (r.TimedOut)
        {
            sb.AppendLine("時間切れの時点の最良の値を「後」に出した。「未測定」はその値の組をまだ測っていない帯。");
            sb.AppendLine();
        }

        if (v is not null)
        {
            sb.AppendLine("## 確かめ（帯の回帰と同じシード・打席数）");
            sb.AppendLine();
            sb.AppendLine(c, $"- {v.Conditions}。シードごとの最小〜最大がどちらも帯の中なら ✓");
            sb.AppendLine();
            sb.AppendLine("| 帯 | 前（平均・最小〜最大） | 後（平均・最小〜最大） | 後が帯の中 |");
            sb.AppendLine("|---|---|---|---|");
            foreach (var b in v.Bands)
            {
                if (!v.After.TryGetValue(b.Id, out var a)) continue;
                var bf = v.Before[b.Id];
                string R((double Min, double Max, double Mean) x) => $"{Fmt(x.Mean, b.Metric)}（{Fmt(x.Min, b.Metric)}〜{Fmt(x.Max, b.Metric)}）";
                sb.AppendLine(c, $"| {b.Id} | {R(bf)} | {R(a)} | {(b.InBand(a.Min) && b.InBand(a.Max) ? "✓" : "**✗**")} |");
            }
            sb.AppendLine();
        }

        sb.AppendLine("## 差分（YAML と C# 既定）");
        sb.AppendLine();
        if (changes.Count == 0)
        {
            sb.AppendLine("動かした係数は無い。");
        }
        else
        {
            sb.AppendLine("| 係数 | 前 → 後 | YAML | C# 既定 |");
            sb.AppendLine("|---|---|---|---|");
            foreach (var b in changes)
            {
                var line = YamlScalarPatcher.LineNumber(baseYaml, b.Knob.Path);
                var cs = csharp[b.Knob.Path];
                var csText = cs.Found is { } loc
                    ? $"`{loc.TypeName}.{loc.PropertyName}` {Rel(loc.File)}:{loc.Line}（今 {loc.Literal}）"
                    : $"**場所を特定できない**: {cs.Problem}";
                sb.AppendLine(c, $"| `{b.Knob.Path}` | {b.Knob.Format(r.Initial[b.Knob.Path])} → {b.Knob.Format(r.Final[b.Knob.Path])} | {Rel(coeffPath)}:{line} | {csText} |");
            }
        }
        sb.AppendLine();
        if (applied.Count > 0)
        {
            sb.AppendLine("## 書き込み（--apply）");
            sb.AppendLine();
            foreach (var l in applied) sb.AppendLine(l);
            sb.AppendLine();
        }
        return sb.ToString();
    }

    private static string Rel(string path)
    {
        var full = Path.GetFullPath(path);
        var root = RepoRootOrNull(full);
        return root is null ? full : Path.GetRelativePath(root, full);
    }

    // ---------- パス ----------

    public static string FindRepoFile(string relative)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        throw new FileNotFoundException($"{relative} が見つかりません。");
    }

    private static string RepoRoot(string coefficientsPath)
        => RepoRootOrNull(Path.GetFullPath(coefficientsPath))
           ?? Path.GetDirectoryName(Path.GetDirectoryName(FindRepoFile("data/coefficients.yaml"))!)!;

    private static string? RepoRootOrNull(string fullPath)
    {
        var dir = new DirectoryInfo(Path.GetDirectoryName(fullPath)!);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "engine", "KokoSim.Engine"))) return dir.FullName;
            dir = dir.Parent;
        }
        return null;
    }
}
