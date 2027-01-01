using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// 膝をつくスイング（対決ビュー・design-18 §4.5-55）の出る打球を、直す前（画面用の区間から測った速さ）と直した後（engine の本当の初速）で
/// 比べる測定（issue #3637）。表示専用の条件を engine の記録で再現する＝試合の結果は変えない。結果は out/lunge-gate.md へ書く。
/// 回し方: dotnet test engine/ -c Release --filter "FullyQualifiedName~LungeGateMeasurementTests"
/// </summary>
[Trait("Category", "Heavy")]
public sealed class LungeGateMeasurementTests
{
    private readonly ITestOutputHelper _out;
    public LungeGateMeasurementTests(ITestOutputHelper output) => _out = output;

    private sealed record Hit(string Kind, double RealKmh, double SegKmh, double DistM, double LaunchDeg);

    [Fact]
    public void LungeGate_BeforeAndAfter()
    {
        int games = int.TryParse(Environment.GetEnvironmentVariable("LUNGE_GAMES"), out var g) ? g : 1000;
        var all = new List<Hit>[games]; var misses = new int[games]; var total = new int[games];
        Parallel.For(0, games, i =>
        {
            var list = new List<Hit>(); all[i] = list;
            var rng = new Xoshiro256Random(36370UL + (ulong)i);
            var away = StrengthTeamFactory.Create(55, "A", rng); var home = StrengthTeamFactory.Create(55, "B", rng);
            var ctx = new GameContext { CaptureTimelines = true };
            var r = GameEngine.Play(away, home, ctx, rng);
            foreach (var e in r.Log)
            {
                if (e.PitchLog is not { } log) continue;
                for (int k = 1; k < log.Count; k++)
                {
                    var p = log[k]; var prev = log[k - 1];
                    if (p.Sign != null) continue;
                    bool miss = p.Kind == PitchKind.SwingingStrike, foul = p.Kind == PitchKind.Foul, inPlay = p.Kind == PitchKind.InPlay;
                    if (!miss && !foul && !inPlay) continue;
                    // 画面側の条件（LungesAt の前の球・コース）。右打者として数える（左打者は鏡写し）
                    if (p.VelocityKmh <= 0 || prev.VelocityKmh <= 0 || prev.VelocityKmh - p.VelocityKmh < 12.0 || p.LocationY > 0.95) continue;
                    if (p.LocationY >= 0.65 && p.LocationX <= 0.10) continue;
                    total[i]++;
                    if (miss) { misses[i]++; continue; }
                    var ball = p.BattedBall ?? (foul ? KokoSim.Engine.Match.Fielding.DisplayFoulBall.For(p) : null); if (ball is null) continue;
                    var tl = TimelineBuilder.BuildFoulFlight(ball, ctx.Aerodynamics, ctx.Fielding, ctx.Field, false, false, false);
                    var play = PlayTimelineAdapter.ToPlaybackPlay(tl);
                    var seg = play.Ball.FirstOrDefault(s => s is not PitchSegment && !(s is EndpointBallSegment eb && eb.Kind == BallSegmentKind.Pitch));
                    double seg0 = 0, dist = 0;
                    if (seg != null)
                    {
                        double dt = Math.Min(0.05, seg.T1 - seg.T0);
                        if (dt >= 1e-3) { var a = seg.At(0.0); var b = seg.At(dt); double x = b.X - a.X, y = b.Y - a.Y, h = b.H - a.H; seg0 = Math.Sqrt(x * x + y * y + h * h) / dt * 3.6; }
                        for (double t = 0; t <= seg.T1 - seg.T0; t += 0.05) { var q = seg.At(t); dist = Math.Max(dist, Math.Sqrt(q.X * q.X + q.Y * q.Y)); }
                    }
                    list.Add(new Hit(foul ? "foul" : "inplay", ball.ExitVelocityKmh, seg0, dist, ball.LaunchAngleDeg));
                }
            }
        });
        var hits = all.SelectMany(x => x).ToList();
        int m = misses.Sum();
        var before = hits.Where(h => h.Kind == "foul" || (h.Kind == "inplay" && h.SegKmh > 0 && h.SegKmh <= 110)).ToList(); // 直す前: ファウルは強さを見ない
        var after = hits.Where(h => h.Kind == "foul" && h.RealKmh > 0 && h.RealKmh <= 110 || h.Kind == "inplay" && h.RealKmh > 0 && h.RealKmh <= 110).ToList();
        string Row(string name, List<Hit> l, int miss)
        {
            var f = l.Where(h => h.Kind == "foul").ToList(); var ip = l.Where(h => h.Kind == "inplay").ToList();
            string Mx(List<Hit> x, Func<Hit, double> s) => x.Count == 0 ? "-" : s == null ? "" : x.Max(s).ToString("F0");
            int ipFly = ip.Count(h => h.LaunchDeg >= 10), ipGround = ip.Count - ipFly, ipLong = ip.Count(h => h.DistM >= 80), ipOver = ip.Count(h => h.DistM >= 100);
            return $"| {name} | {(miss + l.Count) / (double)games:F2} | {miss / (double)games:F2} | {f.Count / (double)games:F2} | {ip.Count / (double)games:F2} | "
                 + $"{Mx(l.Where(h => h.RealKmh > 0).ToList(), h => h.RealKmh)} | {Mx(l, h => h.DistM)} | ゴロ{ipGround}・フライ{ipFly}（80m超{ipLong}・100m超{ipOver}）/ {games}試合 |";
        }
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"# 膝をつくスイングの打球（{games}試合・右打者として数える）\n");
        sb.AppendLine("| 条件 | 1試合の回数 | 空振り | ファウル | 打球 | 最大の本当の初速[km/h] | 最大の飛距離[m] | 打球の内訳 |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|");
        sb.AppendLine(Row("直す前（区間の速さ・ファウルは強さ不問）", before, m));
        sb.AppendLine(Row("直した後（本当の初速）", after, m));
        _out.WriteLine(sb.ToString());
        Directory.CreateDirectory("out");
        var dir = Environment.GetEnvironmentVariable("LUNGE_OUT"); if (!string.IsNullOrEmpty(dir)) File.WriteAllText(Path.Combine(dir, "lunge-gate.md"), sb.ToString());
        Assert.True(total.Sum() > 0);
    }
}
