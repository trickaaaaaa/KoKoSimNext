using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using KokoSim.Engine.Nation.Roster;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Saves.Json;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Saves;

/// <summary>
/// セーブサイズの実測（issue #507 の論点2 / #483 への書き戻し材料）。全4000校を materialize した最悪ケースの
/// JSON＋gzip 後サイズを測る。Heavy（数十秒〜）＝日常ループでは回さない。結果は out/overnight/ へも残す。
/// </summary>
[Trait("Category", "Heavy")]
public sealed class SaveSizeTests
{
    private readonly ITestOutputHelper _out;
    public SaveSizeTests(ITestOutputHelper output) => _out = output;

    private static int GzipLength(string text)
    {
        var raw = Encoding.UTF8.GetBytes(text);
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Optimal, leaveOpen: true))
            gz.Write(raw, 0, raw.Length);
        return (int)ms.Length;
    }

    [Fact]
    public void FullNation_Materialized_GzipSize_IsMeasuredAndBounded()
    {
        var nation = SaveTestFixtures.BuildNation();
        var deps = new AiRosterDeps();
        var rosters = new NationRosters(deps);

        var sw = Stopwatch.StartNew();
        rosters.BootstrapAll(nation.Schools, yearIndex: 3);   // 全校を3学年ブートストラップ（最悪ケース）
        var bootstrapMs = sw.ElapsedMilliseconds;

        var state = SaveTestFixtures.BuildRichState();
        state.NationRosters = new System.Collections.Generic.List<AiSchoolRoster>(rosters.Snapshot());

        sw.Restart();
        var json = SaveCodec.Serialize(state);
        var serializeMs = sw.ElapsedMilliseconds;

        var rawBytes = Encoding.UTF8.GetByteCount(json);
        var gzBytes = GzipLength(json);

        var schoolCount = 0;
        var playerCount = 0;
        foreach (var r in rosters.Snapshot()) { schoolCount++; playerCount += r.Players.Count; }

        // 往復（デシリアライズ）も最悪ケースで通ることを確認。
        Assert.True(SaveCodec.TryDeserialize(json, out _, out var err), err);

        var report = new StringBuilder();
        report.AppendLine("# セーブサイズ実測（issue #507・全国 materialize 最悪ケース）");
        report.AppendLine($"- 学校数: {schoolCount}");
        report.AppendLine($"- 全国AI選手数: {playerCount}（平均 {(double)playerCount / schoolCount:F1} 人/校）");
        report.AppendLine($"- JSON 生サイズ: {rawBytes:N0} バイト（{rawBytes / 1024.0 / 1024.0:F2} MiB）");
        report.AppendLine($"- gzip 後サイズ: {gzBytes:N0} バイト（{gzBytes / 1024.0 / 1024.0:F2} MiB）");
        report.AppendLine($"- 圧縮率: {(double)gzBytes / rawBytes:P1}");
        report.AppendLine($"- gzip 後の1校あたり: {(double)gzBytes / schoolCount:F0} バイト");
        report.AppendLine($"- 参考時間: bootstrap {bootstrapMs} ms / serialize {serializeMs} ms");
        var text = report.ToString();
        _out.WriteLine(text);

        try
        {
            var dir = Path.Combine(FindRepoRoot(), "out", "overnight");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "save-size-measurement.txt"), text);
        }
        catch (Exception e) { _out.WriteLine($"(レポート書き出しに失敗: {e.Message})"); }

        // 緩い上限（回帰の網。実測はレポート参照）。50 MiB を超えたら差分保存等の再検討シグナル。
        Assert.True(gzBytes < 50 * 1024 * 1024, $"gzip 後 {gzBytes} バイトが想定上限を超過");
    }

    /// <summary>
    /// issue #1992（案1＋案3）: AiPlayer 1人ぶんの JSON を新旧で比べ、縮んだバイト数を実測する。
    /// 全国規模の前後比較（FullNation_Materialized_GzipSize_IsMeasuredAndBounded の実測人数）に、
    /// ここで出す「1人あたりの削減バイト数」を掛けて見積もる（PR に貼る）。
    /// </summary>
    [Fact]
    public void AiPlayerSnapshot_CompactVsLegacy_PerPlayerByteDelta_IsMeasuredAndReported()
    {
        var nation = SaveTestFixtures.BuildNation();
        var deps = new AiRosterDeps();
        var rosters = new NationRosters(deps);
        var sample = SaveTestFixtures.SampleSchools(nation, 20);
        rosters.BootstrapAll(sample, yearIndex: 3);

        var oldBytes = 0;
        var newBytes = 0;
        var n = 0;
        foreach (var r in rosters.Snapshot())
        foreach (var p in r.Players)
        {
            oldBytes += Encoding.UTF8.GetByteCount(SaveTestFixtures.LegacyAiPlayerToJson(p).ToString());
            newBytes += Encoding.UTF8.GetByteCount(AiRosterSaves.AiPlayerToJson(p).ToString());
            n++;
        }

        var report = new StringBuilder();
        report.AppendLine("# AiPlayer 1人ぶんの JSON サイズ（旧形式 vs 新形式・issue #1992）");
        report.AppendLine($"- サンプル人数: {n}");
        report.AppendLine($"- 旧形式（キー付きオブジェクト）合計: {oldBytes:N0} バイト（{(double)oldBytes / n:F1} バイト/人）");
        report.AppendLine($"- 新形式（位置固定配列・案1で3項目省略）合計: {newBytes:N0} バイト（{(double)newBytes / n:F1} バイト/人）");
        report.AppendLine($"- 削減: {(double)(oldBytes - newBytes) / oldBytes:P1}（{(oldBytes - newBytes) / n:F1} バイト/人）");
        var text = report.ToString();
        _out.WriteLine(text);
        TryWriteReport("save-size-per-player-delta.txt", text);

        // 新形式が旧形式より確実に小さいことを固定する（回帰の網）。
        Assert.True(newBytes < oldBytes, "新形式が旧形式より大きくなっている（圧縮退行）");
    }

    /// <summary>
    /// issue #1992 完了条件①: 年数ごとの nationRosters の大きさ・読込時間の伸び方を測る。
    /// 全4000校ではなく一部の学校を複数年 AdvanceOneYear で進め、学校あたりの傾向を見る
    /// （全国スケールは FullNation_Materialized_GzipSize_IsMeasuredAndBounded が担う＝年度3の最悪ケース）。
    /// </summary>
    [Fact]
    public void NationRoster_GrowthByYear_SizeAndLoadTime_IsMeasuredAndReported()
    {
        var nation = SaveTestFixtures.BuildNation();
        var deps = new AiRosterDeps();
        var rosters = new NationRosters(deps);
        var sample = SaveTestFixtures.SampleSchools(nation, 60);
        rosters.BootstrapAll(sample, yearIndex: 1);

        var checkpoints = new[] { 1, 4, 7, 10, 13 };
        var report = new StringBuilder();
        report.AppendLine("# nationRosters の年数ごとの大きさ・読込時間（issue #1992・サンプル校ベース）");
        report.AppendLine($"- サンプル校数: {sample.Count}（本番は全国 約2102校）");
        report.AppendLine();
        report.AppendLine("| 年度 | 選手数 | JSON生 | gzip後 | 1人あたり(gzip前) | 復元時間 |");
        report.AppendLine("|---|---|---|---|---|---|");

        var advancedThrough = 1;
        double firstPerPlayer = 0, lastPerPlayer = 0;
        foreach (var year in checkpoints)
        {
            while (advancedThrough < year)
            {
                advancedThrough++;
                rosters.AdvanceYearAll(sample, advancedThrough);
            }

            var arr = AiRosterSaves.NationRostersToJson(rosters);
            var json = arr.ToString();
            var rawBytes = Encoding.UTF8.GetByteCount(json);
            var gzBytes = GzipLength(json);
            var playerCount = 0;
            foreach (var r in rosters.Snapshot()) playerCount += r.Players.Count;

            var sw = Stopwatch.StartNew();
            AiRosterSaves.RestoreInto(new NationRosters(deps), arr);
            var loadMs = sw.ElapsedMilliseconds;

            lastPerPlayer = (double)rawBytes / playerCount;
            if (year == checkpoints[0]) firstPerPlayer = lastPerPlayer;
            report.AppendLine($"| {year} | {playerCount} | {rawBytes:N0} B | {gzBytes:N0} B | " +
                $"{(double)rawBytes / playerCount:F0} B | {loadMs} ms |");
        }

        var text = report.ToString();
        _out.WriteLine(text);
        TryWriteReport("save-size-by-year.txt", text);

        // 実測: 1人あたり 1年目582B → 13年目585B（ほぼ増えない）。年を重ねて1人あたりが膨らむ退行を見張る。
        Assert.True(lastPerPlayer <= firstPerPlayer * 1.15,
            $"13年目の1人あたりが1年目の1.15倍を超えた: {firstPerPlayer:F0}B → {lastPerPlayer:F0}B");
    }

    private static void TryWriteReport(string fileName, string text)
    {
        try
        {
            var dir = Path.Combine(FindRepoRoot(), "out", "overnight");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, fileName), text);
        }
        catch (Exception)
        {
            // 書き出し失敗はテスト結果に影響させない（レポートは副次的な出力）。
        }
    }

    /// <summary>自校の試合の記録（設計書24・issue #1912）の1年ぶん（50試合）の大きさ。30年ぶんの保存・読み込みの時間も出す。</summary>
    [Fact]
    public void AnalyticsRecords_OneYear_IsMeasuredAndBounded()
    {
        const int games = 50;
        var store = AnalyticsSavesTests.Store(games, eventful: false);
        var empty = SaveCodec.Serialize(new SaveState());
        var json = SaveCodec.Serialize(new SaveState { Analytics = store });
        var raw = Encoding.UTF8.GetByteCount(json) - Encoding.UTF8.GetByteCount(empty);
        var gz = GzipLength(json) - GzipLength(empty);
        _out.WriteLine($"1年ぶん（{games}試合）: gzip 前 {raw:N0} バイト（1試合 {raw / games:N0}）／gzip 後 {gz:N0} バイト（1試合 {gz / games:N0}）");

        var thirty = new SaveState();
        for (var y = 0; y < 30; y++) foreach (var g in store.Games) thirty.Analytics.Add(g);
        SaveCodec.TryDeserialize(json, out _, out _);   // 温め
        var sw = Stopwatch.StartNew();
        var big = SaveCodec.Serialize(thirty);
        var save = sw.ElapsedMilliseconds;
        sw.Restart();
        Assert.True(SaveCodec.TryDeserialize(big, out var back, out var err), err);
        var load = sw.ElapsedMilliseconds;
        Assert.Equal(games * 30, back.Analytics.Games.Count);
        var before = GC.GetTotalMemory(true);
        SaveCodec.TryDeserialize(big, out var held, out _);
        var memory = GC.GetTotalMemory(true) - before;
        GC.KeepAlive(held); GC.KeepAlive(back); GC.KeepAlive(thirty);
        _out.WriteLine($"30年ぶん: gzip 前 {big.Length:N0} 文字／書き出し {save} ms／読み込み {load} ms／読み込んだ記録のメモリ {memory / 1048576.0:F0} MiB");

        // 設計書24 §10.3 の試算（gzip 前 約0.89MB・gzip 後 約0.26MB）の1.5倍を超えたら保存の形を見直す。
        Assert.InRange(raw, 1, 1_340_000);
        Assert.InRange(gz, 1, 390_000);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "global.json"))) dir = dir.Parent;
        return dir?.FullName ?? Directory.GetCurrentDirectory();
    }
}
