using System.Globalization;
using KokoSim.Balance;
using KokoSim.Config;
using KokoSim.Engine.Match.Field;

// KokoSim.Balance — ヘッドレス一括シミュレーションCLI。
// simulate: 1万打席の打席解決を回し、打率/三振率/四球率/本塁打率などの統計をレポート出力する（Phase 1 DoD）。

return CommandLine.Run(args);

internal static class CommandLine
{
    public static int Run(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help")
        {
            PrintUsage();
            return 0;
        }

        try
        {
            return Dispatch(args);
        }
        catch (Exception e) when (e is FormatException or OverflowException or ArgumentException)
        {
            // 引数の打ち間違い（数値でない・範囲外・値の欠け・未知の --only）はスタックトレースでなく1行で返す（issue #1232）
            return Fail($"引数エラー: {e.Message}");
        }
    }

    private static int Dispatch(string[] args)
    {
        return args[0] switch
        {
            "simulate" => RunSimulate(args[1..]),
            "simulate-games" => RunSimulateGames(args[1..]),
            "simulate-career" => RunSimulateCareer(args[1..]),
            "simulate-nation" => RunSimulateNation(args[1..]),
            "simulate-manager" => RunSimulateManager(args[1..]),
            "simulate-tiers" => RunSimulateTiers(args[1..]),
            "defense-sensitivity" => RunDefenseSensitivity(args[1..]),
            "ability-sweep" => RunAbilitySweep(args[1..]),
            "ability-readability" => RunAbilityReadability(args[1..]),
            "save-growth" => RunSaveGrowth(args[1..]),
            "spring-choice" => RunSpringChoice(args[1..]),
            "growth-shape" => RunGrowthShape(args[1..]),
            "skill-acquisition" => RunSkillAcquisition(args[1..]),
            "pitch-around" => RunPitchAround(args[1..]),
            "sidearm-profile" => RunSidearmProfile(args[1..]),
            "ai-pitcher-growth" => RunAiPitcherGrowth(args[1..]),
            "calibrate" => RunCalibrate(args[1..]),
            "auto-calibrate" => RunAutoCalibrate(args[1..]),
            "infield-timing" => RunInfieldTiming(args[1..]),
            "infield-hit-profile" => RunInfieldTiming(args[1..], profile: true),
            "corner-line-profile" => RunCornerLineProfile(args[1..]),
            "corner-line-games" => RunCornerLineGames(args[1..]),
            "grounder-gap-profile" => RunGrounderGapProfile(args[1..]),
            "grounder-gap-games" => RunGrounderGapGames(args[1..]),
            "outfield-reach-profile" => RunOutfieldReachProfile(args[1..]),
            "error-kinds" => RunErrorKinds(args[1..]),
            "catch-error-range" => RunCatchErrorRange(args[1..]),
            "bunt-fielders" => RunBuntFielders(args[1..]),
            "grounder-advance" => RunGrounderAdvance(args[1..]),
            "trace" => RunTrace(args[1..]),
            "trace-diff" => RunTraceDiff(args[1..]),
            "captain-usage" => RunCaptainUsage(args[1..]),
            "relief-frequency" => RunReliefFrequency(args[1..]),
            "hr-measure" => RunHrMeasure(args[1..]),
            "analytics-profile" => RunAnalyticsProfile(args[1..]),
            "over-the-head" => RunOverTheHead(args[1..]),
            "home-throws" => RunHomeThrows(args[1..]),
            "pitcher-role-calibration" => RunPitcherRoleCalibration(args[1..]),
            "monkey" => KokoSim.Balance.Monkey.MonkeyCommand.Run(args[1..]),
            "save-json" => RunSaveJson(args[1..]),
            _ => Fail($"未知のコマンド: {args[0]}"),
        };
    }

