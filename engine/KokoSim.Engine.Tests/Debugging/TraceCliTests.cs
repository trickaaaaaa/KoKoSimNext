using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using KokoSim.Balance.Debugging;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Debugging;

/// <summary>
/// 設計書17 §4.3/§4.4（F1）の CLI 側受け入れ:
///  - JSONL が1行1JSONで、キー名が設計書§4.3どおり（jq で切れる）
///  - <c>trace-diff</c> が、同じトレースの1球だけ値を書き換えたとき、その球を最初の食い違いとして指す
///  - 同一条件の2本は「食い違いなし」になる
/// </summary>
[Collection(KokoSim.Engine.Tests.Analytics.PerfCollection.Name)]
public sealed class TraceCliTests
{
    private readonly Xunit.Abstractions.ITestOutputHelper _out;
    public TraceCliTests(Xunit.Abstractions.ITestOutputHelper o) => _out = o;

    private static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "kokosim-trace-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void Trace_WritesJsonlThatParsesLineByLine()
    {
        var dir = TempDir();
        try
        {
            var path = Path.Combine(dir, "t.jsonl");
            var summary = TraceCommand.Run(new TraceCommand.Options { Games = 2, Seed = 42UL, OutPath = path });

            var lines = File.ReadAllLines(path);
            Assert.Equal(summary.Lines, lines.Length);
            // BOM が付くと jq が先頭行を読めない（JSONL の要件は「1行=1JSON」）。
            Assert.StartsWith("{", lines[0]);

            var kinds = lines.Select(l =>
            {
                using var doc = JsonDocument.Parse(l);   // 1行ずつ独立に JSON として読めること
                return doc.RootElement.GetProperty("t").GetString();
            }).ToList();

            Assert.Equal(2, kinds.Count(k => k == "game"));
            Assert.Equal(2, kinds.Count(k => k == "end"));
            Assert.True(kinds.Count(k => k == "pitch") > 100);
            Assert.True(kinds.Count(k => k == "pa") > 30);

            // 設計書§4.3 のキー名（単一ソース）。ここが変わると jq のレシピが全部壊れる。
            var firstPitch = lines.First(l => l.Contains("\"t\":\"pitch\""));
            using var pitch = JsonDocument.Parse(firstPitch);
            var root = pitch.RootElement;
            foreach (var key in new[] { "i", "top", "o", "b", "p", "cnt", "n", "N", "plan", "act", "bat", "res", "st", "rng", "forced" })
                Assert.True(root.TryGetProperty(key, out _), $"pitch 行にキー {key} がない");
            foreach (var key in new[] { "ty", "ax", "ay", "kmh", "stuff" })
                Assert.True(root.GetProperty("plan").TryGetProperty(key, out _), $"plan にキー {key} がない");
            foreach (var key in new[] { "x", "y", "kmh", "ft", "ivb", "ihb", "zone" })
                Assert.True(root.GetProperty("act").TryGetProperty(key, out _), $"act にキー {key} がない");
            Assert.True(root.GetProperty("bat").TryGetProperty("pSw", out _));
            Assert.True(root.GetProperty("bat").TryGetProperty("sw", out _));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Trace_OnlyFilter_EmitsRequestedKindsOnly()
    {
        var dir = TempDir();
        try
        {
            var path = Path.Combine(dir, "p.jsonl");
            TraceCommand.Run(new TraceCommand.Options
            {
                Games = 1, Seed = 3UL, OutPath = path, Only = TraceCommand.ParseKinds("pitch"),
            });

            foreach (var line in File.ReadAllLines(path))
            {
                using var doc = JsonDocument.Parse(line);
                Assert.Equal("pitch", doc.RootElement.GetProperty("t").GetString());
            }
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Trace_SameSeed_ProducesIdenticalTraces()
    {
        var dir = TempDir();
        try
        {
            var a = Path.Combine(dir, "a.jsonl");
            var b = Path.Combine(dir, "b.jsonl");
            TraceCommand.Run(new TraceCommand.Options { Games = 2, Seed = 17UL, OutPath = a });
            TraceCommand.Run(new TraceCommand.Options { Games = 2, Seed = 17UL, OutPath = b });

            Assert.Equal(File.ReadAllText(a), File.ReadAllText(b));

            var diff = TraceDiff.Compare(a, b);
            Assert.True(diff.Identical);
            Assert.Null(diff.FirstDivergence);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    /// <summary>
    /// 同じトレースの途中の1球だけ値を書き換えたとき、trace-diff がその球（球番号）を最初の食い違いとして指すこと。
    /// 回帰の原因特定を二分探索から1コマンドへ落とす、という本サブコマンドの存在理由そのもの。
    /// </summary>
    [Fact]
    public void TraceDiff_PointsAtTheFirstDivergingPitch()
    {
        var dir = TempDir();
        try
        {
            var a = Path.Combine(dir, "before.jsonl");
            var b = Path.Combine(dir, "after.jsonl");
            var baseOpts = new TraceCommand.Options { Games = 2, Seed = 9UL };

            TraceCommand.Run(baseOpts with { OutPath = a });
            // 係数YAMLはテストから書き換えられないので、同じトレースの pitch 行を1本だけ書き換えて突き合わせる。
            const int target = 4;   // 0始まりの pitch 行番号（5球目）
            var lines = File.ReadAllLines(a);
            var seen = 0;
            for (var i = 0; i < lines.Length; i++)
            {
                if (lines[i].Length == 0) continue;
                var node = System.Text.Json.Nodes.JsonNode.Parse(lines[i])!;
                if (node["t"]?.GetValue<string>() != "pitch") continue;
                if (seen++ != target) continue;
                node["plan"]!["kmh"] = 250.0;   // 実際の球速とは必ず違う値
                lines[i] = node.ToJsonString();
                break;
            }
            Assert.True(seen > target, "書き換える球が無い");
            File.WriteAllLines(b, lines);

            var diff = TraceDiff.Compare(a, b);
            Assert.False(diff.Identical);
            Assert.NotNull(diff.FirstDivergence);
            Assert.NotNull(diff.DivergedField);
            Assert.NotEqual(diff.ValueA, diff.ValueB);
            Assert.Equal(target, diff.FirstDivergence!.Index);
            Assert.Contains("plan.kmh", diff.DivergedField);

            var report = TraceDiff.Report(diff, a, b);
            Assert.Contains("最初の食い違い", report);
            Assert.Contains("球目", report);
            Assert.Contains("plan.kmh", report);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    // ===== 名前つきの値の袋（設計書25 §2.5・段階4） =====

    private static List<JsonElement> PitchRows(string path)
        => File.ReadAllLines(path)
            .Select(l => JsonDocument.Parse(l).RootElement)
            .Where(r => r.GetProperty("t").GetString() == "pitch")
            .ToList();

    private static double Median(IEnumerable<double> xs)
    {
        var a = xs.OrderBy(x => x).ToArray();
        return a[a.Length / 2];
    }

    /// <summary>
    /// <c>--ability discipline=80</c>: 遠征校（先攻＝表）の打者の入力の袋の選球眼が、台帳の80を効きに通した値になる。
    /// 地元校（全員50）の打者は50を効きに通した値のまま＝同じトレースの中で対照になる。
    /// </summary>
    [Fact]
    public void Trace_AbilityOption_ShowsInTheInputBag()
    {
        var dir = TempDir();
        try
        {
            var path = Path.Combine(dir, "d80.jsonl");
            TraceCommand.Run(new TraceCommand.Options
            {
                Games = 1, Seed = 5UL, OutPath = path, Abilities = new[] { TraceCommand.ParseAbility("discipline=80") },
            });

            var effect = KokoSim.Balance.GameSimulation.BuildContext(null, null).Batting.AbilityEffect;
            double Expected(double lv) => new Player { Discipline = AbilityCatalog.Disp(lv) }.ToBatter(effect).Discipline;

            var rows = PitchRows(path);
            double Discipline(JsonElement r) => r.GetProperty("in").GetProperty("discipline").GetDouble();
            var away = rows.Where(r => r.GetProperty("top").GetBoolean()).Select(Discipline).ToList();
            var home = rows.Where(r => !r.GetProperty("top").GetBoolean()).Select(Discipline).ToList();

            Assert.NotEmpty(away);
            Assert.NotEmpty(home);
            Assert.Equal(Expected(80), Median(away), 2);
            Assert.Equal(Expected(50), Median(home), 2);
            Assert.True(Expected(80) > Expected(50));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void ParseAbility_RejectsUnknownIdsAndBadShapes()
    {
        Assert.Equal(("discipline", 80.0), TraceCommand.ParseAbility("discipline=80"));
        Assert.Equal(("pitcher_velocity", 142.5), TraceCommand.ParseAbility("pitcher_velocity=142.5"));
        Assert.ThrowsAny<System.ArgumentException>(() => TraceCommand.ParseAbility("no_such_ability=80"));
        Assert.ThrowsAny<System.ArgumentException>(() => TraceCommand.ParseAbility("discipline"));
        Assert.ThrowsAny<System.ArgumentException>(() => TraceCommand.ParseAbility("discipline=high"));
    }

    [Fact]
    public void Trace_AbilityOption_CannotBeCombinedWithAScenario()
    {
        var dir = TempDir();
        try
        {
            Assert.ThrowsAny<System.ArgumentException>(() => TraceCommand.Run(new TraceCommand.Options
            {
                Games = 1, OutPath = Path.Combine(dir, "x.jsonl"), ScenarioId = "any",
                Abilities = new[] { TraceCommand.ParseAbility("contact=80") },
            }));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    /// <summary>trace-diff は袋を回して名前ごとの平均を比べる（名前ごとのコードは無い）。入力だけが動き、途中の値が動かない能力もここで見える。</summary>
    [Fact]
    public void TraceDiff_ComparesBagMeans()
    {
        var dir = TempDir();
        try
        {
            var a = Path.Combine(dir, "a.jsonl");
            var b = Path.Combine(dir, "b.jsonl");
            var baseOpts = new TraceCommand.Options { Games = 2, Seed = 5UL, Only = TraceCommand.ParseKinds("pitch") };
            TraceCommand.Run(baseOpts with { OutPath = a, Abilities = new[] { TraceCommand.ParseAbility("discipline=50") } });
            TraceCommand.Run(baseOpts with { OutPath = b, Abilities = new[] { TraceCommand.ParseAbility("discipline=80") } });

            var diff = TraceDiff.Compare(a, b);
            Assert.True(diff.DistB.InputMeans["discipline"] > diff.DistA.InputMeans["discipline"] + 3.0);
            Assert.Equal(diff.DistA.InputMeans["power"], diff.DistB.InputMeans["power"], 0);
            Assert.True(diff.DistA.MidMeans.ContainsKey("whiff_p"));
            Assert.True(diff.DistA.MidMeans.ContainsKey("reaction_kmh"));

            var report = TraceDiff.Report(diff, a, b);
            Assert.Contains("入力の袋", report);
            Assert.Contains("途中の袋", report);
            Assert.Contains("| discipline |", report);
            Assert.Contains("| whiff_p |", report);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    /// <summary>観測1行あたりの時間の上限[µs]（根拠は <see cref="Trace_OverheadDoesNotBlowUp"/>）。</summary>
    private const double MaxOverheadMicrosPerLine = 60;

    /// <summary>
    /// 観測オンのオーバーヘッドが悪化していないこと（設計書17 §9 F1 DoD）。
    ///
    /// <para><b>測り方</b>: <c>TraceCommand</c> が同じ試合を5試合ずつの塊で観測オフ／オンと交互に回し、
    /// 塊ごとの値の中央値を採る。xUnit は Heavy コレクションを並列に回し、統計回帰シムと CPU を取り合う。
    /// 全試合をオフ→オンと通しで回していた旧方式は、オンの計測中だけ周りが重なるとオンだけが何倍も遅く出て
    /// 変更と無関係に赤くなった（issue #969: 531% / 86.9%）。塊を細かく交互にすれば周りの負荷は両側に同じだけ乗り、
    /// 重なった塊の外れ値は中央値が捨てる。</para>
    ///
    /// <para><b>ものさし</b>（issue #3244・オーナー決定 2026-12-29）: 観測に掛かった時間を、書き出した<b>1行あたり</b>で見る。
    /// 以前は試合の計算に対する比（上限 15%）で見ていたが、弾道計算が速くなった（#3122）だけで、観測の重さは変わらないのに
    /// 比が約20%→約80%へ上がり、毎日赤くなった。</para>
    ///
    /// <para><b>上限 60µs の根拠</b>: CI のランナーで4回測って 14.7・17.9・26.1・27.5µs（ランナーの速さで約2倍の幅）、
    /// 手元（M5 Pro）は約10µs。いちばん遅いランナーの約2倍に置いた。手元で1行の組み立てを2倍・3倍・6倍にすると
    /// 15・17.5・31.5µs と上がる。1行に書く値を増やすとその分は上がる＝増やして赤くなったら、増えた値が要るかを見てから
    /// 上限を決め直す。</para>
    ///
    /// <para><b>置き場所</b>（issue #2031）: 時間の計測は、同じランナーで重いテストと重なるだけでぶれる。
    /// Heavy の rest シャードで 4 日に 4 回、変更と無関係に赤くなり、夜間エージェントが「赤い main」で止まった。
    /// そのため Heavy ではなく <c>Category=Perf</c> に置き、engine-ci（PR・push・毎日の全 Heavy）では回さない。
    /// 別 workflow <c>perf.yml</c> が毎日1回・Perf のテスト（このテストと <c>MetricScaleTimingTests</c> の2本）を単独で回し、赤なら Issue を立てる。2本は同じ <c>[Collection]</c>（<c>PerfCollection</c>）で直列に走る。</para>
    ///
    /// <para>このテストは「観測を足して桁違いに遅くなった」を止める番人。細かい比較は単独計測
    /// <c>trace --games 300 --measure</c> で行う。<b>perf.yml が赤くなったらまず手元で単独に回し直す</b>
    /// （<c>dotnet test engine/ -c Release --filter "Category=Perf"</c>）:
    /// 単独でも上限を超えるなら本物の悪化、単独で正常ならゆらぎの外れ（その場合は上限でなく計測を直す）。</para>
    /// </summary>
    [Trait("Category", "Perf")]
    [Fact]
    public void Trace_OverheadDoesNotBlowUp()
    {
        var dir = TempDir();
        try
        {
            var s = TraceCommand.Run(new TraceCommand.Options
            {
                Games = 200, Seed = 42UL, OutPath = Path.Combine(dir, "m.jsonl"), MeasureOverhead = true,
            });
            var measured = $"1行あたり {s.OverheadMicrosPerLine:F1}µs（上限 {MaxOverheadMicrosPerLine}µs・塊ごとの中央値。"
                + $"計測分 on {s.TracedMs:F0}ms / off {s.UntracedMs:F0}ms・比 {s.OverheadRatio:P1}）";
            _out.WriteLine("TIMING 観測 " + measured);   // 緑の日も perf.yml のログに残す（動きを追えるように）
            Assert.True(s.UntracedMs > 0);
            Assert.True(s.OverheadMicrosPerLine < MaxOverheadMicrosPerLine, "観測が重くなった: " + measured);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
