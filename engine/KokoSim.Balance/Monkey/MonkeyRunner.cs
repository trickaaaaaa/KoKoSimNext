using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace KokoSim.Balance.Monkey;

/// <summary>ケースの実行（時間切れ検出つき）・縮小・まとめ・レポート（設計書26 §8・M5）。</summary>
public static class MonkeyRunner
{
    /// <summary>天候の全気温を覆う弾道の表を作っておく（Unity の起動時の温めと同じ範囲・<c>TrajectoryTableWarmup</c>）。</summary>
    public static void PrewarmTrajectoryTables(int maxParallelism)
    {
        var ctx = new KokoSim.Engine.Match.Game.GameContext();
        var w = KokoSim.Engine.Match.Game.WeatherModel.Base;
        var min = KokoSim.Engine.Match.Game.WeatherModel.AirDensityAt(KokoSim.Engine.Match.Game.WeatherModel.HottestTemperatureC, ctx.Aerodynamics.AirDensity, w);
        var max = KokoSim.Engine.Match.Game.WeatherModel.AirDensityAt(KokoSim.Engine.Match.Game.WeatherModel.CoolestTemperatureC, ctx.Aerodynamics.AirDensity, w);
        KokoSim.Engine.Match.Pitching.TrajectoryFeatureTable.Prewarm(ctx.Aerodynamics, ctx.Mound, min, max, Math.Max(1, maxParallelism));
    }

    /// <summary>1ケースの上限。正常なケースは試合で1秒未満・全国で数十秒。これを超えたら「終わらない」とみなす。</summary>
    public static TimeSpan TimeoutFor(MonkeyKind kind) => kind == MonkeyKind.Nation ? TimeSpan.FromSeconds(180) : TimeSpan.FromSeconds(30);

    /// <summary>1ケースを実行する。無限ループは背景スレッドで走らせて時間で見切る（スレッドは放置＝プロセス終了で消える）。</summary>
    public static CaseOutcome RunCase(MonkeyCase c, TimeSpan? timeout = null)
    {
        var limit = timeout ?? TimeoutFor(c.Kind);
        CaseOutcome? outcome = null;
        Exception? crashed = null;
        var sw = Stopwatch.StartNew();
        var thread = new Thread(() =>
        {
            try
            {
                outcome = c.Kind switch
                {
                    MonkeyKind.Match or MonkeyKind.Illegal => MonkeyMatch.Run(c),
                    MonkeyKind.Save => MonkeySave.Run(c),
                    _ => MonkeyNation.Run(c),
                };
            }
            catch (Exception e) { crashed = e; }
        }, 64 * 1024 * 1024) { IsBackground = true };
        thread.Start();
        if (!thread.Join(limit))
        {
            Interlocked.Increment(ref _leakedThreads);
            return new CaseOutcome(c, new[] { new MonkeyFailure(TimeoutSignature, $"{limit.TotalSeconds:F0}秒で終わらない（無限ループの疑い）") },
                Describe(c), null, sw.Elapsed);
        }
        if (crashed is not null)
        {
            var f = MonkeyMatch.Classify("case", crashed, c.Kind == MonkeyKind.Illegal);
            return new CaseOutcome(c, new[] { f }, Describe(c), null, sw.Elapsed);
        }
        return outcome!;
    }

    /// <summary>時間切れの失敗の署名。縮小の対象外（issue #2681）。</summary>
    public const string TimeoutSignature = "timeout";

    private static int _leakedThreads;

    /// <summary>時間切れで放置したスレッド数。増え続けると CPU を食うので、キャンペーンは数本で打ち切る。</summary>
    public static int LeakedThreads => Volatile.Read(ref _leakedThreads);

    private static string Describe(MonkeyCase c)
    {
        try { return c.Kind is MonkeyKind.Match or MonkeyKind.Illegal ? MonkeyMatch.Describe(c) : c.Kind.ToString(); }
        catch { return c.Kind.ToString(); }
    }

    // ---- 縮小 ----