    /// <summary>デバッグ観測（設計書17 §4.4）: 1球単位のトレースを JSONL で書き出す。</summary>
    private static int RunTrace(string[] args)
    {
        var o = new KokoSim.Balance.Debugging.TraceCommand.Options();
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--games": o = o with { Games = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture) }; break;
                case "--seed": o = o with { Seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture) }; break;
                case "--out": o = o with { OutPath = RequireValue(args, ref i) }; break;
                case "--coefficients": o = o with { CoefficientsPath = RequireValue(args, ref i) }; break;
                case "--stadium": o = o with { Field = ResolveStadium(RequireValue(args, ref i)) }; break;
                case "--tactics": o = o with { UseTacticsBrain = true }; break;
                case "--only": o = o with { Only = KokoSim.Balance.Debugging.TraceCommand.ParseKinds(RequireValue(args, ref i)) }; break;
                case "--scenario": o = o with { ScenarioId = RequireValue(args, ref i) }; break;
                case "--force": o = o with { Force = RequireValue(args, ref i) }; break;
                case "--measure": o = o with { MeasureOverhead = true }; break;
                case "--ability":
                    o = o with { Abilities = o.Abilities.Append(KokoSim.Balance.Debugging.TraceCommand.ParseAbility(RequireValue(args, ref i))).ToArray() };
                    break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }

        var summary = KokoSim.Balance.Debugging.TraceCommand.Run(o);
        Console.Write(KokoSim.Balance.Debugging.TraceCommand.Report(summary, o));
        return 0;
    }

    /// <summary>デバッグ観測（設計書17 §4.4）: 2本のトレースの「最初に食い違った球」と分布差を出す。</summary>
    private static int RunTraceDiff(string[] args)
    {
        string? a = null, b = null, reportPath = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--a": a = RequireValue(args, ref i); break;
                case "--b": b = RequireValue(args, ref i); break;
                case "--report": reportPath = RequireValue(args, ref i); break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        if (a is null || b is null) return Fail("trace-diff には --a と --b が必要です。");

        var result = KokoSim.Balance.Debugging.TraceDiff.Compare(a, b);
        var text = KokoSim.Balance.Debugging.TraceDiff.Report(result, a, b);
        Console.Write(text);
        WriteReport(reportPath, text);
        // 食い違いがあれば非ゼロ終了（CI から「回帰した」の判定に使える）。
        return result.Identical ? 0 : 2;
    }

    private static int RunCalibrate(string[] args)
    {
        var seed = 42UL;
        string? reportPath = null;
        string? coefficientsPath = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--seed": seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--report": reportPath = RequireValue(args, ref i); break;
                case "--coefficients": coefficientsPath = RequireValue(args, ref i); break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        var report = Step4Calibration.Report(seed, coefficientsPath);
        if (reportPath is not null)
        {
            WriteReportFile(reportPath, report);
            Console.WriteLine($"校正レポートを書き出しました: {reportPath}");
        }
        else
        {
            Console.WriteLine(report);
        }
        return 0;
    }

    /// <summary>帯がずれたときの係数探し（issue #2069）。対応表 data/calibration-map.yaml の係数だけを動かす。</summary>
    private static int RunAutoCalibrate(string[] args)
    {
        var o = new KokoSim.Balance.Calibration.AutoCalibrateCommand.Options();
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--map": o = o with { MapPath = RequireValue(args, ref i) }; break;
                case "--coefficients": o = o with { CoefficientsPath = RequireValue(args, ref i) }; break;
                case "--targets": o = o with { TargetsPath = RequireValue(args, ref i) }; break;
                case "--seed":
                case "--seeds":
                    o = o with
                    {
                        Seeds = RequireValue(args, ref i).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                            .Select(x => ulong.Parse(x, CultureInfo.InvariantCulture)).ToArray(),
                    };
                    break;
                case "--at-bats": o = o with { AtBats = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture) }; break;
                case "--games": o = o with { Games = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture) }; break;
                case "--budget-sec": o = o with { BudgetSec = double.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture) }; break;
                case "--trials": o = o with { TrialsPath = RequireValue(args, ref i) }; break;
                case "--resume": o = o with { Resume = true }; break;
                case "--report": o = o with { ReportPath = RequireValue(args, ref i) }; break;
                case "--apply": o = o with { Apply = true }; break;
                case "--recenter": o = o with { Recenter = true }; break;
                case "--max-sweeps": o = o with { MaxSweeps = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture) }; break;
                case "--max-evals": o = o with { MaxEvals = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture) }; break;
                case "--only":
                    o = o with
                    {
                        Only = new System.Collections.Generic.HashSet<string>(
                            RequireValue(args, ref i).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)),
                    };
                    break;
                case "--verify-at-bats": o = o with { VerifyAtBats = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture) }; break;
                case "--verify-games": o = o with { VerifyGames = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture) }; break;
                case "--no-verify": o = o with { VerifyAtBats = 0, VerifyGames = 0 }; break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        if (o.Seeds.Count == 0) return Fail("--seeds が空です。");
        return KokoSim.Balance.Calibration.AutoCalibrateCommand.Run(o);
    }

    /// <summary>
    /// 低ティア帯・非対称マッチの得点環境の計測（issue #536 Phase 1）。**係数も帯も動かさない**。
    /// 既存の <c>simulate-games</c> は平均的なチーム同士しか測っていないので、ティア格子と
    /// 「実プレイと同じ自校 vs 相手校」を別立てで測る。
    /// </summary>
    private static int RunSimulateTiers(string[] args)
    {
        var games = 500;
        var seed = 42UL;
        string? reportPath = null;
        string? coefficientsPath = null;
        double? slope = null;
        double? pivot = null;
        double? knee = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--games": games = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--seed": seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--report": reportPath = RequireValue(args, ref i); break;
                case "--coefficients": coefficientsPath = RequireValue(args, ref i); break;
                // ティア圧縮の掃引（issue #578 Step 1）。指定しなければ C#既定＝実ゲームと同じ値で走る。
                case "--compress-slope": slope = double.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--compress-pivot": pivot = double.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--compress-knee": knee = double.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        var roster = slope is null && pivot is null && knee is null
            ? null
            : new KokoSim.Engine.Season.RosterCoefficients
            {
                TierCompressionSlope = slope ?? KokoSim.Engine.Season.RosterCoefficients.Default.TierCompressionSlope,
                TierCompressionPivot = pivot ?? KokoSim.Engine.Season.RosterCoefficients.Default.TierCompressionPivot,
                TierCompressionKnee = knee ?? KokoSim.Engine.Season.RosterCoefficients.Default.TierCompressionKnee,
            };
        var report = TierMatchupSimulation.Report(games, seed, coefficientsPath, roster);
        if (reportPath is not null)
        {
            WriteReportFile(reportPath, report);
            Console.WriteLine($"ティア格子レポートを書き出しました: {reportPath}");
        }
        else
        {
            Console.WriteLine(report);
        }
        return 0;
    }

    /// <summary>くさい所（issue #872）の効果測定: 強打者×制球3段で「方針なし／くさい所」を比べる。</summary>
    private static int RunSidearmProfile(string[] args)
    {
        var atBats = 100_000;
        var seed = 42UL;
        string? reportPath = null;
        string? coefficientsPath = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--atbats": atBats = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--seed": seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--report": reportPath = RequireValue(args, ref i); break;
                case "--coefficients": coefficientsPath = RequireValue(args, ref i); break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        var report = SidearmProfile.Report(atBats, seed, coefficientsPath);
        if (reportPath is not null) WriteReportFile(reportPath, report);
        Console.WriteLine(report);
        return 0;
    }

    /// <summary>AI校の投手の成長が球種表に乗っているかと、試合の手応えの計測（issue #2958）。</summary>
    private static int RunAiPitcherGrowth(string[] args)
    {
        var games = 1000;
        var schools = 60;
        var seed = 42UL;
        string? reportPath = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--games": games = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--schools": schools = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--seed": seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--report": reportPath = RequireValue(args, ref i); break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        var report = AiPitcherGrowthProbe.Report(games, schools, seed);
        if (reportPath is not null) WriteReportFile(reportPath, report);
        Console.WriteLine(report);
        return 0;
    }

    private static int RunPitchAround(string[] args)
    {
        var atBats = 200_000;
        var seed = 42UL;
        string? reportPath = null;
        string? coefficientsPath = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--atbats": atBats = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--seed": seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--report": reportPath = RequireValue(args, ref i); break;
                case "--coefficients": coefficientsPath = RequireValue(args, ref i); break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        var report = PitchAroundSimulation.Report(atBats, seed, coefficientsPath);
        if (reportPath is not null)
        {
            WriteReportFile(reportPath, report);
        }
        Console.WriteLine(report);
        return 0;
    }

    // 外野からの本塁送球の内訳（issue #1862）。直接返球と中継の割合・距離と肩・本塁での補殺・生還率。
    private static int RunHomeThrows(string[] args)
    {
        var games = 3000;
        var seed = 42UL;
        string? reportPath = null;
        string? coefficientsPath = null;
        var tactics = false;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--games": games = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--seed": seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--report": reportPath = RequireValue(args, ref i); break;
                case "--coefficients": coefficientsPath = RequireValue(args, ref i); break;
                case "--tactics": tactics = true; break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        var report = HomeThrowProfile.Run(games, seed, coefficientsPath, tactics);
        if (reportPath is not null) WriteReportFile(reportPath, report);
        else Console.WriteLine(report);
        return 0;
    }

    /// <summary>
    /// 能力感度の掃引（issue #840）。能力を1つずつ 20 / 80 に振り、結果（得点など）が期待どおり動くかを表にする。
    /// 統計帯は平均的なチーム同士しか測らないので、効いていない／逆向きの能力は帯が緑のまま残る。
    /// </summary>
    private static int RunAbilitySweep(string[] args)
    {
        var games = 2000;
        var seed = 42UL;
        string? reportPath = null;
        string? coefficientsPath = null;
        string? targetsPath = null;
        System.Collections.Generic.HashSet<string>? only = null;
        var metrics = false;
        var steps = AbilitySweep.LadderSteps;
        var pairs = false;
        var extremes = false;
        var margins = false;
        var gamesGiven = false;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--games": games = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); gamesGiven = true; break;
                case "--seed": seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--report": reportPath = RequireValue(args, ref i); break;
                case "--coefficients": coefficientsPath = RequireValue(args, ref i); break;
                case "--targets": targetsPath = RequireValue(args, ref i); break;
                // 判定の余裕（issue #2216）: 両端を測り、能力ごとに一番きわどい判定の余裕（σ）と、余裕が3σ残る試合数を出す。
                // yaml の games:（能力ごとの試合数）を決め直すときに使う。既定は 1000 試合（Heavy の能力感度と同じ）。
                case "--margins": margins = true; break;
                // 能力の組み合わせ（設計書25 段階5）: yaml の pairs の四隅。付けるとその章だけ出す（20/80 の掃引は --metrics を足したときだけ）。
                case "--pairs": pairs = true; break;
                // 極端な値（設計書25 段階5）: 台帳の能力を表示1／99にして健全範囲を見る。
                case "--extremes": extremes = true; break;
                // 能力×指標の表（設計書25 段階2）: 段を5つに増やし、設計書24 の指標を全部出す（約2.5倍の時間）。
                case "--metrics": metrics = true; break;
                // 段の数（--metrics のとき・既定5）。2＝両端だけ＝Heavy の能力感度（AbilitySensitivityTests）と同じ測り方。
                case "--steps": steps = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                // 調整中は見たい項目だけ回す（全24項目×2水準は重い）。例: --only speed,steal,steal_fast,catcher_arm
                case "--only": only = new System.Collections.Generic.HashSet<string>(
                    RequireValue(args, ref i).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)); break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        targetsPath ??= System.IO.File.Exists("data/balance-targets.yaml") ? "data/balance-targets.yaml" : null;
        var targets = targetsPath is null ? null : BalanceTargetsLoader.LoadAbilitySensitivityFromFile(targetsPath);

        var report = "";
        if (margins)
        {
            if (targets is null) return Fail("--margins には balance-targets.yaml（--targets）が要ります。");
            const int heavyDefault = 1000;   // AbilitySweepHeavy.SensitivityGames と同じ
            var result = AbilitySweep.Run(gamesGiven ? games : heavyDefault, seed, coefficientsPath, only, metrics: true, steps: 2,
                stdErrIds: AbilitySweep.ExpectedMetricIds(targets), splitKeys: AbilitySweep.SplitMetricKeys(targets), includeSeries: false);
            report = AbilityMargins.Report(result, targets, heavyDefault);
        }
        else if (!(pairs || extremes) || metrics)
        {
            var result = AbilitySweep.Run(games, seed, coefficientsPath, only, metrics, steps, splitKeys: AbilitySweep.SplitMetricKeys(targets));
            report = AbilitySweep.Report(result, targets);
            if (metrics) report += AbilityMetricMatrix.Report(result);
        }
        if (pairs)
        {
            if (targets is null) return Fail("--pairs には balance-targets.yaml（--targets）が要ります。");
            report += AbilityPairSweep.Report(AbilityPairSweep.Run(targets.Pairs, games, seed, coefficientsPath, only, AbilitySweep.SplitMetricKeys(targets)), targets);
        }
        if (extremes)
        {
            if (targets is null) return Fail("--extremes には balance-targets.yaml（--targets）が要ります。");
            report += AbilityExtremes.Report(AbilityExtremes.Run(games, seed, coefficientsPath, only), targets);
        }
        if (reportPath is not null)
        {
            WriteReportFile(reportPath, report);
            Console.WriteLine($"能力感度レポートを書き出しました: {reportPath}");
        }
        else
        {
            Console.WriteLine(report);
        }
        return 0;
    }

    /// <summary>見えない能力の読み取りやすさの表（設計書25 段階6）。能力×指標の表（5段）と「能力で決まる分」を合わせる。</summary>
    private static int RunAbilityReadability(string[] args)
    {
        var games = 500;
        var spreadGames = 3200;
        var seed = 42UL;
        string? reportPath = null;
        string? coefficientsPath = null;
        string? targetsPath = null;
        System.Collections.Generic.HashSet<string>? only = null;
        var o = new AbilityReadability.Options();
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--games": games = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--spread-games": spreadGames = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--seed": seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--report": reportPath = RequireValue(args, ref i); break;
                case "--coefficients": coefficientsPath = RequireValue(args, ref i); break;
                case "--targets": targetsPath = RequireValue(args, ref i); break;
                case "--only": only = new System.Collections.Generic.HashSet<string>(
                    RequireValue(args, ref i).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)); break;
                case "--delta": o = o with { Delta = double.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture) }; break;
                case "--official-games": o = o with { OfficialGames = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture) }; break;
                case "--practice-games": o = o with { PracticeGames = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture) }; break;
                case "--ace-share": o = o with { AceShare = double.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture) }; break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        targetsPath ??= System.IO.File.Exists("data/balance-targets.yaml") ? "data/balance-targets.yaml" : null;
        var targets = targetsPath is null ? null : BalanceTargetsLoader.LoadAbilitySensitivityFromFile(targetsPath);

        var result = AbilitySweep.Run(games, seed, coefficientsPath, only, metrics: true, splitKeys: AbilitySweep.SplitMetricKeys(targets));
        var spreads = AnalyticsProfile.MetricSpreads(spreadGames, seed);
        var report = AbilityReadability.Report(result, targets, o, spreads, spreadGames);
        if (reportPath is not null)
        {
            WriteReportFile(reportPath, report);
            Console.WriteLine($"読み取りやすさのレポートを書き出しました: {reportPath}");
        }
        else
        {
            Console.WriteLine(report);
        }
        return 0;
    }

    /// <summary>特殊能力の後天習得・克服・開示の頻度（issue #1471）。</summary>
    private static int RunSkillAcquisition(string[] args)
    {
        var schools = 100;
        var seed = 42UL;
        string? reportPath = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--schools": schools = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--seed": seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--report": reportPath = RequireValue(args, ref i); break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        var report = SkillAcquisitionSimulation.Report(SkillAcquisitionSimulation.Run(schools, seed), schools, seed);
        if (reportPath is not null)
        {
            WriteReportFile(reportPath, report);
            Console.WriteLine($"スキル習得の測定レポートを書き出しました: {reportPath}");
        }
        else
        {
            Console.WriteLine(report);
        }
        return 0;
    }

    /// <summary>育成の形（設計書25 段階7・issue #2065）: 練習の当て方ごとに新入生を育て、相関・尖った型の割合・強さを出す。</summary>
    private static int RunGrowthShape(string[] args)
    {
        var o = new GrowthShape.Options();
        string? reportPath = null;
        string? targetsPath = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--years": o = o with { Years = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture) }; break;
                case "--schools": o = o with { Schools = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture) }; break;
                case "--games-per-school": o = o with { GamesPerSchool = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture) }; break;
                case "--diagnose-games": o = o with { DiagnoseGames = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture) }; break;
                case "--judge-schools": o = o with { JudgeSchools = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture) }; break;
                case "--seed": o = o with { Seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture) }; break;
                case "--coefficients": o = o with { CoefficientsPath = RequireValue(args, ref i) }; break;
                case "--mix":
                {
                    var parts = RequireValue(args, ref i).Split(':');
                    if (parts.Length != 2) return Fail("--mix は 球速分:変化球分（例 20:10）");
                    o = o with { Mixes = o.Mixes.Append((int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture))).ToArray() };
                    break;
                }
                case "--plan":
                {
                    // 名前:Menu=分,Menu=分,...（週300分のとき。Defense＝ふだんの守備練習）
                    var v = RequireValue(args, ref i);
                    var colon = v.IndexOf(':');
                    if (colon <= 0) return Fail("--plan は 名前:Menu=分,...（例 B:Batting=70,Pitching=50,Defense=40）");
                    var items = v[(colon + 1)..].Split(',').Select(x => x.Split('='))
                        .Select(x => (x[0].Trim(), int.Parse(x[1], CultureInfo.InvariantCulture))).ToArray();
                    o = o with { Plans = o.Plans.Append((v[..colon], (IReadOnlyList<(string, int)>)items)).ToArray() };
                    break;
                }
                case "--targets": targetsPath = RequireValue(args, ref i); break;
                case "--report": reportPath = RequireValue(args, ref i); break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        targetsPath ??= FindDataFile("balance-targets.yaml");
        var targets = BalanceTargetsLoader.LoadGrowthShapeFromFile(targetsPath);
        var result = GrowthShape.Run(o, targets);
        var report = GrowthShape.Report(result);
        if (reportPath is not null)
        {
            WriteReportFile(reportPath, report);
            Console.WriteLine($"育成の形のレポートを書き出しました: {reportPath}");
        }
        else
        {
            Console.WriteLine(report);
        }
        foreach (var f in GrowthShape.Failures(result.Shares, targets.MinSurvival))
            Console.WriteLine($"残る割合が基準を下回った型（seed {o.Seed}・{o.Schools}校）: {f.Spec.Label}（{f.Regimen}）{f.Survival:0.00}");
        foreach (var j in result.Judged ?? Array.Empty<GrowthShape.SeedAverage>())
            if (j.Survival < targets.MinSurvival)
                Console.WriteLine($"Heavy と同じ判定で下回った型: {j.Spec.Label}（{j.Regimen}）{j.Survival:0.00}");
        return 0;
    }

    private static int RunSaveGrowth(string[] args)
    {
        var years = new[] { 10, 30, 50 };
        var seed = 42UL;
        string? reportPath = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--years": years = RequireValue(args, ref i).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(v => int.Parse(v, CultureInfo.InvariantCulture)).ToArray(); break;
                case "--seed": seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--report": reportPath = RequireValue(args, ref i); break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        var report = SaveGrowthSimulation.Report(SaveGrowthSimulation.Run(years, seed), seed);
        if (reportPath is not null)
        {
            WriteReportFile(reportPath, report);
            Console.WriteLine($"セーブ測定レポートを書き出しました: {reportPath}");
        }
        else
        {
            Console.WriteLine(report);
        }
        return 0;
    }

    private static int RunSpringChoice(string[] args)
    {
        var o = new SpringChoiceSimulation.Options();
        string? reportPath = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--years": o = o with { Years = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture) }; break;
                case "--careers": o = o with { Careers = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture) }; break;
                case "--seed": o = o with { Seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture) }; break;
                case "--prefs": o = o with { Prefectures = RequireValue(args, ref i).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) }; break;
                case "--start": o = o with { Start = Enum.Parse<KokoSim.Engine.Season.StartStrength>(RequireValue(args, ref i), ignoreCase: true) }; break;
                case "--spring-fame-factor": o = o with { SpringFameFactor = double.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture) }; break;
                case "--data": o = o with { DataDir = RequireValue(args, ref i) }; break;
                case "--report": reportPath = RequireValue(args, ref i); break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        var report = SpringChoiceSimulation.Report(SpringChoiceSimulation.Run(o), o);
        if (reportPath is not null)
        {
            WriteReportFile(reportPath, report);
            Console.WriteLine($"春季大会の出場/辞退の比較レポートを書き出しました: {reportPath}");
        }
        else
        {
            Console.WriteLine(report);
        }
        return 0;
    }

    private static int RunSimulateManager(string[] args)
    {
        var years = 20;
        var seed = 42UL;
        string? reportPath = null;
        string? coefficientsPath = null;
        string? schoolNamesPath = null;
        string? autumnDataDir = null;
        var startYear = 2025;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--years":
                    years = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture);
                    break;
                case "--seed":
                    seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture);
                    break;
                case "--report":
                    reportPath = RequireValue(args, ref i);
                    break;
                case "--coefficients":
                    coefficientsPath = RequireValue(args, ref i);
                    break;
                case "--school-names":
                    schoolNamesPath = RequireValue(args, ref i);
                    break;
                case "--autumn":
                    autumnDataDir = RequireValue(args, ref i);
                    break;
                case "--start-year":
                    startYear = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture);
                    break;
                default:
                    return Fail($"未知のオプション: {args[i]}");
            }
        }

        var result = KokoSim.Balance.ManagerSimulation.Run(
            years, seed, coefficientsPath, schoolNamesPath, autumnDataDir, startYear);
        var text = KokoSim.Balance.ManagerSimulation.Report(result, seed, autumnDataDir is not null);
        Console.Write(text);
        WriteReport(reportPath, text);
        return 0;
    }

    private static int RunSimulateNation(string[] args)
    {
        var years = 10;
        var seed = 42UL;
        string? reportPath = null;
        string? schoolNamesPath = null;
        string? coefficientsPath = null;
        string? autumnDataDir = null;
        var startYear = 2025;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--years":
                    years = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture);
                    break;
                case "--seed":
                    seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture);
                    break;
                case "--report":
                    reportPath = RequireValue(args, ref i);
                    break;
                case "--school-names":
                    schoolNamesPath = RequireValue(args, ref i);
                    break;
                case "--coefficients":
                    coefficientsPath = RequireValue(args, ref i);
                    break;
                case "--autumn":
                    autumnDataDir = RequireValue(args, ref i);
                    break;
                case "--start-year":
                    startYear = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture);
                    break;
                default:
                    return Fail($"未知のオプション: {args[i]}");
            }
        }

        var history = KokoSim.Balance.NationSimulation.Run(
            years, seed, schoolNamesPath, coefficientsPath, autumnDataDir, startYear);
        var text = KokoSim.Balance.NationSimulation.Report(history, seed);
        Console.Write(text);
        WriteReport(reportPath, text);
        return 0;
    }

    private static int RunSimulateCareer(string[] args)
    {
        var years = 10;
        var seed = 42UL;
        string? reportPath = null;
        string? coefficientsPath = null;
        string? eventsPath = null;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--years":
                    years = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture);
                    break;
                case "--seed":
                    seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture);
                    break;
                case "--report":
                    reportPath = RequireValue(args, ref i);
                    break;
                case "--coefficients":
                    coefficientsPath = RequireValue(args, ref i);
                    break;
                case "--events":
                    eventsPath = RequireValue(args, ref i);
                    break;
                default:
                    return Fail($"未知のオプション: {args[i]}");
            }
        }

        var summary = KokoSim.Balance.CareerSimulation.Run(years, seed, coefficientsPath, eventsPath);
        var text = KokoSim.Balance.CareerSimulation.Report(summary, seed);
        Console.Write(text);
        WriteReport(reportPath, text);
        return 0;
    }

    private static int RunSimulateGames(string[] args)
    {
        var games = 10000;
        var seed = 42UL;
        string? reportPath = null;
        string? coefficientsPath = null;
        string? stadiumId = null;
        var useTacticsBrain = false;
        var applyWeather = false;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--games":
                    games = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture);
                    break;
                case "--seed":
                    seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture);
                    break;
                case "--report":
                    reportPath = RequireValue(args, ref i);
                    break;
                case "--coefficients":
                    coefficientsPath = RequireValue(args, ref i);
                    break;
                case "--stadium":
                    stadiumId = RequireValue(args, ref i);
                    break;
                case "--tactics":
                    useTacticsBrain = true;
                    break;
                case "--weather":
                    // 夏場の気温モデル（issue #120）。夏場帯（games_10k_summer）の実測に使う。
                    applyWeather = true;
                    break;
                default:
                    return Fail($"未知のオプション: {args[i]}");
            }
        }

        var stats = GameSimulation.Run(games, seed, coefficientsPath, ResolveStadium(stadiumId), useTacticsBrain, applyWeather);
        var text = GameSimulation.Report(stats, seed);
        Console.Write(text);
        WriteReport(reportPath, text);
        return 0;
    }

    /// <summary>
    /// 走力・守備の能力差が守備範囲と失点に効く大きさの計測（issue #832）。**係数も帯も動かさない**。
    /// </summary>
    private static int RunDefenseSensitivity(string[] args)
    {
        var games = KokoSim.Balance.DefenseSensitivitySimulation.DefaultGames;
        var seed = 42UL;
        string? reportPath = null;
        string? coefficientsPath = null;
        string? cachePath = null;
        double? budgetSec = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--games": games = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--seed": seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--report": reportPath = RequireValue(args, ref i); break;
                case "--coefficients": coefficientsPath = RequireValue(args, ref i); break;
                case "--cache": cachePath = RequireValue(args, ref i); break;
                case "--budget-sec": budgetSec = double.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        var (text, remaining) = KokoSim.Balance.DefenseSensitivitySimulation.Run(games, seed, coefficientsPath, cachePath, budgetSec);
        if (text is null)
        {
            Console.WriteLine($"時間枠を使い切りました。未測定の条件が {remaining} 件あります。同じコマンドをもう一度回すと続きから測ります（--cache {cachePath}）。");
            return 3;
        }
        Console.Write(text);
        WriteReport(reportPath, text);
        return 0;
    }

    /// <summary>
    /// 主将の起用ジレンマ（issue #860 C）: 「主将スタメン」と「最良選手スタメン＋主将ベンチ（伝令）」の
    /// 勝率比較。係数も帯も動かさない計測専用コマンド。
    /// </summary>
    private static int RunCaptainUsage(string[] args)
    {
        var games = 3000;
        var seed = 42UL;
        string? reportPath = null;
        string? coefficientsPath = null;
        var leadership = 85;
        var mental = 75;
        var battingGap = 10;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--games": games = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--seed": seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--report": reportPath = RequireValue(args, ref i); break;
                case "--coefficients": coefficientsPath = RequireValue(args, ref i); break;
                case "--leadership": leadership = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--mental": mental = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--batting-gap": battingGap = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }

        var result = KokoSim.Balance.CaptainUsageSimulation.Run(games, seed, coefficientsPath, leadership, mental, battingGap);
        var text = KokoSim.Balance.CaptainUsageSimulation.Report(result, seed, leadership, mental, battingGap);
        Console.Write(text);
        WriteReport(reportPath, text);
        return 0;
    }

    /// <summary>敵AIの継投の出方をティア別・理由別に測る（issue #2370）。係数・帯・解決式は一切変えない計測専用コマンド。</summary>
    private static int RunReliefFrequency(string[] args)
    {
        var games = 2000;
        var seed = 42UL;
        string? reportPath = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--games": games = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--seed": seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--report": reportPath = RequireValue(args, ref i); break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        var text = ReliefFrequency.Report(ReliefFrequency.Run(games, seed), games, seed);
        Console.Write(text);
        WriteReport(reportPath, text);
        return 0;
    }

    /// <summary>「頭を越えた！」字幕の対象打球の実測（issue #1738）。係数・帯・解決式は一切変えない計測専用コマンド。</summary>
    private static int RunOverTheHead(string[] args)
    {
        var atBats = 400000;
        var seed = 42UL;
        string? reportPath = null;
        string? stadiumId = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--stadium": stadiumId = RequireValue(args, ref i); break;
                case "--at-bats": atBats = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--seed": seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--report": reportPath = RequireValue(args, ref i); break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        var text = AtBatSimulation.OverTheHeadProbe(atBats, seed, ResolveStadium(stadiumId));
        Console.Write(text);
        WriteReport(reportPath, text);
        return 0;
    }

    /// <summary>入部時点の投手寄り率の実測（issue #1792）。係数・帯は動かさない計測専用コマンド。</summary>
    private static int RunPitcherRoleCalibration(string[] args)
    {
        var cohorts = 4000;
        var seed = 42UL;
        string? reportPath = null;
        string? coefficientsPath = null;
        double? talentCenter = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--cohorts": cohorts = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--seed": seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--report": reportPath = RequireValue(args, ref i); break;
                case "--coefficients": coefficientsPath = RequireValue(args, ref i); break;
                case "--talent-center": talentCenter = double.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }

        var rc = coefficientsPath is null
            ? new KokoSim.Engine.Season.RosterCoefficients()
            : CoefficientsLoader.LoadFromFile(coefficientsPath).Roster;
        var result = KokoSim.Balance.PitcherRoleCalibration.Run(cohorts, seed, rc, talentCenter);
        var text = KokoSim.Balance.PitcherRoleCalibration.Report(result, cohorts, seed, rc, talentCenter);
        Console.Write(text);
        WriteReport(reportPath, text);
        return 0;
    }

    /// <summary>本塁打の実測（issue #1014）。係数・帯・解決式は一切変えない計測専用コマンド。</summary>
    private static int RunAnalyticsProfile(string[] args)
    {
        var games = 8000;
        var seed = 42UL;
        var skillsOnly = false;
        string? reportPath = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--games": games = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--seed": seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--skills-only": skillsOnly = true; break;
                case "--report": reportPath = RequireValue(args, ref i); break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        var text = AnalyticsProfile.Run(games, seed, skillsOnly);
        Console.Write(text);
        WriteReport(reportPath, text);
        return 0;
    }

    private static int RunHrMeasure(string[] args)
    {
        var o = new HomeRunMeasurement.Options();
        string? reportPath = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--games": o = o with { Games = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture) }; break;
                case "--seed": o = o with { Seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture) }; break;
                case "--save": o = o with { SavePath = RequireValue(args, ref i) }; break;
                case "--only": o = o with { Only = new System.Collections.Generic.HashSet<string>(RequireValue(args, ref i).Split(',')) }; break;
                case "--coefficients": o = o with { CoefficientsPath = RequireValue(args, ref i) }; break;
                case "--report": reportPath = RequireValue(args, ref i); break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        var text = HomeRunMeasurement.Run(o, msg => Console.Error.WriteLine(msg));
        Console.Write(text);
        WriteReport(reportPath, text);
        return 0;
    }

    /// <summary>レポート先のディレクトリが無ければ作ってから書く（issue #1232: out/ の無い clone 直後に calibrate 等が落ちていた）。</summary>
    private static void WriteReportFile(string reportPath, string text)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(reportPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(reportPath, text);
    }

    private static void WriteReport(string? reportPath, string text)
    {
        if (reportPath is null) return;
        var dir = Path.GetDirectoryName(Path.GetFullPath(reportPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(reportPath, text);
        Console.WriteLine($"レポートを出力しました: {reportPath}");
    }

    /// <summary>走者二塁のゴロ凡打で二塁走者が三塁へ走った割合と憤死率（issue #1418）。</summary>
    private static int RunGrounderAdvance(string[] args)
    {
        var games = 4000;
        var seed = 42UL;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--games": games = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--seed": seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        Console.Write(GameSimulation.RunGrounderAdvance(games, seed));
        return 0;
    }

    /// <summary>失策の種類別の出現数（issue #812）。</summary>
    private static int RunErrorKinds(string[] args)
    {
        var games = 2000;
        var seed = 42UL;
        string? coefficientsPath = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--games": games = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--seed": seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--coefficients": coefficientsPath = RequireValue(args, ref i); break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        Console.Write(GameSimulation.RunErrorKinds(games, seed, coefficientsPath));
        return 0;
    }

    private static int RunCatchErrorRange(string[] args)
    {
        var games = 2000;
        var seed = 42UL;
        string? coefficientsPath = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--games": games = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--seed": seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--coefficients": coefficientsPath = RequireValue(args, ref i); break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        Console.Write(GameSimulation.RunCatchErrorRange(games, seed, coefficientsPath));
        return 0;
    }

    private static int RunBuntFielders(string[] args)
    {
        var games = 2000;
        var seed = 42UL;
        var yaml = "data/coefficients.yaml";
        var sets = new List<string> { "" };
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--games": games = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--seed": seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--coefficients": yaml = RequireValue(args, ref i); break;
                case "--set": sets.AddRange(RequireValue(args, ref i).Split('|')); break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        Console.Write(BuntFielders.Run(games, seed, yaml, sets));
        return 0;
    }

    /// <summary>
    /// 内野ゴロの判定margin分布を実測する（issue #358）。帯に内野安打の指標が無いため、
    /// 守備の所要時間に関わる係数を動かす前後の比較はこのコマンドで行う。
    /// </summary>
    private static int RunInfieldTiming(string[] args, bool profile = false)
    {
        var atBats = 40000;
        var seed = 42UL;
        string? coefficientsPath = null;
        string? stadiumId = null;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--at-bats":
                case "--games":
                    atBats = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture);
                    break;
                case "--seed":
                    seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture);
                    break;
                case "--coefficients":
                    coefficientsPath = RequireValue(args, ref i);
                    break;
                case "--stadium":
                    stadiumId = RequireValue(args, ref i);
                    break;
                default:
                    return Fail($"未知のオプション: {args[i]}");
            }
        }

        if (profile)
        {
            // 内野安打の型別内訳（issue #759）
            var p = AtBatSimulation.RunInfieldHitProfile(atBats, seed, coefficientsPath, ResolveStadium(stadiumId));
            Console.WriteLine($"# 内野安打の内訳（seed {seed}・{atBats}打席）");
            Console.WriteLine();
            Console.Write(p.ToMarkdown());
            return 0;
        }

        var timing = AtBatSimulation.RunInfieldTiming(atBats, seed, coefficientsPath, ResolveStadium(stadiumId));
        Console.WriteLine($"# 内野ゴロの判定margin（seed {seed}・{atBats}打席）");
        Console.WriteLine();
        Console.Write(timing.ToMarkdown());
        return 0;
    }

    /// <summary>内野ゴロの向き別の「抜けた/止まった」と処理野手の内訳（issue #1789）。</summary>
    private static int RunGrounderGapProfile(string[] args)
    {
        var atBats = 40000;
        var seed = 42UL;
        string? coefficientsPath = null;
        string? stadiumId = null;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--at-bats":
                case "--games":
                    atBats = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture);
                    break;
                case "--seed":
                    seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture);
                    break;
                case "--coefficients":
                    coefficientsPath = RequireValue(args, ref i);
                    break;
                case "--stadium":
                    stadiumId = RequireValue(args, ref i);
                    break;
                default:
                    return Fail($"未知のオプション: {args[i]}");
            }
        }

        var p = AtBatSimulation.RunGrounderGapProfile(atBats, seed, coefficientsPath, ResolveStadium(stadiumId));
        Console.WriteLine($"# 内野ゴロの向き別：止まった/抜けた（seed {seed}・{atBats}打席）");
        Console.WriteLine();
        Console.Write(p.ToMarkdown());
        return 0;
    }

    /// <summary>
    /// 試合の経路でセンター方向のゴロの抜け方を走者の状況別・内野の配置別に測る（issue #2249）。測るだけ。
    /// <c>--brain none|standard|ai</c>（既定 none＝simulate-games と同じ試合）。<c>--no-runner-alignment</c> で
    /// 併殺態勢・二塁けん制の寄せ量を0にした反実仮想を回す。
    /// </summary>
    private static int RunGrounderGapGames(string[] args)
    {
        var games = 10000;
        var seed = 42UL;
        string? coefficientsPath = null;
        string? reportPath = null;
        var brain = KokoSim.Balance.GrounderGapGames.BrainKind.None;
        var noRunnerAlignment = false;
        double? dpLat = null, dpFwd = null, pkLat = null, ssMax = null;
        string? summaryLabel = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--games": games = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--seed": seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--coefficients": coefficientsPath = RequireValue(args, ref i); break;
                case "--report": reportPath = RequireValue(args, ref i); break;
                case "--no-runner-alignment": noRunnerAlignment = true; break;
                // 寄せ量の一時的な上書き（issue #2249 続き）。data/ と C# 既定は変えない。
                case "--dp-lateral": dpLat = double.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--dp-forward": dpFwd = double.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--pickoff-lateral": pkLat = double.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--ss-max-lateral": ssMax = double.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture); break;
                case "--summary": summaryLabel = RequireValue(args, ref i); break;
                case "--check-through":
                {
                    // 「抜けた」の定義（処理野手が外野手）と ThroughInfield の食い違いを打席の経路で数えて終わる。
                    var n = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture);
                    var (g, both, flagOnly, roleOnly) = AtBatSimulation.CheckThroughDefinition(n, seed);
                    Console.WriteLine($"ゴロ系 {g}: 両方 {both}・ThroughInfield だけ {flagOnly}・処理野手が外野だけ {roleOnly}");
                    return 0;
                }
                case "--brain":
                    brain = RequireValue(args, ref i) switch
                    {
                        "none" => KokoSim.Balance.GrounderGapGames.BrainKind.None,
                        "standard" => KokoSim.Balance.GrounderGapGames.BrainKind.Standard,
                        "ai" => KokoSim.Balance.GrounderGapGames.BrainKind.Ai,
                        var v => throw new ArgumentException($"--brain は none|standard|ai: {v}"),
                    };
                    break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        var shift = dpLat is null && dpFwd is null && pkLat is null && ssMax is null
            ? null
            : new KokoSim.Balance.GrounderGapGames.ShiftOverride(dpLat, dpFwd, pkLat, ssMax);
        var p = KokoSim.Balance.GrounderGapGames.Run(games, seed, brain, noRunnerAlignment, coefficientsPath, shift);
        if (summaryLabel is not null)
        {
            // 掃引の比較用に1行だけ出す（見出しは --summary-header で別に出す）。
            Console.WriteLine(KokoSim.Balance.GrounderGapGames.SummaryRow(p, summaryLabel));
            return 0;
        }
        var text = KokoSim.Balance.GrounderGapGames.ToMarkdown(p, brain, noRunnerAlignment, seed);
        Console.Write(text);
        WriteReport(reportPath, text);
        return 0;
    }

    /// <summary>外野手の到達の実測（issue #1802）: 距離×滞空時間の捕球率格子を向き別に出す。</summary>
    private static int RunOutfieldReachProfile(string[] args)
    {
        var atBats = 60000;
        var seed = 42UL;
        string? coefficientsPath = null;
        string? stadiumId = null;
        string? csvPath = null;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--at-bats":
                case "--games":
                    atBats = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture);
                    break;
                case "--seed":
                    seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture);
                    break;
                case "--coefficients":
                    coefficientsPath = RequireValue(args, ref i);
                    break;
                case "--stadium":
                    stadiumId = RequireValue(args, ref i);
                    break;
                case "--csv":
                    csvPath = RequireValue(args, ref i);
                    break;
                default:
                    return Fail($"未知のオプション: {args[i]}");
            }
        }

        var p = AtBatSimulation.RunOutfieldReachProfile(atBats, seed, coefficientsPath, ResolveStadium(stadiumId), csvPath);
        Console.WriteLine($"# 外野手の到達：距離×滞空時間の捕球率（seed {seed}・{atBats}打席）");
        Console.WriteLine();
        Console.Write(p.ToMarkdown());
        return 0;
    }

    /// <summary>一塁手・三塁手の標準守備位置の検討（issue #1640）: 線際・三遊間/一二塁間の分布を打席単位で実測する。</summary>
    private static int RunCornerLineProfile(string[] args)
    {
        var atBats = 40000;
        var seed = 42UL;
        string? coefficientsPath = null;
        string? stadiumId = null;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--at-bats":
                case "--games":
                    atBats = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture);
                    break;
                case "--seed":
                    seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture);
                    break;
                case "--coefficients":
                    coefficientsPath = RequireValue(args, ref i);
                    break;
                case "--stadium":
                    stadiumId = RequireValue(args, ref i);
                    break;
                default:
                    return Fail($"未知のオプション: {args[i]}");
            }
        }

        var p = AtBatSimulation.RunCornerLineProfile(atBats, seed, coefficientsPath, ResolveStadium(stadiumId));
        Console.WriteLine($"# 一塁手・三塁手の線際/三遊間分布（seed {seed}・{atBats}打席）");
        Console.WriteLine();
        Console.Write(p.ToMarkdown());
        return 0;
    }

    /// <summary>一塁手・三塁手の標準守備位置の検討（issue #1640）: 試合単位で線際/間の抜け・得点・打率・BABIP・失策を実測する。</summary>
    private static int RunCornerLineGames(string[] args)
    {
        var games = 2000;
        var seed = 42UL;
        string? coefficientsPath = null;
        string? stadiumId = null;
        var applyWeather = false;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--games":
                    games = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture);
                    break;
                case "--seed":
                    seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture);
                    break;
                case "--coefficients":
                    coefficientsPath = RequireValue(args, ref i);
                    break;
                case "--stadium":
                    stadiumId = RequireValue(args, ref i);
                    break;
                case "--weather":
                    applyWeather = true;
                    break;
                default:
                    return Fail($"未知のオプション: {args[i]}");
            }
        }

        var p = GameSimulation.RunCornerLineGames(games, seed, coefficientsPath, ResolveStadium(stadiumId), applyWeather);
        Console.WriteLine($"# 一塁手・三塁手の線際/間（試合単位・seed {seed}・{games}試合・天候{(applyWeather ? "オン" : "オフ")}）");
        Console.WriteLine();
        Console.Write(p.ToMarkdown());
        return 0;
    }

    private static int RunSimulate(string[] args)
    {
        var atBats = 10000;
        var seed = 42UL;
        string? reportPath = null;
        string? coefficientsPath = null;
        string? stadiumId = null;
        var histogram = false;
        var byPitcherRank = false;
        var apex = false;
        var flyShape = false;
        var matchupGrid = false;
        // issue #1014: 1試合（両軍計）の本塁打数の二項近似に使う打席数/試合（simulate-games の実測 ≈76）。
        var paPerGame = 76;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--by-pitcher-rank":
                    byPitcherRank = true;
                    break;
                case "--matchup-grid":
                    // issue matchup-gap-saturation-k-rate: 投手レベル×打者レベルの K%/BB%/被打率 格子。
                    matchupGrid = true;
                    break;
                case "--histogram":
                    histogram = true;
                    break;
                case "--pa-per-game":
                    paPerGame = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture);
                    break;
                case "--apex":
                    // issue #451: 打球の頂点/滞空/4分類の分布診断（フライがフライっぽく見えないの before/after）。
                    apex = true;
                    break;
                case "--fly-shape":
                    // issue #1065: フライのアウトが内野/外野どちらに付くかの分布診断（内野フライ過多の校正用）。
                    flyShape = true;
                    break;
                case "--at-bats":
                case "--games":
                    atBats = int.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture);
                    break;
                case "--seed":
                    seed = ulong.Parse(RequireValue(args, ref i), CultureInfo.InvariantCulture);
                    break;
                case "--report":
                    reportPath = RequireValue(args, ref i);
                    break;
                case "--coefficients":
                    coefficientsPath = RequireValue(args, ref i);
                    break;
                case "--stadium":
                    stadiumId = RequireValue(args, ref i);
                    break;
                default:
                    return Fail($"未知のオプション: {args[i]}");
            }
        }

        var stadium = ResolveStadium(stadiumId);
        var stats = AtBatSimulation.Run(atBats, seed, coefficientsPath, stadium, histogram);
        var text = AtBatSimulation.Report(stats, seed);
        {
            // issue #1014: 本塁打の打球の上側（初速・角度・フェンス上の余裕）と、1試合あたりの本塁打数の二項近似。
            var hr = AtBatSimulation.RunHomeRunProfile(atBats, seed, coefficientsPath, stadium);
            text += "\n## 1試合（両軍計）の本塁打数（issue #1014・打席シムなので二項近似）\n\n"
                + AtBatSimulation.PerGameBinomialMarkdown(stats.HomeRunRate, paPerGame)
                + "\n## 本塁打の打球（初速・角度・フェンス上の余裕）\n\n" + hr.BattedBallMarkdown();
        }
        if (byPitcherRank)
        {
            // issue #402 検証: 投手ランク別の三振率（E・F投手の奪三振是正の確認）。
            var byRank = AtBatSimulation.RunByPitcherRank(atBats, seed, coefficientsPath, stadium);
            text += "\n" + AtBatSimulation.ReportByPitcherRank(byRank, seed);
        }
        if (matchupGrid)
        {
            var grid = AtBatSimulation.RunMatchupGrid(atBats, seed, coefficientsPath);
            text += $"\n## 投打差の格子（各 {atBats:N0} 打席・seed {seed}）\n\n" + grid.ToMarkdown();
        }
        if (apex)
        {
            // issue #451 検証: 打球の頂点/滞空/4分類の分布（外野フライ p50 が実物オーダー20m台に入るかの確認）。
            var profile = AtBatSimulation.RunApexProfile(atBats, seed, coefficientsPath, stadium);
            text += "\n## 打球の頂点/滞空 分布（issue #451 診断）\n\n" + profile.ToMarkdown();
        }
        if (flyShape)
        {
            // issue #1065: フライのアウトの内野/外野比（内野フライ過多の校正用）。
            var shape = AtBatSimulation.RunFlyOutShapeProfile(atBats, seed, coefficientsPath, stadium);
            text += "\n## フライのアウトの内野/外野比（issue #1065 診断）\n\n" + shape.ToMarkdown(paPerGame);
        }
        Console.Write(text);

        if (reportPath is not null)
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(reportPath));
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
            File.WriteAllText(reportPath, text);
            Console.WriteLine($"レポートを出力しました: {reportPath}");
        }

        return 0;
    }

    /// <summary>--stadium で指定された球場idを data/stadiums.yaml から解決し FieldGeometry を返す（未指定は null＝既定球場）。</summary>
    private static FieldGeometry? ResolveStadium(string? stadiumId)
    {
        if (stadiumId is null) return null;
        var catalog = StadiumCatalogLoader.LoadCatalog(FindDataFile("stadiums.yaml"));
        if (!catalog.TryGetValue(stadiumId, out var stadium))
            throw new ArgumentException($"未知の球場id: {stadiumId}（data/stadiums.yaml）");
        return stadium.ToFieldGeometry();
    }

    private static string FindDataFile(string fileName)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "data", fileName);
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        throw new FileNotFoundException($"data/{fileName} が見つかりません。");
    }

    private static string RequireValue(string[] args, ref int i)
    {
        if (i + 1 >= args.Length)
        {
            throw new ArgumentException($"{args[i]} には値が必要です。");
        }
        return args[++i];
    }

    /// <summary>セーブ（.sav＝gzip、または展開済みの JSON）を人が読める JSON に書き出す（issue #2192・全国ロスターを戻す）。</summary>
    private static int RunSaveJson(string[] args)
    {
        string? input = null, output = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--in": input = RequireValue(args, ref i); break;
                case "--out": output = RequireValue(args, ref i); break;
                default: return Fail($"未知の引数: {args[i]}");
            }
        }
        if (input is null || output is null) return Fail("save-json には --in と --out が要る");
        string text;
        using (var fs = File.OpenRead(input))
        {
            var gz = fs.ReadByte() == 0x1f && fs.ReadByte() == 0x8b;
            fs.Position = 0;
            using Stream s = gz ? new System.IO.Compression.GZipStream(fs, System.IO.Compression.CompressionMode.Decompress) : fs;
            using var reader = new StreamReader(s, System.Text.Encoding.UTF8);
            text = reader.ReadToEnd();
        }
        File.WriteAllText(output, KokoSim.Engine.Saves.SaveCodec.ToReadableJson(text));
        Console.WriteLine($"書き出しました: {output}");
        return 0;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("KokoSim.Balance — ヘッドレスシミュレーションCLI");
        Console.WriteLine();
        Console.WriteLine("使い方:");
        Console.WriteLine("  simulate        [--at-bats N] [--seed S] [--report path] [--coefficients data/coefficients.yaml] [--stadium ID] [--histogram] [--apex] [--by-pitcher-rank] [--matchup-grid] [--pa-per-game 76]");
        Console.WriteLine("  simulate-games  [--games N]   [--seed S] [--report path] [--coefficients data/coefficients.yaml] [--stadium ID] [--weather] [--tactics]");
        Console.WriteLine("  relief-frequency [--games N] [--seed S] [--report path]   # 敵AIの継投の出方（ティア別・理由別・先発の降板回。issue #2370・計測のみ）");
        Console.WriteLine("  over-the-head   [--at-bats N] [--seed S] [--report path] [--stadium ID]   # 「頭を越えた！」字幕の対象打球の実測（issue #1738・計測のみ）");
        Console.WriteLine("  pitcher-role-calibration [--cohorts N] [--seed S] [--report path] [--coefficients path]   # 入部時点の投手寄り率の実測（issue #1792・計測のみ）");
        Console.WriteLine("  monkey [--seed S] [--minutes M] [--max-cases N] [--kinds match,illegal,save,nation] [--corpus path] [--report path] [--json path] [--replay mk1:...]   # 乱打して壊れ方を探す（設計書26・issue #2077）");
        Console.WriteLine("  save-json --in path.sav --out path.json   # セーブを人が読める JSON に書き出す（全国ロスターを戻す・issue #2192）");
        Console.WriteLine("  analytics-profile [--games N] [--seed S] [--skills-only] [--report path]");
        Console.WriteLine("  hr-measure      [--games N]   [--seed S] [--report path] [--save path/to.sav] [--only id,id] [--coefficients path]");
        Console.WriteLine("                  # 本塁打の実測（issue #1014・計測のみ）: 帯の条件／球場別／季節の気温／実ゲーム条件（県大会・甲子園）／ティア格子／監督の試合");
        Console.WriteLine("                  [--tactics]                              # 両チームに StandardTacticsBrain を付与（敬遠/重盗の校正用）");
        Console.WriteLine("  simulate-tiers  [--games N]   [--seed S] [--report path] [--coefficients data/coefficients.yaml] [--compress-slope X] [--compress-pivot Y]");
        Console.WriteLine("                  # ティア格子（強度30〜60の総当たり）＋実プレイの自校vs相手校＋ランク式の食い違い（issue #536・計測のみ）");
        Console.WriteLine("  defense-sensitivity [--games N] [--seed S] [--report path] [--coefficients data/coefficients.yaml] [--cache path] [--budget-sec S]");
        Console.WriteLine("                  # 走力・守備を20/50/80/100に固定した守備側の失点・BABIP・アウト率＋打撃±30との比較（issue #832・計測のみ）");
        Console.WriteLine("  sidearm-profile [--atbats N] [--seed S] [--report path] [--coefficients ...]   # 投法（サイドスロー）の効き目（issue #1974）");
        Console.WriteLine("  pitch-around    [--atbats N] [--seed S] [--report path] [--coefficients ...]   # くさい所（縁狙い）の効果測定（issue #872）");
        Console.WriteLine("  auto-calibrate  [--map data/calibration-map.yaml] [--coefficients ...] [--targets ...] [--seeds 42] [--at-bats 6000] [--games 400]");
        Console.WriteLine("                  [--budget-sec S] [--trials out/auto-calibrate-trials.json] [--resume] [--report out/auto-calibrate.md] [--apply]");
        Console.WriteLine("                  [--recenter] [--only id,id] [--max-sweeps 4] [--max-evals 10] [--verify-at-bats 10000] [--verify-games 1000] [--no-verify]");
        Console.WriteLine("                  # 帯がずれたとき、対応表の係数だけを動かして帯の中心へ戻す（issue #2069）。既定は差分だけ・--apply で YAML と C# 既定へ書く");
        Console.WriteLine("                  # 前提: AbilitySensitivityTests（能力の効き・逆向き）が緑。終了コード 0=帯の中／2=時間切れ（--resume で続き）／3=人に戻す");
        Console.WriteLine("  ability-sweep   [--games N]   [--seed S] [--report path] [--coefficients ...] [--targets data/balance-targets.yaml] [--only id,id] [--metrics] [--steps N]");
        Console.WriteLine("                  [--pairs] [--extremes]   # 組み合わせ（yaml の pairs の四隅）／極端な値（表示1・99）の章だけ出す（設計書25 段階5）");
        Console.WriteLine("                  [--margins]   # 能力ごとの判定の余裕（σ）と、余裕が3σ残る試合数（yaml の games: を決め直す表・issue #2216。既定 1000 試合）");
        Console.WriteLine("                  # 能力を1つずつ20/80に振り結果が動くかを見る（issue #840・片側だけ変更・先攻後攻入れ替え）");
        Console.WriteLine("  ability-readability [--games N] [--spread-games N] [--seed S] [--report path] [--only id,id] [--delta 10] [--official-games 10] [--practice-games 15] [--ace-share 0.5]");
        Console.WriteLine("                  # 見えない能力の読み取りやすさ（主指標を何年で読めるか・ほかの能力との混ざり・能力で決まる分。設計書25 段階6・計測のみ）");
        Console.WriteLine("  growth-shape    [--years 3] [--schools 400] [--games-per-school 10] [--diagnose-games 400] [--judge-schools 2000] [--mix 球速分:変化球分 ...] [--plan 名前:Menu=分,... ...] [--seed S] [--report path] [--targets data/balance-targets.yaml]");
        Console.WriteLine("                  # 育成の形: 練習の当て方ごとに新入生を育て、能力の相関・尖った型の割合・尖った育て方の強さを出す（設計書25 段階7・#2065）");
        Console.WriteLine("  save-growth     [--years 10,30,50] [--seed S] [--report path]");
        Console.WriteLine("  ai-pitcher-growth [--games 1000] [--schools 60] [--seed S] [--report path]  AI校の投手の成長が球種表に乗っているかと、自校・格下の勝率（issue #2958）");
        Console.WriteLine("  spring-choice   [--years 5] [--careers 20] [--prefs tottori,gunma,osaka] [--start Weak|Middle|Strong] [--spring-fame-factor F] [--seed S] [--report path]  春季大会に毎年出る/毎年辞退するの比較（issue #1820）");
        Console.WriteLine("  skill-acquisition [--schools 100] [--seed S] [--report path]   特殊能力の後天習得・克服・開示の頻度（#1471）");
        Console.WriteLine("                  # 長年プレイのセーブの大きさ・保存/読込の時間（卒業生を丸ごと持つ旧方式と名前の表の新方式・issue #1414）");
        Console.WriteLine("  simulate-career [--years N]   [--seed S] [--report path] [--coefficients data/coefficients.yaml] [--events data/events.yaml]");
        Console.WriteLine("  simulate-nation [--years N]   [--seed S] [--report path] [--school-names data/school-names.yaml]");
        Console.WriteLine("                  [--autumn data] [--start-year 2025]   # 秋の大会フロー(秋季→地区→神宮→センバツ)を併走");
        Console.WriteLine("  simulate-manager[--years N]   [--seed S] [--report path] [--coefficients data/coefficients.yaml]");
        Console.WriteLine("                  [--autumn data] [--start-year 2025]   # 監督校の秋季→センバツ経路を記録");
        Console.WriteLine();
        Console.WriteLine("  # デバッグ観測（設計書17）");
        Console.WriteLine("  trace           [--games N] [--seed S] [--out out/trace.jsonl] [--only game|pitch|pa|end]");
        Console.WriteLine("                  [--coefficients ...] [--stadium ID] [--tactics] [--scenario ID] [--force NAME] [--measure]");
        Console.WriteLine("                  [--ability id=値 ...]   # 能力を指定した均一チーム（遠征校だけ・地元校は全員50）で回す。Id は能力の台帳（例: discipline=80）");
        Console.WriteLine("  trace-diff      --a out/before.jsonl --b out/after.jsonl [--report out/diff.md]");
        Console.WriteLine("                  # 最初に食い違った球と分布差を出す。食い違いがあれば終了コード2");
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }
}
