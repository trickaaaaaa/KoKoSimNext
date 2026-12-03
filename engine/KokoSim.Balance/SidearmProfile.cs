using System.Globalization;
using System.Text;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Players;

namespace KokoSim.Balance;

/// <summary>
/// 投法（サイドスロー）の効き目の測定（issue #1974）。同じ能力の右投手を上手・横手で投げさせ、
/// 右打者（同じ側）・左打者（反対側）に対する被打率・三振率・空振り率と、球種ごとの変化量を並べる。
/// 生成時の球速の下げ幅（<c>sidearm_velocity_level_penalty</c>）はここでは入れない＝投法そのものの効きだけを見る。
/// </summary>
public static class SidearmProfile
{
    private sealed record Cell(int Pa, int Ab, int Hits, int Xbh, int Walks, int Ks, int Swings, int Whiffs,
        Dictionary<PitchType, (double H, double V, int N)> Breaks);

    private static readonly PitchType[] Types = { PitchType.Fastball, PitchType.Slider, PitchType.Shuuto, PitchType.Fork };

    private static PitcherAttributes Pitcher(ThrowingStyle style) => new()
    {
        MaxVelocityKmh = 135,
        Control = 50,
        PitchRank = 50,
        StaminaPitches = 90.0,
        Style = style,
        Repertoire = new[]
        {
            PitchSlot.FastballOf(50),
            new PitchSlot { Type = PitchType.Slider, Power = 50, Sharpness = 50 },
            new PitchSlot { Type = PitchType.Shuuto, Power = 50, Sharpness = 50 },
            new PitchSlot { Type = PitchType.Fork, Power = 50, Sharpness = 50 },
        },
    };

    private static BatterAttributes Batter(Handedness bats) => new()
    {
        Contact = 50, Power = 50, LaunchTendency = 50, Discipline = 50, Speed = 50, Bats = bats,
    };

    private static Cell Measure(ThrowingStyle style, Handedness bats, int atBats, ulong seed, string? coefficientsPath)
    {
        // 右投手。横手の見慣れなさは GameEngine と同じ条件（横手×打者と同じ側）のときだけ1。
        var sameSide = bats == Handedness.Right;
        var ctx = AtBatSimulation.BuildContext(coefficientsPath) with
        {
            PitcherThrows = Handedness.Right,
            SidearmUnfamiliarity = style == ThrowingStyle.Sidearm && sameSide ? 1.0 : 0.0,
        };
        var pitcher = Pitcher(style);
        var batter = Batter(bats);

        var root = new Xoshiro256Random(seed);
        var forks = new IRandomSource[atBats];
        for (var i = 0; i < atBats; i++) forks[i] = root.Fork((ulong)i);

        var total = new long[8];
        var br = Types.ToDictionary(t => t, _ => new double[3]);
        Parallel.For(0, atBats, () => (n: new long[8], b: Types.ToDictionary(t => t, _ => new double[3])), (i, _, local) =>
        {
            var r = AtBatResolver.ResolveDetailed(batter, pitcher, ctx, forks[i]);
            local.n[0]++;
            if (r.Result.IsAtBat()) local.n[1]++;
            if (r.Result.IsHit()) local.n[2]++;
            if (r.Result is PlateAppearanceResult.Double or PlateAppearanceResult.Triple or PlateAppearanceResult.HomeRun) local.n[3]++;
            if (r.Result == PlateAppearanceResult.Walk) local.n[4]++;
            if (r.Result == PlateAppearanceResult.Strikeout) local.n[5]++;
            foreach (var p in r.PitchLog!)
            {
                if (p.Kind is PitchKind.SwingingStrike or PitchKind.Foul or PitchKind.InPlay) local.n[6]++;
                if (p.Kind == PitchKind.SwingingStrike) local.n[7]++;
                if (local.b.TryGetValue(p.PitchType, out var a))
                {
                    a[0] += p.HorizontalBreakM; a[1] += p.VerticalBreakM; a[2]++;
                }
            }
            return local;
        }, local =>
        {
            lock (total)
            {
                for (var k = 0; k < total.Length; k++) total[k] += local.n[k];
                foreach (var (t, a) in local.b) { br[t][0] += a[0]; br[t][1] += a[1]; br[t][2] += a[2]; }
            }
        });
        var breaks = Types.ToDictionary(t => t, t => br[t][2] > 0
            ? (br[t][0] / br[t][2], br[t][1] / br[t][2], (int)br[t][2])
            : (0.0, 0.0, 0));
        return new Cell((int)total[0], (int)total[1], (int)total[2], (int)total[3], (int)total[4], (int)total[5],
            (int)total[6], (int)total[7], breaks);
    }

    public static string Report(int atBats, ulong seed, string? coefficientsPath)
    {
        var c = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine("# 投法（サイドスロー）の効き目（issue #1974）");
        sb.AppendLine();
        sb.AppendLine($"右投手（135km/h・制球50・キレ50・直球＋スライダー＋シュート＋フォーク）× 平均的な打者（全能力50）。各セル {atBats} 打席・seed {seed}。");
        sb.AppendLine("投法だけを変える（生成時の球速の下げ幅は入れない）。同じ側＝右打者、反対側＝左打者。");
        sb.AppendLine();
        sb.AppendLine("| 投法 | 打者 | 被打率 | 長打/PA | 四球率 | 三振率 | 空振り/スイング |");
        sb.AppendLine("|---|---|---:|---:|---:|---:|---:|");
        var cells = new List<(ThrowingStyle S, Handedness B, Cell C)>();
        foreach (var bats in new[] { Handedness.Right, Handedness.Left })
        foreach (var style in new[] { ThrowingStyle.Overhand, ThrowingStyle.Sidearm })
        {
            var m = Measure(style, bats, atBats, seed, coefficientsPath);
            cells.Add((style, bats, m));
            sb.AppendLine(string.Create(c,
                $"| {Name(style)} | {(bats == Handedness.Right ? "同じ側（右打者）" : "反対側（左打者）")} | {(double)m.Hits / m.Ab:F3} | {100.0 * m.Xbh / m.Pa:F1}% | {100.0 * m.Walks / m.Pa:F1}% | {100.0 * m.Ks / m.Pa:F1}% | {100.0 * m.Whiffs / m.Swings:F1}% |"));
        }
        sb.AppendLine();
        sb.AppendLine("## 球種ごとの平均変化量（右打者相手・投手から見て +＝一塁側）");
        sb.AppendLine();
        sb.AppendLine("| 球種 | 上手 横[cm] | 横手 横[cm] | 上手 縦[cm] | 横手 縦[cm] |");
        sb.AppendLine("|---|---:|---:|---:|---:|");
        var over = cells.First(x => x.S == ThrowingStyle.Overhand && x.B == Handedness.Right).C.Breaks;
        var side = cells.First(x => x.S == ThrowingStyle.Sidearm && x.B == Handedness.Right).C.Breaks;
        foreach (var t in Types)
        {
            sb.AppendLine(string.Create(c,
                $"| {t} | {over[t].H * 100:F1} | {side[t].H * 100:F1} | {over[t].V * 100:F1} | {side[t].V * 100:F1} |"));
        }
        return sb.ToString();
    }

    private static string Name(ThrowingStyle s) => s == ThrowingStyle.Sidearm ? "横手" : "上手";
}
