using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using KokoSim.Balance.Calibration;
using Xunit;

namespace KokoSim.Engine.Tests.Balance;

/// <summary>
/// 帯の係数探し（issue #2069）の探索そのもの。シムの代わりに単調な仮の関数を渡して、
/// 中心に収束する／範囲の外なら「届かない」／続きから探すと同じ結果、を確かめる。
/// </summary>
public sealed class AutoCalibratorTests
{
    private static CalibrationBand Band(string id, string knob, double bandMin, double bandMax, int direction,
        double kMin = 0, double kMax = 1, double step = 0.001, string measure = "sim")
        => new()
        {
            Id = id,
            Measure = measure,
            Metric = id,
            BandMin = bandMin,
            BandMax = bandMax,
            Knob = new CalibrationKnob(knob, kMin, kMax, step),
            Direction = direction,
            ToleranceOfHalfWidth = 0.1,
        };

    /// <summary>仮のシム: 係数の組から指標を計算する。呼ばれた回数を数える（仮の時計にも使う）。</summary>
    private sealed class FakeSim
    {
        private readonly Func<IReadOnlyDictionary<string, double>, Dictionary<string, double>> _f;
        public int Calls;
        public FakeSim(Func<IReadOnlyDictionary<string, double>, Dictionary<string, double>> f) => _f = f;
        public IReadOnlyDictionary<string, double> Evaluate(string measure, IReadOnlyDictionary<string, double> knobs)
        {
            Calls++;
            return _f(knobs);
        }
    }

    private static CalibrationResult Run(IReadOnlyList<CalibrationBand> bands, Dictionary<string, double> initial,
        FakeSim sim, TrialLog? log = null, double? budget = null, bool recenter = false)
        => new AutoCalibrator(bands, initial, sim.Evaluate, log ?? new TrialLog(), () => sim.Calls,
            new CalibrationOptions { BudgetSec = budget, Recenter = recenter, MaxEvalsPerSearch = 12 }).Run();

    [Fact]
    public void Linear_ConvergesToBandCenter()
    {
        // 帯 0.40〜0.60（中心 0.50）・今の値 x=0.05 で 0.23（帯の外）。指標 = 0.2 + 0.6x
        var band = Band("m", "k", 0.40, 0.60, +1);
        var sim = new FakeSim(k => new() { ["m"] = 0.2 + 0.6 * k["k"] });
        var r = Run(new[] { band }, new() { ["k"] = 0.05 }, sim);

        var o = Assert.Single(r.Bands);
        Assert.Equal(BandStatus.Centered, o.Status);
        Assert.InRange(o.MetricAfter!.Value, 0.5 - band.Tolerance, 0.5 + band.Tolerance);
        Assert.InRange(r.Final["k"], 0.48, 0.52);
        Assert.True(r.AllInBand);
        Assert.False(r.TimedOut);
        Assert.True(sim.Calls <= 6, $"直線なら割線法は数回で当たる（{sim.Calls} 回）");
    }

    [Fact]
    public void NonlinearDecreasing_ConvergesWithDownDirection()
    {
        // 上げると下がる・曲がった単調関数。中心 0.30 は x=1/0.3−1≈2.33
        var band = Band("m", "k", 0.25, 0.35, -1, kMin: 0, kMax: 10, step: 0.01);
        var sim = new FakeSim(k => new() { ["m"] = 1.0 / (1.0 + k["k"]) });
        var r = Run(new[] { band }, new() { ["k"] = 9.0 }, sim);

        var o = Assert.Single(r.Bands);
        Assert.Equal(BandStatus.Centered, o.Status);
        Assert.InRange(o.MetricAfter!.Value, 0.30 - band.Tolerance, 0.30 + band.Tolerance);
    }

    [Fact]
    public void ValuesAreRoundedToTheStep()
    {
        var band = Band("m", "k", 0.40, 0.60, +1, step: 0.05);
        var sim = new FakeSim(k => new() { ["m"] = k["k"] });
        var r = Run(new[] { band }, new() { ["k"] = 0.10 }, sim);
        var x = r.Final["k"];
        Assert.Equal(Math.Round(x / 0.05) * 0.05, x, 9);
        Assert.True(band.InBand(r.Bands[0].MetricAfter!.Value));
    }

    [Fact]
    public void OutOfReach_ReportsUnreachableAndKeepsTheOriginalValue()
    {
        // 係数を範囲の端（1.0）まで上げても 0.35 にしかならない＝帯 0.40〜0.60 に届かない
        var band = Band("m", "k", 0.40, 0.60, +1);
        var sim = new FakeSim(k => new() { ["m"] = 0.2 + 0.15 * k["k"] });
        var r = Run(new[] { band }, new() { ["k"] = 0.3 }, sim);

        var o = Assert.Single(r.Bands);
        Assert.Equal(BandStatus.Unreachable, o.Status);
        Assert.Equal(0.3, r.Final["k"]);          // 無理に動かさない
        Assert.True(r.HasUnreachable);
        Assert.Equal(2, sim.Calls);               // 今の値と端の2回だけで見切る
        Assert.Contains("範囲の端", o.Note);
    }

