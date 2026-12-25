using System.Globalization;

namespace KokoSim.Balance.Monkey;

/// <summary><c>monkey</c> サブコマンド（設計書26 §2）。乱打して壊れ方を見つけ、<c>--replay</c> で1件を再現する。</summary>
public static class MonkeyCommand
{
    private static string Value(string[] args, ref int i)
    {
        if (i + 1 >= args.Length) throw new UsageException($"{args[i]} には値が必要です。");
        return args[++i];
    }

    private static T ParseNum<T>(string[] args, ref int i) where T : IParsable<T>
    {
        var name = args[i];
        var v = Value(args, ref i);
        return T.TryParse(v, CultureInfo.InvariantCulture, out var r) ? r : throw new UsageException($"{name} には数値が必要です: {v}");
    }

    public static int Run(string[] args)
    {
        ulong seed = 42;
        double minutes = 1;
        long maxCases = long.MaxValue;
        string? replay = null, reportPath = null, jsonPath = null, corpusPath = null;
        var kinds = new List<MonkeyKind> { MonkeyKind.Match, MonkeyKind.Illegal, MonkeyKind.Save, MonkeyKind.Nation };
        var workers = Math.Max(1, Environment.ProcessorCount - 2);

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--seed": seed = ParseNum<ulong>(args, ref i); break;
                case "--minutes": minutes = ParseNum<double>(args, ref i); break;
                case "--max-cases": maxCases = ParseNum<long>(args, ref i); break;
                case "--replay": replay = Value(args, ref i); break;
                case "--report": reportPath = Value(args, ref i); break;
                case "--json": jsonPath = Value(args, ref i); break;
                case "--corpus": corpusPath = Value(args, ref i); break;
                case "--workers": workers = ParseNum<int>(args, ref i); break;
                case "--kinds":
                    kinds = Value(args, ref i).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Select(k => Enum.TryParse<MonkeyKind>(k, ignoreCase: true, out var mk) ? mk : throw new UsageException($"--kinds に未知の種類: {k}")).ToList();
                    break;
                default: throw new UsageException($"未知のオプション: {args[i]}");
            }
        }

        if (replay is not null) return Replay(replay);

        var corpus = corpusPath is not null
            ? MonkeyRunner.ParseCorpus(File.ReadAllText(corpusPath))
            : Array.Empty<MonkeyRunner.CorpusEntry>();
        var result = MonkeyRunner.RunCampaign(
            new MonkeyRunner.CampaignOptions(seed, TimeSpan.FromMinutes(minutes), maxCases, kinds, corpus, workers),
            Console.WriteLine);

        var report = MonkeyRunner.Report(result);
        Console.Write(report);
        WriteFile(reportPath ?? "out/monkey-report.md", report);
        WriteFile(jsonPath ?? Path.ChangeExtension(reportPath ?? "out/monkey-report.md", ".json"), MonkeyRunner.ReportJson(result));
        return result.HasBug ? 1 : 0;
    }

    private static int Replay(string token)
    {
        if (!MonkeyCase.TryParse(token, out var c))
        {
            Console.Error.WriteLine($"再現トークンを読めません: {token}（形式 mk1:<kind>:<seed16桁>[:<印>,...]）");
            return 2;
        }
        // 乱打と同じく弾道の表を先に作る＝表を作る時間を「このケースの所要」に数えない（天候ありの試合が約5秒に見えていた・#2157）。
        MonkeyRunner.PrewarmTrajectoryTables(Environment.ProcessorCount);
        var outcome = MonkeyRunner.RunCase(c);
        Console.WriteLine($"ケース: {c}");
        Console.WriteLine($"条件: {outcome.Description}");
        if (outcome.Repro is not null) Console.WriteLine($"試合開始時点の再現トークン（設計書17）: {outcome.Repro}");
        Console.WriteLine($"所要: {outcome.Elapsed.TotalSeconds:F2}秒");
        if (outcome.Failures.Count == 0) { Console.WriteLine("不具合なし。"); return 0; }
        foreach (var f in outcome.Failures)
            Console.WriteLine($"[{(f.Severity == FailureSeverity.Bug ? "不具合" : "観察")}] {f.Signature}: {f.Detail}");
        return outcome.HasBug ? 1 : 0;
    }

    private static void WriteFile(string path, string text)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(path, text);
        Console.WriteLine($"レポートを出力しました: {path}");
    }
}
