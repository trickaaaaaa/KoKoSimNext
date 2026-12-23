using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using KokoSim.Engine.Match.Tactics;
using Xunit;
using Xunit.Abstractions;
using Freq = KokoSim.Engine.Tests.Match.Tactics.AiSubstitutionFrequencyTests.Freq;

namespace KokoSim.Engine.Tests.Match.Tactics;

/// <summary>
/// 校風「全員野球」の代打・代走・継投が、種類ごとに型なしの約1.5倍になっていること（issue #2478・オーナー決定 2026-12-23）。
/// <see cref="AiSubstitutionFrequencyTests"/> と同じ測り方・同じ試合（同じ種・400試合×両軍）で、校風だけを替えて比べる。
/// </summary>
[Trait("Category", "Heavy")]
public sealed class TotalBaseballFrequencyTests
{
    private readonly ITestOutputHelper _out;

    public TotalBaseballFrequencyTests(ITestOutputHelper output) => _out = output;

    // 実測の倍率は 1.3〜1.7。400試合の揺れ（倍率で ±0.05〜0.08）と生成の変化ぶんの余裕を見て、狙い（1.5）から外れたら赤にする。
    private const double MinRatio = 1.15;
    private const double MaxRatio = 1.95;

    [Fact]
    public void EachKind_IsAboutOneAndAHalfTimesStandard_WithinTheGuide()
    {
        var rows = new List<(string Tier, Freq Std, Freq Total)>();
        foreach (var tier in new[] { "G", "E", "D", "C", "A" })
        {
            var i = System.Array.FindIndex(AiSubstitutionFrequencyTests.TierPoints, t => t.Tier == tier);
            Freq Of(SchoolStyle style) => AiSubstitutionFrequencyTests.Measure(AiSubstitutionFrequencyTests.TierPoints[i].Strength,
                i, AiSubstitutionFrequencyTests.GamesPerTier, AiSubstitutionFrequencyTests.SeedOf(i), style);
            rows.Add((tier, Of(SchoolStyle.Standard), Of(SchoolStyle.TotalBaseball)));
        }

        var sb = new StringBuilder("| ティア | 投手交代 | 代打 | 代走 |\n|---|---:|---:|---:|\n");
        foreach (var (tier, a, b) in rows)
            sb.AppendLine($"| {tier} | {Cell(a.Relief, b.Relief)} | {Cell(a.PinchHit, b.PinchHit)} | {Cell(a.PinchRun, b.PinchRun)} |");
        var table = sb.ToString();
        _out.WriteLine(table);

        foreach (var (tier, a, b) in rows)
        {
            AssertRatio($"{tier} 投手交代", a.Relief, b.Relief, table);
            AssertRatio($"{tier} 代打", a.PinchHit, b.PinchHit, table);
            // 設計書11 §4.1 の目安（投手交代1〜2回・代打1〜3人・代走0〜1人）を超えない。投手交代の上限は型なしの検査と同じ 2.2。
            Assert.True(b.Relief <= 2.2 && b.PinchHit <= 3.0 && b.PinchRun <= 1.0, $"{tier}: 目安を超えた\n{table}");
        }

        // 代走は1試合0.1人前後と少ないので、出るティア（E・D・C）をまとめて比べる。
        var running = rows.Where(r => r.Tier is "E" or "D" or "C").ToList();
        AssertRatio("E・D・C 代走", running.Sum(r => r.Std.PinchRun), running.Sum(r => r.Total.PinchRun), table);
    }

    private static string Cell(double std, double total)
        => string.Format(CultureInfo.InvariantCulture, "{0:F2} → {1:F2}{2}", std, total,
            std >= 0.05 ? string.Format(CultureInfo.InvariantCulture, "（{0:F2}倍）", total / std) : "");

    private static void AssertRatio(string label, double std, double total, string table)
        => Assert.True(total >= std * MinRatio && total <= std * MaxRatio, $"{label}: 型なしの {total / std:F2} 倍（狙い 1.5・許容 {MinRatio}〜{MaxRatio}）\n{table}");
}