    [Fact]
    public void EdgeInBandButNotCentered_KeepsTheEdgeValueAndIsNotUnreachable()
    {
        // 帯 0.40〜0.60（中心 0.50・許容 ±0.01）。今の値 0.30 で 0.30、範囲の端 1.0 で 0.45＝中心には届かないが帯の中（issue #2996）
        var band = Band("m", "k", 0.40, 0.60, +1);
        var sim = new FakeSim(k => new() { ["m"] = 0.30 + 0.15 * k["k"] });
        var r = Run(new[] { band }, new() { ["k"] = 0.0 }, sim);

        var o = Assert.Single(r.Bands);
        Assert.Equal(BandStatus.InBand, o.Status);
        Assert.Equal(1.0, r.Final["k"]);
        Assert.False(r.HasUnreachable);
    }

    [Fact]
    public void Recenter_BandAlreadyInBandAtTheEdge_IsNotUnreachable()
    {
        // はじめから帯の中（0.45）で、係数は範囲の端。中心へは寄れないが帯の中
        var band = Band("m", "k", 0.40, 0.60, +1);
        var sim = new FakeSim(k => new() { ["m"] = 0.30 + 0.15 * k["k"] });
        var r = Run(new[] { band }, new() { ["k"] = 1.0 }, sim, recenter: true);
        Assert.False(r.HasUnreachable);
        Assert.NotEqual(BandStatus.Unreachable, r.Bands[0].Status);
    }

    [Fact]
    public void WrongDirectionInTheMap_IsReportedAsUnreachableWithAHint()
    {
        // 表は「上げると上がる」だが、実際は上げると下がる
        var band = Band("m", "k", 0.40, 0.60, +1);
        var sim = new FakeSim(k => new() { ["m"] = 0.35 - 0.3 * k["k"] });
        var r = Run(new[] { band }, new() { ["k"] = 0.1 }, sim);
        Assert.Equal(BandStatus.Unreachable, r.Bands[0].Status);
        Assert.Contains("向き", r.Bands[0].Note);
    }

    [Fact]
    public void AlreadyInBand_IsLeftAlone_UnlessRecenter()
    {
        var band = Band("m", "k", 0.40, 0.60, +1);
        var sim = new FakeSim(k => new() { ["m"] = 0.2 + 0.6 * k["k"] });
        var r = Run(new[] { band }, new() { ["k"] = 0.65 }, sim);   // 0.59＝帯の中・中心から遠い
        Assert.Equal(BandStatus.AlreadyInBand, r.Bands[0].Status);
        Assert.Equal(0.65, r.Final["k"]);
        Assert.Equal(1, sim.Calls);

        var sim2 = new FakeSim(k => new() { ["m"] = 0.2 + 0.6 * k["k"] });
        var r2 = Run(new[] { band }, new() { ["k"] = 0.65 }, sim2, recenter: true);
        Assert.Equal(BandStatus.Centered, r2.Bands[0].Status);
        Assert.InRange(r2.Final["k"], 0.48, 0.52);
    }

    [Fact]
    public void CoupledBands_ConvergeByCoordinateSweeps()
    {
        // 2つの帯が互いの係数にも漏れる（打率と本塁打のような関係）。座標ごとに回して両方を中心へ
        var a = Band("a", "x", 0.45, 0.55, +1);
        var b = Band("b", "y", 0.25, 0.35, +1);
        var sim = new FakeSim(k => new() { ["a"] = k["x"] + 0.3 * k["y"], ["b"] = k["y"] + 0.3 * k["x"] });
        var r = Run(new[] { a, b }, new() { ["x"] = 0.9, ["y"] = 0.9 }, sim);

        Assert.All(r.Bands, o => Assert.True(o.Band.InBand(o.MetricAfter!.Value), $"{o.Band.Id} {o.MetricAfter}"));
        Assert.True(r.AllInBand);
        Assert.True(r.Sweeps >= 2);
    }

