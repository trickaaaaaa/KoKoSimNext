using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KokoSim.Balance;
using KokoSim.Balance.Calibration;
using KokoSim.Balance.Debugging;
using KokoSim.Config;
using Xunit;

namespace KokoSim.Engine.Tests.Balance;

/// <summary>Balance CLI の軽い指摘のまとめ（issue #3092）の再現テスト。手元の測定だけの問題で、試合の結果は変えない。</summary>
[Collection("BalanceCliConsole")]
public sealed class BalanceCliLightFixesPart3Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kokosim-3092-" + Guid.NewGuid().ToString("N"));

    public BalanceCliLightFixesPart3Tests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    // 1. レポートの帯は yaml から作る
    [Fact]
    public void AtBatReport_BandsComeFromTargets()
    {
        var stats = AtBatSimulation.Run(300, 42UL, null);
        var targets = BalanceTargetsLoader.LoadFromFile(TestData.Find("balance-targets.yaml"));
        var text = AtBatSimulation.Report(stats, 42UL, targets);
        Assert.Contains($"| {BandText.Pct(targets.HomeRunRate)} |", text);
        Assert.DoesNotContain("2.0–4.0%", text);
        var changed = targets with { HomeRunRate = new Band(0.031, 0.047) };
        Assert.Contains("3.1–4.7%", AtBatSimulation.Report(stats, 42UL, changed));
    }

    [Fact]
    public void GameReport_BandsComeFromTargets()
    {
        var stats = GameSimulation.Run(4, 42UL);
        var targets = BalanceTargetsLoader.LoadGameFromFile(TestData.Find("balance-targets.yaml"));
        var text = GameSimulation.Report(stats, 42UL, targets);
        Assert.Contains(BandText.Num(targets.DoublePlayPerGame, "0.00"), text);
        Assert.DoesNotContain("0.70–2.20", text);
        var changed = targets with { DoublePlayPerGame = new Band(0.31, 0.47) };
        Assert.Contains("0.31–0.47", GameSimulation.Report(stats, 42UL, changed));
    }

    // 3. trace に係数ファイルを渡しても天候は入らない
    [Fact]
    public void Trace_WithDefaultCoefficientsFile_MatchesTraceWithout()
    {
        var a = Path.Combine(_dir, "a.jsonl");
        var b = Path.Combine(_dir, "b.jsonl");
        TraceCommand.Run(new TraceCommand.Options { Games = 1, Seed = 42UL, OutPath = a });
        TraceCommand.Run(new TraceCommand.Options { Games = 1, Seed = 42UL, OutPath = b, CoefficientsPath = TestData.Find("coefficients.yaml") });
        Assert.True(TraceDiff.Compare(a, b).Identical);
    }

    // 4. 別シードの試合・新入生が重ならない
    [Fact]
    public void ReliefFrequency_AndRoleCalibration_SeedsDoNotOverlap()
    {
        var first42 = Enumerable.Range(0, 20).Select(g => ReliefFrequency.GameRandom(42UL, 0, g).NextUInt64()).ToHashSet();
        var first43 = Enumerable.Range(0, 20).Select(g => ReliefFrequency.GameRandom(43UL, 0, g).NextUInt64()).ToHashSet();
        Assert.Empty(first42.Intersect(first43));
        var c42 = Enumerable.Range(0, 20).Select(i => PitcherRoleCalibration.CohortRandom(42UL, i).NextUInt64()).ToHashSet();
        var c43 = Enumerable.Range(0, 20).Select(i => PitcherRoleCalibration.CohortRandom(43UL, i).NextUInt64()).ToHashSet();
        Assert.Empty(c42.Intersect(c43));
    }

    // 5. 写しの係数ファイルでの --apply は何も書かずに断る
    [Fact]
    public void AutoCalibrate_ApplyWithCopiedCoefficients_IsRejectedWithoutWriting()
    {
        var copy = Path.Combine(_dir, "try.yaml");
        File.Copy(TestData.Find("coefficients.yaml"), copy);
        var before = File.ReadAllText(copy);
        Assert.Throws<UsageException>(() => AutoCalibrateCommand.Run(new AutoCalibrateCommand.Options
        {
            CoefficientsPath = copy,
            Apply = true,
            TrialsPath = Path.Combine(_dir, "t.json"),
            ReportPath = Path.Combine(_dir, "r.md"),
        }));
        Assert.Equal(before, File.ReadAllText(copy));
    }

    // 6. --cache は係数ファイルの中身が変わると測り直す・見出しにパスが出る
    [Fact]
    public void DefenseSensitivity_CacheKey_FollowsCoefficientsContent()
    {
        var coef = Path.Combine(_dir, "c.yaml");
        File.Copy(TestData.Find("coefficients.yaml"), coef);
        var cache = Path.Combine(_dir, "ds.tsv");
        var (md, _) = DefenseSensitivitySimulation.Run(2, 3092UL, coef, cache);
        Assert.Contains(coef, md!);
        var lines = File.ReadAllLines(cache).Length;
        DefenseSensitivitySimulation.Run(2, 3092UL, coef, cache);
        Assert.Equal(lines, File.ReadAllLines(cache).Length);   // 同じ中身＝キャッシュから
        File.AppendAllText(coef, "\n# 中身を変えた\n");
        DefenseSensitivitySimulation.Run(2, 3092UL, coef, cache);
        Assert.Equal(lines * 2, File.ReadAllLines(cache).Length);   // 中身が変われば測り直す
    }

    // 7. 知らない --only
    [Fact]
    public void UnknownOnlyIds_AreRejected_InThreeEntries()
    {
        var targets = BalanceTargetsLoader.LoadAbilitySensitivityFromFile(TestData.Find("balance-targets.yaml"));
        var only = new HashSet<string> { "contct" };
        Assert.Throws<UsageException>(() => AbilityPairSweep.Run(targets.Pairs, 2, 1UL, null, only));
        Assert.Throws<UsageException>(() => AbilityExtremes.Run(2, 1UL, null, only));
        Assert.Throws<UsageException>(() => HomeRunMeasurement.Run(new HomeRunMeasurement.Options { Games = 2, Only = only }));
    }

    [Fact]
    public void Extremes_OnlyAll_MeasuresOnlyTheAllCase()
    {
        var r = AbilityExtremes.Run(2, 1UL, null, new HashSet<string> { AbilityExtremes.AllId });
        Assert.NotEmpty(r.Rows);
        Assert.All(r.Rows, row => Assert.Equal(AbilityExtremes.AllId, row.Id));
    }

    // 8. 最速の梯子の6点は全部同じ試合数
    [Fact]
    public void VelocityLadder_AllPointsUseTheSameGames_EvenWithSmallerAbilityGames()
    {
        var only = new HashSet<string> { "pitcher_velocity" };
        var (sens, _) = AbilitySweep.RunShared(4, 2, 7UL, only, only, includeSeries: true,
            gamesByAbility: new Dictionary<string, int> { ["pitcher_velocity"] = 2 });
        Assert.Equal(AbilitySweep.VelocityLadderKmh.Length, sens.VelocityLadder.Count);
        Assert.All(sens.VelocityLadder, cell => Assert.Equal(4, cell.Games));
    }

    // 10. 投球の行が無いトレースどうしは一致と言わない
    [Fact]
    public void TraceDiff_WithoutPitchLines_Fails()
    {
        var a = Path.Combine(_dir, "a.jsonl");
        var b = Path.Combine(_dir, "b.jsonl");
        File.WriteAllText(a, "{\"t\":\"game\"}\n{\"t\":\"end\"}\n");
        File.WriteAllText(b, "{\"t\":\"game\"}\n{\"t\":\"end\"}\n");
        Assert.Throws<UsageException>(() => TraceDiff.Compare(a, b));
    }

    // 9. 対応表に無い指標（長打率）だけが外れるときは、書き込まず終了コード3
    [Fact]
    public void AutoCalibrate_ExtraBandOutOfRange_IsNotWrittenAndExits3()
    {
        // 全部の帯を十分広げ、長打率だけ届かない帯にする
        var lines = File.ReadAllLines(TestData.Find("balance-targets.yaml")).ToList();
        var targets = Path.Combine(_dir, "targets.yaml");
        var text = string.Join("\n", lines.Select(l =>
        {
            var t = l.TrimStart();
            if (t.StartsWith("slugging:", StringComparison.Ordinal)) return "  slugging: { min: 0.90, max: 0.95 }";
            // 探す帯（三振率）は200打席の小さな標本でも必ず帯の中＝長打率の帯だけで止まる（issue #3255 で 13.5% に下がり先に止まった）
            if (t.StartsWith("strikeout_rate:", StringComparison.Ordinal)) return l[..(l.Length - t.Length)] + "strikeout_rate: { min: 0.05, max: 0.40 }";
            return l;
        }));
        File.WriteAllText(targets, text);
        var coef = TestData.Find("coefficients.yaml");
        var before = File.ReadAllText(coef);
        var code = AutoCalibrateCommand.Run(new AutoCalibrateCommand.Options
        {
            TargetsPath = targets,
            AtBats = 200, Games = 4, VerifyAtBats = 200, VerifyGames = 4,
            Only = new HashSet<string> { "atbat_10k.strikeout_rate" },
            TrialsPath = Path.Combine(_dir, "t.json"),
            ReportPath = Path.Combine(_dir, "r.md"),
        });
        Assert.Equal(3, code);
        Assert.Equal(before, File.ReadAllText(coef));
        var report = File.ReadAllText(Path.Combine(_dir, "r.md"));
        Assert.Contains("長打率", report);
    }
}
