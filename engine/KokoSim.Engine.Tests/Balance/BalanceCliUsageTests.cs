using System;
using System.Collections.Generic;
using System.IO;
using KokoSim.Balance;
using KokoSim.Engine.Analytics.Metrics;
using Xunit;

namespace KokoSim.Engine.Tests.Balance;

/// <summary>Balance CLI の軽い不具合3件（issue #3017）。測定は回さず、手で組んだ値と引数だけ見る。</summary>
public sealed class BalanceCliUsageTests
{
    private const string Key = "K";

    private static AbilitySweep.Cell Cell(double value, double? se)
        => new("x", "x", value, 100, new AbilitySweep.Totals(), new AbilitySweep.Totals(), 0, 0,
            new AbilityMetricMatrix.MetricSet(
                new Dictionary<string, MetricValue> { [Key] = new(Key, value, null, 1000, MetricState.Normal) },
                se is { } s ? new Dictionary<string, double> { [Key] = s } : new Dictionary<string, double>()));

    // ---- 項目1: 段の並びの逆転は 3σ・揺れの無い段は比べない ----

    [Fact]
    public void CountReversals_IgnoresBetween2And3Sigma_AndCountsBeyond3Sigma()
    {
        // 両段の揺れ 0.005 → 合わせて約 0.00707。2σ≒0.0141・3σ≒0.0212
        var between = new[] { Cell(0.10, 0.005), Cell(0.20, 0.005), Cell(0.183, 0.005) };   // 逆向き 0.017（2σ超・3σ未満）
        var beyond = new[] { Cell(0.10, 0.005), Cell(0.20, 0.005), Cell(0.17, 0.005) };     // 逆向き 0.030（3σ超）
        Assert.Equal(0, AbilityMetricMatrix.CountReversals(between, Key, +1));
        Assert.Equal(1, AbilityMetricMatrix.CountReversals(beyond, Key, +1));
        // 向きが負の指標は上がったときが逆転
        Assert.Equal(1, AbilityMetricMatrix.CountReversals(new[] { Cell(0.30, 0.005), Cell(0.20, 0.005), Cell(0.23, 0.005) }, Key, -1));
    }

    [Fact]
    public void CountReversals_SkipsStepsWithoutStdErr()
    {
        var ladder = new[] { Cell(0.10, 0.005), Cell(0.20, null), Cell(0.05, 0.005) };
        Assert.Equal(0, AbilityMetricMatrix.CountReversals(ladder, Key, +1));
    }

    // ---- 項目2: 引数の間違いだけが1行のエラー ----

    private static int RunQuiet(params string[] args)
    {
        var err = Console.Error;
        Console.SetError(new StringWriter());
        try { return CommandLine.Run(args); }
        finally { Console.SetError(err); }
    }

    [Fact]
    public void Cli_MissingCoefficientsFile_NumericGarbage_AndBadPlan_ReturnExitCode1()
    {
        Assert.Equal(1, RunQuiet("simulate", "--coefficients", "no/such/file.yaml"));
        Assert.Equal(1, RunQuiet("simulate", "--at-bats", "abc"));
        Assert.Equal(1, RunQuiet("growth-shape", "--plan", "B:Batting"));
    }

    [Fact]
    public void Cli_ArgumentMistakesOutsideProgramCs_ReturnExitCode1()
    {
        // Program.cs の外（trace・monkey・simulate-manager）の引数チェックも、素の例外でなく1行のエラーになる
        Assert.Equal(1, RunQuiet("trace", "--only", "foo"));
        Assert.Equal(1, RunQuiet("trace", "--ability", "contact"));
        Assert.Equal(1, RunQuiet("monkey", "--seed", "abc"));
        Assert.Equal(1, RunQuiet("monkey", "--foo"));
        Assert.Equal(1, RunQuiet("monkey", "--kinds", "xx"));
        Assert.Equal(1, RunQuiet("simulate-manager", "--start", "xx"));
    }

    [Fact]
    public void UsageException_IsDistinctFromEngineFailures()
    {
        // 測定の中で出た範囲外アクセスは UsageException ではない＝「引数エラー」の1行にならずスタックトレースで出る
        Assert.False(new ArgumentOutOfRangeException("i") is UsageException);
        Assert.True(new UsageException("x") is ArgumentException);
    }

    // ---- 項目3: 期待なしのレポートには「照合なし」 ----

    [Fact]
    public void SweepReport_WithoutTargets_SaysNoExpectationCheck()
    {
        var c = Cell(0.1, 0.005);
        var r = new AbilitySweep.Result(100, 1, c, Array.Empty<(AbilitySweep.Condition, AbilitySweep.Cell, AbilitySweep.Cell)>(),
            Array.Empty<AbilitySweep.Cell>(), Array.Empty<AbilitySweep.Cell>());
        Assert.Contains("期待との照合なし", AbilitySweep.Report(r, null));
    }

    // ---- issue #3093: 使い方に Dispatch の全コマンドが載る ----

    [Fact]
    public void Usage_ListsEveryDispatchedCommand()
    {
        var old = Console.Out;
        var w = new StringWriter();
        Console.SetOut(w);
        try { Assert.Equal(0, CommandLine.Run(Array.Empty<string>())); }
        finally { Console.SetOut(old); }
        var usage = w.ToString();
        Assert.True(CommandLine.Commands.Count >= 30);
        foreach (var name in CommandLine.Commands.Keys)
            Assert.True(
                System.Text.RegularExpressions.Regex.IsMatch(usage, @"^\s+" + System.Text.RegularExpressions.Regex.Escape(name) + @"(\s|$)", System.Text.RegularExpressions.RegexOptions.Multiline),
                $"使い方に載っていない: {name}");
    }

    // ---- issue #3093: calibrate の「平均50」は既定の Player（表示43＝物理50） ----

    [Fact]
    public void Calibrate_Average50Row_MatchesDefaultPlayer()
    {
        var report = KokoSim.Balance.Step4Calibration.Report(42, null);
        var baserun = new KokoSim.Engine.Match.Game.BaserunningCoefficients();
        var fielding = new KokoSim.Engine.Match.Fielding.FieldingCoefficients();
        var b = new KokoSim.Engine.Players.Player().ToBatter(baserun.AbilityEffect);
        var right = new KokoSim.Engine.Match.Field.FieldGeometry().BaseDistanceM / b.SpeedToFirstMps() + fielding.RunnerReactionSeconds;
        var row = Array.Find(report.Split('\n'), l => l.StartsWith("| 平均50 |"));
        Assert.NotNull(row);
        Assert.Contains($"| {right:F2} |", row);
    }
}
