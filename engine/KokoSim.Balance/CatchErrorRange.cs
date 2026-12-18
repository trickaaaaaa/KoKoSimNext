using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;

namespace KokoSim.Balance;

public static partial class GameSimulation
{
    /// <summary>
    /// 内野ゴロの捕球エラーを、横ずれ・打球の速さで変える案の測定（issue #2286）。案ごとに同じ乱数で試合を回し、
    /// 失策/試合・捕球エラーの守備位置の内訳・横ずれ／打球の速さの帯ごとのエラー率・得点/試合を並べる。
    /// 案の倍率は、今の捕球エラーの総数を保つよう、今の打球の分布で平均1にそろえる（ErrorBaseProb を割り戻す）。
    /// </summary>
    public static string RunCatchErrorRange(int games, ulong seed, string? coefficientsPath = null)
    {
        var baseCtx = BuildContext(coefficientsPath, null) with { Weather = null };
        var cur = baseCtx.Fielding;
        var variants = new (string Name, double Lat, double Spd)[]
        {
            ("なし（横ずれ・速さを見ない）", 0, 0),
            ("案1 横ずれ（1mあたり+15%）", 0.15, 0),
            ("案2 打球の速さ（1m/sあたり+5%）", 0, 0.05),
            ("案3 両方（横ずれ+10%・速さ+3%）", 0.10, 0.03),
        };
        var sb = new StringBuilder();
        sb.AppendLine($"# 内野ゴロの捕球エラー × 横ずれ・打球の速さ（issue #2286・{games}試合 seed {seed}）\n");

        // 今の設定で回して打球の分布を取り、各案は「今の設定と同じ捕球エラーの総数」になるよう ErrorBaseProb を割り戻す。
        var current = Run(baseCtx);
        Report(sb, $"今の設定（横ずれ傾き {cur.CatchErrorLateralSlope}・速さ傾き {cur.CatchErrorSpeedSlope}）", current, cur);
        var speedRef = Median(current.Samples.Select(s => s.BallSpeedMps));
        var meanCur = current.Samples.Average(s => FieldingResolver.CatchErrorRangeFactor(cur, s.LateralM, s.BallSpeedMps));
        foreach (var v in variants)
        {
            var fc = cur with { CatchErrorLateralSlope = v.Lat, CatchErrorSpeedSlope = v.Spd,
                CatchErrorSpeedRefMps = v.Spd == 0 ? cur.CatchErrorSpeedRefMps : speedRef };
            var mean = current.Samples.Average(s => FieldingResolver.CatchErrorRangeFactor(fc, s.LateralM, s.BallSpeedMps));
            fc = fc with { ErrorBaseProb = cur.ErrorBaseProb * meanCur / mean };
            Report(sb, v.Name, Run(baseCtx with { Fielding = fc }), fc);
        }
        return sb.ToString();

        (List<CatchErrorSample> Samples, double ErrorsPerGame, double RunsPerGame) Run(GameContext ctx)
        {
            var root = new Xoshiro256Random(seed);
            var forks = new IRandomSource[games];
            for (var i = 0; i < games; i++) forks[i] = root.Fork((ulong)i);
            var bag = new ConcurrentBag<CatchErrorSample>();
            long errors = 0, runs = 0;
            CatchErrorProbe.Sink = s => bag.Add(s);
            try
            {
                Parallel.For(0, games, i =>
                {
                    var g = forks[i];
                    var r = GameEngine.Play(GenerateTeam(g, "遠征校"), GenerateTeam(g, "地元校"), ctx, g);
                    Interlocked.Add(ref errors, r.AwayErrors + r.HomeErrors);
                    Interlocked.Add(ref runs, r.AwayRuns + r.HomeRuns);
                });
            }
            finally { CatchErrorProbe.Sink = null; }
            return (bag.ToList(), errors / (double)games, runs / (double)games);
        }

        void Report(StringBuilder s, string name, (List<CatchErrorSample> Samples, double ErrorsPerGame, double RunsPerGame) r,
            FieldingCoefficients fc)
        {
            var err = r.Samples.Where(x => x.CatchError).ToList();
            var ok = r.Samples.Where(x => !x.CatchError).ToList();
            s.AppendLine($"## {name}");
            s.AppendLine($"失策/試合 {r.ErrorsPerGame:F2}・得点/試合 {r.RunsPerGame:F2}・内野ゴロの捕球エラー {err.Count}件（{err.Count / (double)games:F2}/試合）・基準確率 {fc.ErrorBaseProb:F4}");
            s.AppendLine($"横ずれの中央値: エラー {Median(err.Select(x => x.LateralM)):F2}m／アウト {Median(ok.Select(x => x.LateralM)):F2}m・"
                         + $"打球の速さの中央値: エラー {Median(err.Select(x => x.BallSpeedMps)):F1}／アウト {Median(ok.Select(x => x.BallSpeedMps)):F1} m/s\n");
            s.AppendLine("| 横ずれ | 捕球 | エラー率 |\n|---|---|---|");
            foreach (var (lo, hi) in new[] { (0.0, 1.0), (1.0, 2.5), (2.5, 4.0), (4.0, 6.0), (6.0, 99.0) })
            {
                var l = r.Samples.Where(x => x.LateralM >= lo && x.LateralM < hi).ToList();
                s.AppendLine($"| {lo:F1}〜{(hi > 90 ? "" : hi.ToString("F1"))}m | {l.Count} | {(l.Count == 0 ? 0 : l.Count(x => x.CatchError) / (double)l.Count):P2} |");
            }
            s.AppendLine("\n| 守備位置 | 捕球エラー | 割合 |\n|---|---|---|");
            foreach (var pos in new[] { FieldPosition.Pitcher, FieldPosition.FirstBase, FieldPosition.SecondBase, FieldPosition.ThirdBase, FieldPosition.Shortstop, FieldPosition.Catcher })
            {
                var c = err.Count(x => x.Position == pos);
                s.AppendLine($"| {pos} | {c} | {(err.Count == 0 ? 0 : c / (double)err.Count):P0} |");
            }
            s.AppendLine();
        }

        static double Median(IEnumerable<double> xs)
        {
            var a = xs.OrderBy(x => x).ToList();
            return a.Count == 0 ? 0 : a[a.Count / 2];
        }
    }
}