    /// <summary>
    /// 失敗したケースを、同じ署名の失敗が起きる範囲で単純にする（条件を標準へ戻す・手の種類を減らす・年数を減らす）。
    /// 印を1つ足すたびに再実行し、同じ署名が残れば採る。戻り値は最小のケース。
    /// </summary>
    public static MonkeyCase Shrink(MonkeyCase failing, string signature, int maxReruns = 40, Func<MonkeyCase, CaseOutcome>? run = null)
    {
        run ??= c => RunCase(c);
        var codes = failing.Kind switch
        {
            MonkeyKind.Match or MonkeyKind.Illegal => MonkeyMatch.SimplifyCodes,
            MonkeyKind.Save => MonkeySave.SimplifyCodes,
            _ => MonkeyNation.SimplifyCodes,
        };
        var current = failing;
        var reruns = 0;
        foreach (var code in codes)
        {
            if (reruns >= maxReruns) break;
            var family = Family(code);
            if (current.Codes.Any(x => Family(x) == family)) continue;
            var trial = current.With(code);
            reruns++;
            var outcome = run(trial);
            if (outcome.Failures.Any(f => f.Signature == signature)) current = trial;
        }
        return current;
    }

    private static string Family(string code) => code.Contains('=') ? code[..code.IndexOf('=')] : code;

    // ---- コーパス ----

    /// <summary>コーパスの1行。<see cref="KnownIssue"/> 付きは「いま壊れている既知の不具合」（直ったら外す）。</summary>
    public sealed record CorpusEntry(MonkeyCase Case, int? KnownIssue, string Comment);

