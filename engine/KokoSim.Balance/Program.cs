using KokoSim.Engine.Season;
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
            CheckInputFilesExist(args);
            return Dispatch(args);
        }
        catch (UsageException e)
        {
            // 引数の打ち間違い（数値でない・値の欠け・未知の --only・無い入力ファイル）はスタックトレースでなく1行で返す（issue #1232）。
            // 測定の実行中に出た例外（engine の不具合）は UsageException ではないので、そのままスタックトレースになる（issue #3017）。
            return Fail($"引数エラー: {e.Message}");
        }
    }

    /// <summary>入力として読むファイルを渡すオプション。測り始める前に在るかを確かめる（無いと測定の途中でスタックトレースになる）。</summary>
    private static readonly string[] InputFileOptions = { "--coefficients", "--targets", "--school-names", "--events", "--save", "--a", "--b", "--in" };

    private static void CheckInputFilesExist(string[] args)
    {
        for (var i = 1; i + 1 < args.Length; i++)
        {
            if (Array.IndexOf(InputFileOptions, args[i]) < 0) continue;
            if (!File.Exists(args[i + 1])) throw new UsageException($"ファイルが無い: {args[i + 1]}（{args[i]}）");
            i++;
        }
    }

    private static int ParseInt(string name, string v) =>
        int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var r) ? r : throw new UsageException($"{name} には整数が必要です: {v}");

    private static ulong ParseULong(string name, string v) =>
        ulong.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var r) ? r : throw new UsageException($"{name} には0以上の整数が必要です: {v}");

    private static double ParseDouble(string name, string v) =>
        double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var r) ? r : throw new UsageException($"{name} には数値が必要です: {v}");

    private static T ParseEnum<T>(string[] args, ref int i) where T : struct, Enum
    {
        var name = args[i];
        var v = RequireValue(args, ref i);
        return Enum.TryParse<T>(v, ignoreCase: true, out var r) && Enum.IsDefined(r)
            ? r : throw new UsageException($"{name} の値が不明: {v}（{string.Join("|", Enum.GetNames<T>())}）");
    }

    private static int RequireInt(string[] args, ref int i) { var n = args[i]; return ParseInt(n, RequireValue(args, ref i)); }
    private static ulong RequireULong(string[] args, ref int i) { var n = args[i]; return ParseULong(n, RequireValue(args, ref i)); }
    private static double RequireDouble(string[] args, ref int i) { var n = args[i]; return ParseDouble(n, RequireValue(args, ref i)); }

    /// <summary>コマンド名→実行関数。Dispatch と「使い方に全部載っているか」のテストが同じ表を見る（issue #3093）。</summary>
    internal static readonly IReadOnlyDictionary<string, Func<string[], int>> Commands = new Dictionary<string, Func<string[], int>>
    {
        ["simulate"] = a => RunSimulate(a),
        ["simulate-games"] = a => RunSimulateGames(a),
        ["simulate-career"] = a => RunSimulateCareer(a),
        ["simulate-nation"] = a => RunSimulateNation(a),
        ["simulate-manager"] = a => RunSimulateManager(a),
        ["simulate-tiers"] = a => RunSimulateTiers(a),
        ["defense-sensitivity"] = a => RunDefenseSensitivity(a),
        ["ability-sweep"] = a => RunAbilitySweep(a),
        ["ability-readability"] = a => RunAbilityReadability(a),
        ["save-growth"] = a => RunSaveGrowth(a),
        ["spring-choice"] = a => RunSpringChoice(a),
        ["growth-shape"] = a => RunGrowthShape(a),
        ["skill-acquisition"] = a => RunSkillAcquisition(a),
        ["pitch-around"] = a => RunPitchAround(a),
        ["sidearm-profile"] = a => RunSidearmProfile(a),
        ["ai-pitcher-growth"] = a => RunAiPitcherGrowth(a),
        ["ai-bench-catcher"] = a => RunAiBenchCatcher(a),
        ["calibrate"] = a => RunCalibrate(a),
        ["auto-calibrate"] = a => RunAutoCalibrate(a),
        ["infield-timing"] = a => RunInfieldTiming(a),
        ["infield-hit-profile"] = a => RunInfieldTiming(a, profile: true),
        ["corner-line-profile"] = a => RunCornerLineProfile(a),
        ["corner-line-games"] = a => RunCornerLineGames(a),
        ["grounder-gap-profile"] = a => RunGrounderGapProfile(a),
        ["grounder-gap-games"] = a => RunGrounderGapGames(a),
        ["outfield-reach-profile"] = a => RunOutfieldReachProfile(a),
        ["error-kinds"] = a => RunErrorKinds(a),
        ["catch-error-range"] = a => RunCatchErrorRange(a),
        ["bunt-fielders"] = a => RunBuntFielders(a),
        ["grounder-advance"] = a => RunGrounderAdvance(a),
        ["trace"] = a => RunTrace(a),
        ["trace-diff"] = a => RunTraceDiff(a),
        ["relief-frequency"] = a => RunReliefFrequency(a),
        ["summer-profile"] = a => RunSummerProfile(a),
        ["hr-measure"] = a => RunHrMeasure(a),
        ["analytics-profile"] = a => RunAnalyticsProfile(a),
        ["trait-talk-probe"] = a => RunTraitTalkProbe(a),
        ["trait-talk"] = a => RunTraitTalk(a),
        ["home-throws"] = a => RunHomeThrows(a),
        ["pitcher-role-calibration"] = a => RunPitcherRoleCalibration(a),
        ["monkey"] = a => KokoSim.Balance.Monkey.MonkeyCommand.Run(a),
        ["save-json"] = a => RunSaveJson(a),
    };

    private static int Dispatch(string[] args)
        => Commands.TryGetValue(args[0], out var run) ? run(args[1..]) : Fail($"未知のコマンド: {args[0]}");

    /// <summary>デバッグ観測（設計書17 §4.4）: 1球単位のトレースを JSONL で書き出す。</summary>
    private static int RunTrace(string[] args)
    {
        var o = new KokoSim.Balance.Debugging.TraceCommand.Options();
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--games": o = o with { Games = RequireInt(args, ref i) }; break;
                case "--seed": o = o with { Seed = RequireULong(args, ref i) }; break;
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
                case "--seed": seed = RequireULong(args, ref i); break;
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
                            .Select(x => ParseULong("--seeds", x)).ToArray(),
                    };
                    break;
                case "--at-bats": o = o with { AtBats = RequireInt(args, ref i) }; break;
                case "--games": o = o with { Games = RequireInt(args, ref i) }; break;
                case "--budget-sec": o = o with { BudgetSec = RequireDouble(args, ref i) }; break;
                case "--trials": o = o with { TrialsPath = RequireValue(args, ref i) }; break;
                case "--resume": o = o with { Resume = true }; break;
                case "--report": o = o with { ReportPath = RequireValue(args, ref i) }; break;
                case "--apply": o = o with { Apply = true }; break;
                case "--recenter": o = o with { Recenter = true }; break;
                case "--max-sweeps": o = o with { MaxSweeps = RequireInt(args, ref i) }; break;
                case "--max-evals": o = o with { MaxEvals = RequireInt(args, ref i) }; break;
                case "--only":
                    o = o with
                    {
                        Only = new System.Collections.Generic.HashSet<string>(
                            RequireValue(args, ref i).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)),
                    };
                    break;
                case "--verify-at-bats": o = o with { VerifyAtBats = RequireInt(args, ref i) }; break;
                case "--verify-games": o = o with { VerifyGames = RequireInt(args, ref i) }; break;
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
                case "--games": games = RequireInt(args, ref i); break;
                case "--seed": seed = RequireULong(args, ref i); break;
                case "--report": reportPath = RequireValue(args, ref i); break;
                case "--coefficients": coefficientsPath = RequireValue(args, ref i); break;
                // ティア圧縮の掃引（issue #578 Step 1）。指定しなければ C#既定＝実ゲームと同じ値で走る。
                case "--compress-slope": slope = RequireDouble(args, ref i); break;
                case "--compress-pivot": pivot = RequireDouble(args, ref i); break;
                case "--compress-knee": knee = RequireDouble(args, ref i); break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        // 係数ファイルの roster を土台にし、--compress-* だけ上書きする（issue #3092）。
        var rosterBase = coefficientsPath is null ? KokoSim.Engine.Season.RosterCoefficients.Default : CoefficientsLoader.LoadFromFile(coefficientsPath).Roster;
        var roster = slope is null && pivot is null && knee is null
            ? null
            : rosterBase with
            {
                TierCompressionSlope = slope ?? rosterBase.TierCompressionSlope,
                TierCompressionPivot = pivot ?? rosterBase.TierCompressionPivot,
                TierCompressionKnee = knee ?? rosterBase.TierCompressionKnee,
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

    /// <summary>投法（サイドスロー）の効き目（issue #1974）: 同じ能力の投手を上手・横手で投げさせ、右打者・左打者への成績と変化量を並べる。</summary>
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
                case "--atbats": atBats = RequireInt(args, ref i); break;
                case "--seed": seed = RequireULong(args, ref i); break;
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
                case "--games": games = RequireInt(args, ref i); break;
                case "--schools": schools = RequireInt(args, ref i); break;
                case "--seed": seed = RequireULong(args, ref i); break;
                case "--report": reportPath = RequireValue(args, ref i); break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        var report = AiPitcherGrowthProbe.Report(games, schools, seed);
        if (reportPath is not null) WriteReportFile(reportPath, report);
        Console.WriteLine(report);
        return 0;
    }

    /// <summary>相手校の控えに捕手がいない学校の割合の計測（issue #3254）。</summary>
    private static int RunAiBenchCatcher(string[] args)
    {
        var schools = 200;
        var seed = 42UL;
        string? reportPath = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--schools": schools = RequireInt(args, ref i); break;
                case "--seed": seed = RequireULong(args, ref i); break;
                case "--report": reportPath = RequireValue(args, ref i); break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        var report = AiBenchCatcherProbe.Report(schools, seed);
        if (reportPath is not null) WriteReportFile(reportPath, report);
        Console.WriteLine(report);
        return 0;
    }

    /// <summary>くさい所（issue #872）の効果測定: 強打者×制球3段で「方針なし／くさい所」を比べる。</summary>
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
                case "--atbats": atBats = RequireInt(args, ref i); break;
                case "--seed": seed = RequireULong(args, ref i); break;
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
                case "--games": games = RequireInt(args, ref i); break;
                case "--seed": seed = RequireULong(args, ref i); break;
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
                case "--games": games = RequireInt(args, ref i); gamesGiven = true; break;
                case "--seed": seed = RequireULong(args, ref i); break;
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
                case "--steps": steps = RequireInt(args, ref i); break;
                // 調整中は見たい項目だけ回す（全24項目×2水準は重い）。例: --only speed,steal,steal_fast,catcher_arm
                case "--only": only = new System.Collections.Generic.HashSet<string>(
                    RequireValue(args, ref i).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)); break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        var targets = ResolveAbilityTargets(targetsPath);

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
                case "--games": games = RequireInt(args, ref i); break;
                case "--spread-games": spreadGames = RequireInt(args, ref i); break;
                case "--seed": seed = RequireULong(args, ref i); break;
                case "--report": reportPath = RequireValue(args, ref i); break;
                case "--coefficients": coefficientsPath = RequireValue(args, ref i); break;
                case "--targets": targetsPath = RequireValue(args, ref i); break;
                case "--only": only = new System.Collections.Generic.HashSet<string>(
                    RequireValue(args, ref i).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)); break;
                case "--delta": o = o with { Delta = RequireDouble(args, ref i) }; break;
                case "--official-games": o = o with { OfficialGames = RequireInt(args, ref i) }; break;
                case "--practice-games": o = o with { PracticeGames = RequireInt(args, ref i) }; break;
                case "--ace-share": o = o with { AceShare = RequireDouble(args, ref i) }; break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        var targets = ResolveAbilityTargets(targetsPath);

        var result = AbilitySweep.Run(games, seed, coefficientsPath, only, metrics: true, splitKeys: AbilitySweep.SplitMetricKeys(targets));
        var spreads = AnalyticsProfile.MetricSpreads(spreadGames, seed, coefficientsPath);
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
                case "--schools": schools = RequireInt(args, ref i); break;
                case "--seed": seed = RequireULong(args, ref i); break;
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
                case "--years": o = o with { Years = RequireInt(args, ref i) }; break;
                case "--schools": o = o with { Schools = RequireInt(args, ref i) }; break;
                case "--games-per-school": o = o with { GamesPerSchool = RequireInt(args, ref i) }; break;
                case "--diagnose-games": o = o with { DiagnoseGames = RequireInt(args, ref i) }; break;
                case "--judge-schools": o = o with { JudgeSchools = RequireInt(args, ref i) }; break;
                case "--seed": o = o with { Seed = RequireULong(args, ref i) }; break;
                case "--coefficients": o = o with { CoefficientsPath = RequireValue(args, ref i) }; break;
                case "--mix":
                {
                    var parts = RequireValue(args, ref i).Split(':');
                    if (parts.Length != 2) return Fail("--mix は 球速分:変化球分（例 20:10）");
                    o = o with { Mixes = o.Mixes.Append((ParseInt("--mix", parts[0]), ParseInt("--mix", parts[1]))).ToArray() };
                    break;
                }
                case "--plan":
                {
                    // 名前:Menu=分,Menu=分,...（週300分のとき。Defense＝ふだんの守備練習）
                    var v = RequireValue(args, ref i);
                    var colon = v.IndexOf(':');
                    const string planUsage = "--plan は 名前:Menu=分,...（例 B:Batting=70,Pitching=50,Defense=40）";
                    if (colon <= 0) return Fail(planUsage);
                    var items = new List<(string, int)>();
                    foreach (var part in v[(colon + 1)..].Split(','))
                    {
                        var kv = part.Split('=');
                        if (kv.Length != 2 || kv[0].Trim().Length == 0 || !int.TryParse(kv[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes))
                            throw new UsageException($"{planUsage}。「{part}」は Menu=分 の形ではない");
                        items.Add((kv[0].Trim(), minutes));
                    }
                    o = o with { Plans = o.Plans.Append((v[..colon], (IReadOnlyList<(string, int)>)items.ToArray())).ToArray() };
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
            Console.WriteLine($"残る割合が基準を下回った型（seed {o.Seed}・{o.Schools}校）: {f.Spec.Label}（{f.Regimen}）{f.Survival:0.00}{GrowthShape.NoteIfUncomputable(f.Survival)}");
        foreach (var j in result.Judged ?? Array.Empty<GrowthShape.SeedAverage>())
            if (!GrowthShape.Passes(j.Survival, targets.MinSurvival))
                Console.WriteLine($"Heavy と同じ判定で下回った型: {j.Spec.Label}（{j.Regimen}）{j.Survival:0.00}{GrowthShape.NoteIfUncomputable(j.Survival)}");
        return 0;
    }

    /// <summary>長年プレイしたときのセーブの大きさ・保存/読込の時間（issue #1414）。セーブの形や保存の方式を変えたときに前後を比べる。</summary>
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
                    .Select(v => ParseInt("--years", v)).ToArray(); break;
                case "--seed": seed = RequireULong(args, ref i); break;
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
                case "--years": o = o with { Years = RequireInt(args, ref i) }; break;
                case "--careers": o = o with { Careers = RequireInt(args, ref i) }; break;
                case "--seed": o = o with { Seed = RequireULong(args, ref i) }; break;
                case "--prefs": o = o with { Prefectures = RequireValue(args, ref i).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) }; break;
                case "--start": o = o with { Start = ParseEnum<KokoSim.Engine.Season.StartStrength>(args, ref i) }; break;
                case "--spring-fame-factor": o = o with { SpringFameFactor = RequireDouble(args, ref i) }; break;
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
                    years = RequireInt(args, ref i);
                    break;
                case "--seed":
                    seed = RequireULong(args, ref i);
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
                    startYear = RequireInt(args, ref i);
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
                    years = RequireInt(args, ref i);
                    break;
                case "--seed":
                    seed = RequireULong(args, ref i);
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
                    startYear = RequireInt(args, ref i);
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
                    years = RequireInt(args, ref i);
                    break;
                case "--seed":
                    seed = RequireULong(args, ref i);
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
                    games = RequireInt(args, ref i);
                    break;
                case "--seed":
                    seed = RequireULong(args, ref i);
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
        var text = GameSimulation.Report(stats, seed, TryLoad(() => BalanceTargetsLoader.LoadGameFromFile(FindDataFile("balance-targets.yaml"))));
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
                case "--games": games = RequireInt(args, ref i); break;
                case "--seed": seed = RequireULong(args, ref i); break;
                case "--report": reportPath = RequireValue(args, ref i); break;
                case "--coefficients": coefficientsPath = RequireValue(args, ref i); break;
                case "--cache": cachePath = RequireValue(args, ref i); break;
                case "--budget-sec": budgetSec = RequireDouble(args, ref i); break;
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
                case "--games": games = RequireInt(args, ref i); break;
                case "--seed": seed = RequireULong(args, ref i); break;
                case "--report": reportPath = RequireValue(args, ref i); break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        var text = ReliefFrequency.Report(ReliefFrequency.Run(games, seed), games, seed);
        Console.Write(text);
        WriteReport(reportPath, text);
        return 0;
    }

    /// <summary>夏の県大会10県を実際の地方大会の記録と比べる（issue #3434）。係数・帯は動かさない計測専用コマンド。</summary>
    private static int RunSummerProfile(string[] args)
    {
        IReadOnlyList<ulong> seeds = new[] { 1UL, 2UL, 3UL, 4UL, 5UL };
        string? reportPath = null;
        string? coefficientsPath = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--seed":
                case "--seeds":
                    seeds = RequireValue(args, ref i).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Select(x => ParseULong("--seeds", x)).ToArray();
                    break;
                case "--coefficients": coefficientsPath = RequireValue(args, ref i); break;
                case "--report": reportPath = RequireValue(args, ref i); break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        var text = SummerPrefectureProfile.Report(SummerPrefectureProfile.Run(seeds, coefficientsPath), seeds);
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
                case "--cohorts": cohorts = RequireInt(args, ref i); break;
                case "--seed": seed = RequireULong(args, ref i); break;
                case "--report": reportPath = RequireValue(args, ref i); break;
                case "--coefficients": coefficientsPath = RequireValue(args, ref i); break;
                case "--talent-center": talentCenter = RequireDouble(args, ref i); break;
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

    /// <summary>分析の指標の校正（設計書24 P3b・issue #1911）: 比の線・FIP・LOB%・分位表・能力で決まる分と揺れを測る。係数・帯は動かさない計測専用コマンド。</summary>
    private static int RunTraitTalk(string[] args)
    {
        var schools = 16;
        var seed = 42UL;
        double fame = 50, opponent = 50;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--schools": schools = RequireInt(args, ref i); break;
                case "--seed": seed = RequireULong(args, ref i); break;
                case "--fame": fame = RequireInt(args, ref i); break;
                case "--opponent": opponent = RequireInt(args, ref i); break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        Console.WriteLine(TraitTalkSimulation.Run(schools, fame, opponent, seed, new TraitTalkCoefficients()));
        return 0;
    }

    private static int RunTraitTalkProbe(string[] args)
    {
        int teams = 60, games = 48;
        var seed = 42UL;
        var strength = 50.0;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--teams": teams = RequireInt(args, ref i); break;
                case "--games": games = RequireInt(args, ref i); break;
                case "--seed": seed = RequireULong(args, ref i); break;
                case "--strength": strength = RequireInt(args, ref i); break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        Console.WriteLine(TraitTalkProbe.Run(teams, games, seed, strength));
        return 0;
    }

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
                case "--games": games = RequireInt(args, ref i); break;
                case "--seed": seed = RequireULong(args, ref i); break;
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

    /// <summary>本塁打の実測（issue #1014）。係数・帯・解決式は一切変えない計測専用コマンド。</summary>
    private static int RunHrMeasure(string[] args)
    {
        var o = new HomeRunMeasurement.Options();
        string? reportPath = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--games": o = o with { Games = RequireInt(args, ref i) }; break;
                case "--seed": o = o with { Seed = RequireULong(args, ref i) }; break;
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
        OutputFile.WriteAllText(reportPath, text);
    }

    private static void WriteReport(string? reportPath, string text)
    {
        if (reportPath is null) return;
        OutputFile.WriteAllText(reportPath, text);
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
                case "--games": games = RequireInt(args, ref i); break;
                case "--seed": seed = RequireULong(args, ref i); break;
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
                case "--games": games = RequireInt(args, ref i); break;
                case "--seed": seed = RequireULong(args, ref i); break;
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
                case "--games": games = RequireInt(args, ref i); break;
                case "--seed": seed = RequireULong(args, ref i); break;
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
                case "--games": games = RequireInt(args, ref i); break;
                case "--seed": seed = RequireULong(args, ref i); break;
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
                    atBats = RequireInt(args, ref i);
                    break;
                case "--seed":
                    seed = RequireULong(args, ref i);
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
                    atBats = RequireInt(args, ref i);
                    break;
                case "--seed":
                    seed = RequireULong(args, ref i);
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
        int? checkThrough = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--games": games = RequireInt(args, ref i); break;
                case "--seed": seed = RequireULong(args, ref i); break;
                case "--coefficients": coefficientsPath = RequireValue(args, ref i); break;
                case "--report": reportPath = RequireValue(args, ref i); break;
                case "--no-runner-alignment": noRunnerAlignment = true; break;
                // 寄せ量の一時的な上書き（issue #2249 続き）。data/ と C# 既定は変えない。
                case "--dp-lateral": dpLat = RequireDouble(args, ref i); break;
                case "--dp-forward": dpFwd = RequireDouble(args, ref i); break;
                case "--pickoff-lateral": pkLat = RequireDouble(args, ref i); break;
                case "--ss-max-lateral": ssMax = RequireDouble(args, ref i); break;
                case "--summary": summaryLabel = RequireValue(args, ref i); break;
                case "--check-through":
                {
                    // 「抜けた」の定義（処理野手が外野手）と ThroughInfield の食い違いを打席の経路で数えて終わる。
                    // 引数を全部読んでから実行する（後ろの --seed・--coefficients も効かせ、打ち間違いはエラーにする・issue #2997）。
                    checkThrough = RequireInt(args, ref i);
                    break;
                }
                case "--brain":
                    brain = RequireValue(args, ref i) switch
                    {
                        "none" => KokoSim.Balance.GrounderGapGames.BrainKind.None,
                        "standard" => KokoSim.Balance.GrounderGapGames.BrainKind.Standard,
                        "ai" => KokoSim.Balance.GrounderGapGames.BrainKind.Ai,
                        var v => throw new UsageException($"--brain は none|standard|ai: {v}"),
                    };
                    break;
                default: return Fail($"未知のオプション: {args[i]}");
            }
        }
        if (checkThrough is { } ct)
        {
            var (g, both, flagOnly, roleOnly) = AtBatSimulation.CheckThroughDefinition(ct, seed, coefficientsPath);
            Console.WriteLine($"打席数 {ct}・seed {seed}: ゴロ系 {g}: 両方 {both}・ThroughInfield だけ {flagOnly}・処理野手が外野だけ {roleOnly}");
            return 0;
        }
        var shift = dpLat is null && dpFwd is null && pkLat is null && ssMax is null
            ? null
            : new KokoSim.Balance.GrounderGapGames.ShiftOverride(dpLat, dpFwd, pkLat, ssMax);
        var p = KokoSim.Balance.GrounderGapGames.Run(games, seed, brain, noRunnerAlignment, coefficientsPath, shift);
        if (summaryLabel is not null)
        {
            // 掃引の比較用に1行だけ出す。--report にも書く（ファイルには見出し行を付ける・issue #3093）。
            var row = KokoSim.Balance.GrounderGapGames.SummaryRow(p, summaryLabel);
            Console.WriteLine(row);
            WriteReport(reportPath, KokoSim.Balance.GrounderGapGames.SummaryHeader + "\n" + row + "\n");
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
                    atBats = RequireInt(args, ref i);
                    break;
                case "--seed":
                    seed = RequireULong(args, ref i);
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
                    atBats = RequireInt(args, ref i);
                    break;
                case "--seed":
                    seed = RequireULong(args, ref i);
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
                    games = RequireInt(args, ref i);
                    break;
                case "--seed":
                    seed = RequireULong(args, ref i);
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
                    paPerGame = RequireInt(args, ref i);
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
                    atBats = RequireInt(args, ref i);
                    break;
                case "--seed":
                    seed = RequireULong(args, ref i);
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
        var text = AtBatSimulation.Report(stats, seed, TryLoad(() => BalanceTargetsLoader.LoadFromFile(FindDataFile("balance-targets.yaml"))));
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
            var grid = AtBatSimulation.RunMatchupGrid(atBats, seed, coefficientsPath, field: stadium);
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
            OutputFile.WriteAllText(reportPath, text);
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
            throw new UsageException($"未知の球場id: {stadiumId}（data/stadiums.yaml）");
        return stadium.ToFieldGeometry();
    }

    /// <summary>
    /// 能力感度の期待（balance-targets.yaml）を読む。--targets があればそのファイル（無ければエラー）、
    /// 無ければ <see cref="FindDataFile"/> と同じく上のフォルダへ辿って探す（作業フォルダがリポジトリの直下でなくても見つかる・issue #3017）。
    /// どこにも無ければ null（期待なしで回り、レポートに「照合なし」と書く）。
    /// </summary>
    private static AbilitySensitivityTargets? ResolveAbilityTargets(string? targetsPath)
    {
        if (targetsPath is not null)
        {
            if (!File.Exists(targetsPath)) throw new UsageException($"ファイルが無い: {targetsPath}（--targets）");
            return BalanceTargetsLoader.LoadAbilitySensitivityFromFile(targetsPath);
        }
        try { return BalanceTargetsLoader.LoadAbilitySensitivityFromFile(FindDataFile("balance-targets.yaml")); }
        catch (FileNotFoundException) { return null; }
    }

    /// <summary>レポートの帯表示用。yaml が見つからない・読めないときは null（帯は「参考」と出る・issue #3092）。</summary>
    private static T? TryLoad<T>(Func<T> load) where T : class
    {
        try { return load(); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException or InvalidDataException or YamlDotNet.Core.YamlException) { return null; }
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
            throw new UsageException($"{args[i]} には値が必要です。");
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
        OutputFile.WriteAllText(output, KokoSim.Engine.Saves.SaveCodec.ToReadableJson(text));
        Console.WriteLine($"書き出しました: {output}");
        return 0;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("KokoSim.Balance — ヘッドレスシミュレーションCLI");
        Console.WriteLine();
        Console.WriteLine("使い方:");
        Console.WriteLine("  simulate        [--at-bats N] [--seed S] [--report path] [--coefficients data/coefficients.yaml] [--stadium ID] [--histogram] [--apex] [--fly-shape] [--by-pitcher-rank] [--matchup-grid] [--pa-per-game 76]");
        Console.WriteLine("  simulate-games  [--games N]   [--seed S] [--report path] [--coefficients data/coefficients.yaml] [--stadium ID] [--weather] [--tactics]");
        Console.WriteLine("  calibrate       [--seed S] [--report path] [--coefficients path]   # 走塁・送球・バントの物理値の表（設計書02 §4。表の「平均50」は物理Lv50＝表示43）");
        Console.WriteLine("  infield-timing  [--at-bats N] [--seed S] [--coefficients path] [--stadium ID]   # 内野ゴロの判定marginの分布（issue #358・計測のみ）");
        Console.WriteLine("  infield-hit-profile [--at-bats N] [--seed S] [--coefficients path] [--stadium ID]   # 内野安打の型別内訳（issue #759）");
        Console.WriteLine("  corner-line-profile [--at-bats N] [--seed S] [--coefficients path] [--stadium ID]   # 一塁手・三塁手の線際/間の分布を打席単位で（issue #1640）");
        Console.WriteLine("  corner-line-games   [--games N] [--seed S] [--coefficients path] [--stadium ID] [--weather]   # 同じ検討を試合単位で（issue #1640）");
        Console.WriteLine("  grounder-gap-profile [--at-bats N] [--seed S] [--coefficients path] [--stadium ID]   # 内野ゴロの向き別の抜けた/止まった（issue #1789）");
        Console.WriteLine("  grounder-gap-games [--games N] [--seed S] [--report path] [--coefficients path] [--brain none|standard|ai] [--no-runner-alignment] [--dp-lateral X] [--dp-forward X] [--pickoff-lateral X] [--ss-max-lateral X] [--summary ラベル] [--check-through N]");
        Console.WriteLine("                  # 試合の経路でセンター方向のゴロの抜け方を測る（issue #2249）。--summary は掃引用の1行（--report には見出し行つきで書く）");
        Console.WriteLine("  outfield-reach-profile [--at-bats N] [--seed S] [--coefficients path] [--stadium ID] [--csv path]   # 外野手の到達：距離×滞空時間の捕球率（issue #1802）");
        Console.WriteLine("  error-kinds     [--games N] [--seed S] [--coefficients path]   # 失策の種類別の出現数（issue #812）");
        Console.WriteLine("  catch-error-range [--games N] [--seed S] [--coefficients path]   # 捕球失策の範囲の実測");
        Console.WriteLine("  bunt-fielders   [--games N] [--seed S] [--coefficients path] [--set key=value;key=value|...]   # バント処理の野手の内訳と犠打の結果を係数の組ごとに並べる（issue #2304）");
        Console.WriteLine("  grounder-advance [--games N] [--seed S]   # 走者二塁のゴロ凡打で三塁へ走った割合と憤死率（issue #1418）");
        Console.WriteLine("  home-throws     [--games N] [--seed S] [--report path] [--coefficients path] [--tactics]   # 本塁への送球の実測。--tactics は両チームに StandardTacticsBrain を付与（敬遠/重盗の校正用）");
        Console.WriteLine("  relief-frequency [--games N] [--seed S] [--report path]   # 敵AIの継投の出方（ティア別・理由別・先発の降板回。issue #2370・計測のみ）");
        Console.WriteLine("  summer-profile  [--seeds 1,2,3,4,5] [--report path] [--coefficients path]   # 夏の県大会10県の四死球率・打率・得点を実際の地方大会と比べる（issue #3434・計測のみ）");
        Console.WriteLine("  pitcher-role-calibration [--cohorts N] [--seed S] [--report path] [--coefficients path]   # 入部時点の投手寄り率の実測（issue #1792・計測のみ）");
        Console.WriteLine("  monkey [--seed S] [--minutes M] [--max-cases N] [--kinds match,illegal,save,nation] [--corpus path] [--report path] [--json path] [--replay mk1:...]   # 乱打して壊れ方を探す（設計書26・issue #2077）");
        Console.WriteLine("  save-json --in path.sav --out path.json   # セーブを人が読める JSON に書き出す（全国ロスターを戻す・issue #2192）");
        Console.WriteLine("  analytics-profile [--games N] [--seed S] [--skills-only] [--report path]");
        Console.WriteLine("  trait-talk-probe [--teams N] [--games N] [--seed S] [--strength S]");
        Console.WriteLine("  trait-talk [--schools N] [--fame F] [--opponent S] [--seed S]");
        Console.WriteLine("  hr-measure      [--games N]   [--seed S] [--report path] [--save path/to.sav] [--only id,id] [--coefficients path]");
        Console.WriteLine("                  # 本塁打の実測（issue #1014・計測のみ）: 帯の条件／球場別／季節の気温／実ゲーム条件（県大会・甲子園）／ティア格子／監督の試合");
        Console.WriteLine("  simulate-tiers  [--games N]   [--seed S] [--report path] [--coefficients data/coefficients.yaml] [--compress-slope X] [--compress-pivot Y] [--compress-knee Z]");
        Console.WriteLine("                  # ティア格子（強度30〜60の総当たり）＋実プレイの自校vs相手校＋ランク式の食い違い（issue #536・計測のみ）");
        Console.WriteLine("  defense-sensitivity [--games N] [--seed S] [--report path] [--coefficients data/coefficients.yaml] [--cache path] [--budget-sec S]");
        Console.WriteLine("                  # 走力・守備を20/50/80/100に固定した守備側の失点・BABIP・アウト率＋打撃±30との比較（issue #832・計測のみ）");
        Console.WriteLine("  sidearm-profile [--atbats N] [--seed S] [--report path] [--coefficients ...]   # 投法（サイドスロー）の効き目（issue #1974）。上手/横手で同じ投手を比べる＝投法の効きを変えたとき・新しい投法を足したときに回す");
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
        Console.WriteLine("  growth-shape    [--years 3] [--schools 400] [--games-per-school 10] [--diagnose-games 400] [--judge-schools 0（既定＝判定表を出さない。例 2000）] [--mix 球速分:変化球分 ...] [--plan 名前:Menu=分,... ...] [--seed S] [--report path] [--targets data/balance-targets.yaml]");
        Console.WriteLine("                  # 育成の形: 練習の当て方ごとに新入生を育て、能力の相関・尖った型の割合・尖った育て方の強さを出す（設計書25 段階7・#2065）");
        Console.WriteLine("  save-growth     [--years 10,30,50] [--seed S] [--report path]");
        Console.WriteLine("                  # 長年プレイのセーブの大きさ・保存/読込の時間（卒業生を丸ごと持つ旧方式と名前の表の新方式・issue #1414）。セーブの形・保存方式を変えたとき前後を比べる");
        Console.WriteLine("  ai-bench-catcher [--schools 200] [--seed S] [--report path]  相手校の控えに捕手がいない学校の割合（issue #3254）");
        Console.WriteLine("  ai-pitcher-growth [--games 1000] [--schools 60] [--seed S] [--report path]  AI校の投手の成長が球種表に乗っているかと、自校・格下の勝率（issue #2958）");
        Console.WriteLine("  spring-choice   [--years 5] [--careers 20] [--prefs tottori,gunma,osaka] [--start Weak|Middle|Strong] [--spring-fame-factor F] [--seed S] [--report path]  春季大会に毎年出る/毎年辞退するの比較（issue #1820）");
        Console.WriteLine("  skill-acquisition [--schools 100] [--seed S] [--report path]   特殊能力の後天習得・克服・開示の頻度（#1471）");
        Console.WriteLine("  simulate-career [--years N]   [--seed S] [--report path] [--coefficients data/coefficients.yaml] [--events data/events.yaml]");
        Console.WriteLine("  simulate-nation [--years N]   [--seed S] [--report path] [--school-names data/school-names.yaml]");
        Console.WriteLine("                  [--autumn data] [--start-year 2025]   # 秋の大会フロー(秋季→地区→神宮→センバツ)を併走");
        Console.WriteLine("  simulate-manager [--years N]   [--seed S] [--report path] [--coefficients data/coefficients.yaml]");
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