    [Fact]
    public void Resume_AfterTimeout_GivesTheSameResultAsAnUninterruptedRun()
    {
        CalibrationBand[] Bands() => new[]
        {
            Band("a", "x", 0.45, 0.55, +1),
            Band("b", "y", 0.25, 0.35, -1, kMin: 0, kMax: 5, step: 0.01),
        };
        Dictionary<string, double> F(IReadOnlyDictionary<string, double> k)
            => new() { ["a"] = Math.Sqrt(k["x"]) + 0.1 * k["y"], ["b"] = 1.0 / (1.0 + k["y"]) + 0.05 * k["x"] };
        var start = new Dictionary<string, double> { ["x"] = 0.05, ["y"] = 0.2 };

        // 通しで回す
        var full = Run(Bands(), new(start), new FakeSim(F));
        Assert.False(full.TimedOut);
        Assert.True(full.AllInBand);

        // 持ち時間 3（＝仮の時計はシムを呼んだ回数）で切る → 時間切れ
        var log = new TrialLog();
        var first = Run(Bands(), new(start), new FakeSim(F), log, budget: 3);
        Assert.True(first.TimedOut);
        Assert.Equal(3, first.NewTrials);
        Assert.Contains(first.Bands, o => o.Status == BandStatus.TimedOut || o.MetricAfter is null);

        // 同じ記録で続きから（さらに途中で1回切ってから）
        var second = Run(Bands(), new(start), new FakeSim(F), log, budget: 2);
        Assert.True(second.TimedOut);
        Assert.Equal(2, second.NewTrials);
        Assert.True(second.ReplayedTrials >= 3, $"前の記録の3件を読み直す（{second.ReplayedTrials}）");
        var sim3 = new FakeSim(F);
        var third = Run(Bands(), new(start), sim3, log);

        Assert.False(third.TimedOut);
        Assert.Equal(full.Final, third.Final);
        Assert.Equal(full.Bands.Select(o => o.Status), third.Bands.Select(o => o.Status));
        Assert.Equal(full.Bands.Select(o => o.MetricAfter), third.Bands.Select(o => o.MetricAfter));
        // 回したシムの合計は通しと同じ（記録にある組は回し直さない）
        Assert.Equal(full.NewTrials, first.NewTrials + second.NewTrials + third.NewTrials);
    }

    [Fact]
    public void Timeout_KeepsTheBestValueSeenSoFar()
    {
        var band = Band("m", "k", 0.40, 0.60, +1);
        var sim = new FakeSim(k => new() { ["m"] = Math.Pow(k["k"], 3) });   // 割線法が遅い曲線
        var r = Run(new[] { band }, new() { ["k"] = 0.1 }, sim, budget: 3);
        Assert.True(r.TimedOut);
        // 今の値（0.001）・端（1.0）・割線の1点の中で中心 0.5 に一番近い値が残る
        var m = Math.Pow(r.Final["k"], 3);
        Assert.True(Math.Abs(m - 0.5) < Math.Abs(0.001 - 0.5));
    }

    [Fact]
    public void SameKnobOnTwoBands_IsRejected()
    {
        var sim = new FakeSim(k => new() { ["a"] = 0, ["b"] = 0 });
        Assert.Throws<ArgumentException>(() => new AutoCalibrator(
            new[] { Band("a", "x", 0, 1, 1), Band("b", "x", 0, 1, 1) },
            new Dictionary<string, double> { ["x"] = 0.5 }, sim.Evaluate, new TrialLog(), () => 0, new CalibrationOptions()));
    }
}

/// <summary>YAML の数値1つをパスで読み書きする道具（コメントと並びを残す）。</summary>
public sealed class YamlScalarPatcherTests
{
    private const string Yaml =
        "version: 1\n"
        + "pitching:\n"
        + "  control_to_sigma:\n"
        + "    intercept_cm: 30.0   # 切片 # 2つ目の#\n"
        + "    slope_cm_per_point: 0.22\n"
        + "  pitch_axis:\n"
        + "    - type: fastball\n"
        + "      tilt_deg: 0.0\n"
        + "  tilt_deg: 5.0\n"
        + "batting:\n"
        + "  # コメント行\n"
        + "  quality_mean: 0.660            # 品質\n"
        + "  whiff_intercept: -2.52\n";

    [Fact]
    public void ReadsNestedLeaves_AndSkipsSequences()
    {
        Assert.Equal(30.0, YamlScalarPatcher.Read(Yaml, "pitching.control_to_sigma.intercept_cm"));
        Assert.Equal(-2.52, YamlScalarPatcher.Read(Yaml, "batting.whiff_intercept"));
        Assert.Equal(5.0, YamlScalarPatcher.Read(Yaml, "pitching.tilt_deg"));   // シーケンスの中の tilt_deg と取り違えない
    }