    public static IReadOnlyList<CorpusEntry> ParseCorpus(string text)
    {
        var list = new List<CorpusEntry>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var space = line.IndexOf(' ');
            var token = space < 0 ? line : line[..space];
            var rest = space < 0 ? "" : line[(space + 1)..].Trim();
            if (!MonkeyCase.TryParse(token, out var c)) throw new FormatException($"コーパスの行を読めません: {raw.Trim()}");
            // 書式: <トークン> [known #<issue番号>] [# コメント]
            int? known = null;
            var m = System.Text.RegularExpressions.Regex.Match(rest, @"^known\s+#(\d+)");
            if (m.Success) { known = int.Parse(m.Groups[1].Value); rest = rest[m.Length..].Trim(); }
            list.Add(new CorpusEntry(c, known, rest.TrimStart('#').Trim()));
        }
        return list;
    }

    // ---- キャンペーン ----

    public sealed record CampaignOptions(
        ulong Seed, TimeSpan Duration, long MaxCases, IReadOnlyList<MonkeyKind> Kinds,
        IReadOnlyList<CorpusEntry> Corpus, int Workers)
    {
        /// <summary>ケースの実行（既定は <see cref="RunCase"/>）。テストが偽の実行体を差し込む口。</summary>
        public Func<MonkeyCase, CaseOutcome>? Run { get; init; }
    }

    public sealed record FailureGroup(
        string Signature, FailureSeverity Severity, int Count, MonkeyCase Minimal, string Detail, string Description, string? Repro);

    public sealed record CampaignResult(
        ulong Seed, TimeSpan Elapsed, int CasesRun, IReadOnlyDictionary<MonkeyKind, int> ByKind,
        IReadOnlyList<FailureGroup> Groups, int CorpusRun, IReadOnlyList<string> CorpusProblems, bool StoppedEarly,
        int IllegalMoves = 0, int IllegalCases = 0)
    {
        public bool HasBug => Groups.Any(g => g.Severity == FailureSeverity.Bug) || CorpusProblems.Count > 0;
    }

    private static MonkeyKind KindFor(long index, IReadOnlyList<MonkeyKind> enabled)
    {
        var slot = (int)(index % 20);
        var want = slot < 12 ? MonkeyKind.Match : slot < 16 ? MonkeyKind.Illegal : slot < 19 ? MonkeyKind.Save : MonkeyKind.Nation;
        if (enabled.Contains(want)) return want;
        return enabled[(int)(index % enabled.Count)];
    }

    public static CampaignResult RunCampaign(CampaignOptions o, Action<string>? log = null)
    {
        var sw = Stopwatch.StartNew();
        var run = o.Run ?? (c => RunCase(c));
        var leakBase = LeakedThreads;
        var outcomes = new System.Collections.Concurrent.ConcurrentBag<CaseOutcome>();
        var problems = new List<string>();

        // 弾道の表（天候の全気温ぶん）を時間を数える前に作っておく。表は最初に引いた試合が作り、手元でも約3.5秒かかる＝
        // 混んだ CI では最初の天候ありの試合だけが 30 秒の上限を超え「終わらない」と誤って赤になった（2026-12-07・PR #2162）。
        // 上限は無限ループを見るためのもので、プロセスに1回だけの準備は数えない。表の中身・引き方は同じ＝ケースの結果は変わらない。
        PrewarmTrajectoryTables(o.Workers);

        // コーパス: 既知でないものは緑でなければならない。既知のものは壊れたままでなければならない（直ったら外し忘れを赤にする）。
        var corpusRun = 0;
        foreach (var e in o.Corpus)
        {
            var outcome = run(e.Case);
            corpusRun++;
            var bugs = outcome.Failures.Where(f => f.Severity == FailureSeverity.Bug).ToList();
            if (e.KnownIssue is null && bugs.Count > 0)
                problems.Add($"コーパス {e.Case} が壊れた: {bugs[0].Signature}（{bugs[0].Detail}）");
            if (e.KnownIssue is { } issue && bugs.Count == 0)
                problems.Add($"コーパス {e.Case}（known #{issue}）はもう壊れない。コーパスから known を外してください");
        }
        log?.Invoke($"コーパス {corpusRun} 件を確認（問題 {problems.Count}）");

        // 乱打の持ち時間（Duration）はコーパスが終わってから数える（issue #2117）。
        // コーパスの時間を含めると、混んだ CI ではコーパスだけで持ち時間を使い切り、乱打が 0 件になっていた。
        // さらに先頭のケース（番号 0）だけは持ち時間を見ずに必ず回す＝持ち時間がどれだけ短くても 0 件にはならない。
        // ケースの中身は番号だけで決まる（SeedFor）ので、同じシードなら同じケース列のまま（何件まで進むかは時間次第）。
        var randomSw = Stopwatch.StartNew();
        long next = -1;
        var stopped = false;
        var deadline = o.Duration;
        void Worker()
        {
            while (true)
            {
                if (LeakedThreads - leakBase >= 3) { stopped = true; return; }
                var i = Interlocked.Increment(ref next);
                if (i >= o.MaxCases) return;
                if (i > 0 && randomSw.Elapsed >= deadline) return;
                var c = new MonkeyCase(KindFor(i, o.Kinds), MonkeyCase.SeedFor(o.Seed, i));
                outcomes.Add(run(c));
            }
        }
        var threads = Enumerable.Range(0, Math.Max(1, o.Workers)).Select(_ => new Thread(Worker, 16 * 1024 * 1024)).ToList();
        foreach (var t in threads) t.Start();
        foreach (var t in threads) t.Join();
        log?.Invoke($"{outcomes.Count} ケースを実行（乱打 {randomSw.Elapsed.TotalSeconds:F0}秒・コーパス込み {sw.Elapsed.TotalSeconds:F0}秒）。失敗を縮小してまとめます");

        var byKind = outcomes.GroupBy(x => x.Case.Kind).ToDictionary(g => g.Key, g => g.Count());
        var groups = new List<FailureGroup>();
        var bySig = outcomes.SelectMany(x => x.Failures.Select(f => (Outcome: x, Failure: f)))
            .GroupBy(x => x.Failure.Signature).OrderBy(g => g.Key, StringComparer.Ordinal);
        foreach (var g in bySig)
        {
            // 同じ署名に不具合と観察が混ざったら不具合とし、代表も不具合の中でシードが最小のものにする（issue #2947）。
            var pool = g.Any(x => x.Failure.Severity == FailureSeverity.Bug)
                ? g.Where(x => x.Failure.Severity == FailureSeverity.Bug)
                : g.AsEnumerable();
            var first = pool.OrderBy(x => x.Outcome.Case.Seed).First();
            var minimal = first.Outcome.Case;
            // 時間切れ（終わらないケース）は縮小しない・再実行もしない（issue #2681）。
            // 縮小は印ごとに最大 TimeoutLimit 待ち、放置スレッドを1本ずつ増やす。元のケースのままでも再現できるので、そのまま再現コマンドにする。
            if (g.Key == TimeoutSignature)
            {
                groups.Add(new FailureGroup(g.Key, first.Failure.Severity, g.Count(), minimal, first.Failure.Detail,
                    first.Outcome.Description, first.Outcome.Repro));
                continue;
            }
            if (first.Failure.Severity == FailureSeverity.Bug || first.Failure.Signature.StartsWith("illegal", StringComparison.Ordinal))
                minimal = Shrink(first.Outcome.Case, g.Key, maxReruns: 24, run);
            var repro = run(minimal);   // 縮小後の説明と k1 トークン
            groups.Add(new FailureGroup(g.Key, first.Failure.Severity, g.Count(), minimal, first.Failure.Detail, repro.Description, repro.Repro));
        }

        return new CampaignResult(o.Seed, sw.Elapsed, outcomes.Count, byKind, groups, corpusRun, problems, stopped,
            outcomes.Sum(x => x.IllegalMoves), outcomes.Count(x => x.Case.Kind == MonkeyKind.Illegal));
    }

    // ---- レポート ----

    public static string ReplayCommand(MonkeyCase c) => $"dotnet run --project engine/KokoSim.Balance -c Release -- monkey --replay {c}";

    public static string Report(CampaignResult r)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# モンキーテスト レポート（設計書26）");
        sb.AppendLine();
        sb.AppendLine($"- ベースシード: {r.Seed} / 実行 {r.CasesRun} ケース / {r.Elapsed.TotalSeconds:F0} 秒 / コーパス {r.CorpusRun} 件");
        sb.AppendLine("- 内訳: " + string.Join(" / ", r.ByKind.OrderBy(k => k.Key).Select(k => $"{k.Key} {k.Value}")));
        // 不正な手を混ぜるケースがあるのに0件なら、不正手率が采配へ渡っていない合図（配線切れ・issue #3068）
        if (r.IllegalCases > 0)
            sb.AppendLine($"- 乱数采配が出した不正な手: {r.IllegalMoves} 件（不正な手を混ぜるケース {r.IllegalCases} 件）" + (r.IllegalMoves == 0 ? " **← 0件は配線切れの疑い**" : ""));
        var bugs = r.Groups.Where(g => g.Severity == FailureSeverity.Bug).ToList();
        var obs = r.Groups.Where(g => g.Severity == FailureSeverity.Observation).ToList();
        sb.AppendLine($"- 不具合 **{bugs.Count}** 種 / 観察（未決の方針に関わるもの）{obs.Count} 種" + (r.StoppedEarly ? " / 時間切れのスレッドが溜まったため途中で打ち切り" : ""));
        sb.AppendLine();

        if (r.CorpusProblems.Count > 0)
        {
            sb.AppendLine("## コーパスの問題");
            foreach (var p in r.CorpusProblems) sb.AppendLine($"- {p}");
            sb.AppendLine();
        }

        Section(sb, "不具合（CI を赤にする）", bugs);
        Section(sb, "観察（不正な手への反応など。方針が決まるまで赤にしない・OPEN-QUESTIONS 参照）", obs);
        return sb.ToString();
    }

    private static void Section(StringBuilder sb, string title, List<FailureGroup> groups)
    {
        sb.AppendLine($"## {title}");
        if (groups.Count == 0) { sb.AppendLine("なし。"); sb.AppendLine(); return; }
        foreach (var g in groups)
        {
            sb.AppendLine($"### `{g.Signature}`（{g.Count} 件）");
            sb.AppendLine($"- 内容: {g.Detail}");
            sb.AppendLine($"- 条件: {g.Description}");
            sb.AppendLine($"- 最小の再現: `{g.Minimal}`");
            sb.AppendLine($"- 再現コマンド: `{ReplayCommand(g.Minimal)}`");
            if (g.Repro is not null) sb.AppendLine($"- 試合開始時点の再現トークン（設計書17）: `{g.Repro}`");
            sb.AppendLine();
        }
    }

    public static string ReportJson(CampaignResult r)
    {
        var obj = new
        {
            seed = r.Seed,
            elapsedSeconds = Math.Round(r.Elapsed.TotalSeconds, 1),
            casesRun = r.CasesRun,
            corpusRun = r.CorpusRun,
            corpusProblems = r.CorpusProblems,
            hasBug = r.HasBug,
            failures = r.Groups.Select(g => new
            {
                signature = g.Signature,
                severity = g.Severity.ToString(),
                count = g.Count,
                detail = g.Detail,
                description = g.Description,
                minimal = g.Minimal.ToString(),
                replay = ReplayCommand(g.Minimal),
                repro = g.Repro,
            }),
        };
        return JsonSerializer.Serialize(obj, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    }
}