    [Fact]
    public void Write_ChangesOnlyTheValue()
    {
        var y = YamlScalarPatcher.Write(Yaml, "batting.quality_mean", "0.671");
        Assert.Contains("  quality_mean: 0.671            # 品質\n", y);
        Assert.Equal(Yaml.Replace("0.660", "0.671"), y);
        var y2 = YamlScalarPatcher.Write(Yaml, "pitching.control_to_sigma.intercept_cm", "31.5");
        Assert.Contains("    intercept_cm: 31.5   # 切片 # 2つ目の#\n", y2);
        Assert.Equal(12, YamlScalarPatcher.LineNumber(Yaml, "batting.quality_mean"));
    }

    [Fact]
    public void MissingPath_Throws()
    {
        Assert.ThrowsAny<ArgumentException>(() => YamlScalarPatcher.Read(Yaml, "batting.nope"));
        Assert.ThrowsAny<ArgumentException>(() => YamlScalarPatcher.Read(Yaml, "pitching.control_to_sigma"));
    }
}

/// <summary>リポジトリの対応表（data/calibration-map.yaml）が使える状態であること。</summary>
public sealed class CalibrationMapTests
{
    [Fact]
    public void RepositoryMap_CoversTheFirstFiveBands_AndEveryKnobIsWritable()
    {
        var map = File.ReadAllText(TestData.Find("calibration-map.yaml"));
        var targets = File.ReadAllText(TestData.Find("balance-targets.yaml"));
        var coeffs = File.ReadAllText(TestData.Find("coefficients.yaml"));
        var bands = CalibrationMap.Parse(map, targets);

        // xUnit の Assert.Superset(expected, actual) は「actual が expected を全部含む」＝期待の5本が先（issue #3069）
        Assert.Superset(new HashSet<string>
        {
            "atbat_10k.batting_average", "atbat_10k.strikeout_rate", "atbat_10k.walk_rate",
            "atbat_10k.home_run_rate", "games_10k.runs_per_team",
        }, new HashSet<string>(bands.Select(b => b.Id)));

        var engineRoot = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(
            TestData.Find("coefficients.yaml")))!, "engine", "KokoSim.Engine");
        foreach (var b in bands)
        {
            // 今の値が表の範囲の中・刻みに乗っている
            var x = YamlScalarPatcher.Read(coeffs, b.Knob.Path);
            Assert.InRange(x, b.Knob.Min, b.Knob.Max);
            Assert.Equal(x, b.Knob.Round(x), 9);
            // --apply が C# 既定の行をちょうど1つ見つけ、その値が YAML と同じ
            var found = CSharpDefaultLocator.Find(coeffs, b.Knob.Path, engineRoot);
            Assert.True(found.Found is not null, $"{b.Knob.Path}: {found.Problem}");
            Assert.Equal(x, double.Parse(found.Found!.Literal.TrimEnd('d', 'D', 'f', 'F'), CultureInfo.InvariantCulture), 9);
        }
    }

    [Fact]
    public void Map_RejectsUnknownMetricAndBadDirection()
    {
        const string targets = "atbat_10k:\n  batting_average: { min: 0.2, max: 0.3 }\n";
        const string ok = "version: 1\nbands:\n  - target: atbat_10k.batting_average\n    measure: atbat\n    coefficient: batting.quality_mean\n    min: 0.6\n    max: 0.7\n    step: 0.001\n    direction: up\n";
        var b = Assert.Single(CalibrationMap.Parse(ok, targets));
        Assert.Equal(0.25, b.Center, 9);
        Assert.Throws<InvalidDataException>(() => CalibrationMap.Parse(ok.Replace("direction: up", "direction: sideways"), targets));
        Assert.Throws<InvalidDataException>(() => CalibrationMap.Parse(ok.Replace("measure: atbat", "measure: games"), targets));
        Assert.Throws<InvalidDataException>(() => CalibrationMap.Parse(ok.Replace("batting_average", "nope"), targets));
    }

    [Fact]
    public void Rewrite_ReplacesOnlyTheLiteral()
    {
        var dir = Directory.CreateTempSubdirectory("kokosim-autocal-").FullName;
        try
        {
            var file = Path.Combine(dir, "X.cs");
            File.WriteAllText(file, "public sealed record XCoefficients\n{\n    public double QualityMean { get; init; } = 0.660; // 品質\n    public float F { get; init; } = 1.5f;\n}\n");
            CSharpDefaultLocator.Rewrite(new CSharpDefaultLocator.Location(file, 3, "XCoefficients", "QualityMean", "0.660"), "0.671");
            CSharpDefaultLocator.Rewrite(new CSharpDefaultLocator.Location(file, 4, "XCoefficients", "F", "1.5f"), "2");
            var text = File.ReadAllText(file);
            Assert.Contains("public double QualityMean { get; init; } = 0.671; // 品質", text);
            Assert.Contains("public float F { get; init; } = 2f;", text);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
