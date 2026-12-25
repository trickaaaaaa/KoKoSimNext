using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// 本塁への中継で、内野手が握り替えを超えて球を持った秒の分布（issue #1854）。環境変数
/// <c>KOKOSIM_RELAY_HOLD_GAMES</c>（試合数）を立てたときだけ走り、作業フォルダの <c>relay-hold.md</c> へ書く（<c>KOKOSIM_RELAY_HOLD_OUT</c> で出力先を変えられる）。
/// 直す前後を同じ試合（シード1..N・全員リーグ平均＝握り替え倍率1.0）で比べるための計測。通常の実行では何もしない。
/// </summary>
public sealed class RelayHoldMeasurementTests
{
    private readonly ITestOutputHelper _out;
    public RelayHoldMeasurementTests(ITestOutputHelper output) => _out = output;

    private static Player Pos(FieldPosition pos) => new()
    {
        Position = pos,
        Contact = 50 - AbilityScale.Delta, Power = 50 - AbilityScale.Delta, LaunchTendency = 50, Discipline = 50 - AbilityScale.Delta,
        Speed = 50 - AbilityScale.Delta, ArmStrength = 50 - AbilityScale.Delta, Fielding = 50 - AbilityScale.Delta, Catching = 50 - AbilityScale.Delta,
    };

    private static Team BuildTeam(string name) => new()
    {
        Name = name,
        BattingOrder = new List<Player>
        {
            Pos(FieldPosition.Catcher), Pos(FieldPosition.FirstBase), Pos(FieldPosition.SecondBase),
            Pos(FieldPosition.ThirdBase), Pos(FieldPosition.Shortstop), Pos(FieldPosition.LeftField),
            Pos(FieldPosition.CenterField), Pos(FieldPosition.RightField),
            Pos(FieldPosition.Pitcher) with { Name = name + "P", Pitching = PitcherAttributes.LeagueAverage },
        },
        PitcherSlot = 8,
        Reserves = new[] { Pos(FieldPosition.Pitcher) with { Name = name + "R", Pitching = PitcherAttributes.LeagueAverage } },
    };

    [Fact]
    public void MeasureRelayHold()
    {
        if (!int.TryParse(Environment.GetEnvironmentVariable("KOKOSIM_RELAY_HOLD_GAMES"), out var games) || games <= 0) return;

        var nominal = new BaserunningCoefficients().RelayTransferSeconds;
        var extras = new List<double>();
        var directThrows = 0;
        for (var s = 1; s <= games; s++)
        {
            var r = GameEngine.Play(BuildTeam("A"), BuildTeam("H"),
                new GameContext { CaptureTimelines = true }, new Xoshiro256Random((ulong)s));
            foreach (var e in r.Log)
            {
                if (e.Timeline is not { } tl) continue;
                var throws = tl.Ball.Where(b => b.Kind == Engine.Match.Timeline.BallSegmentKind.Throw).OrderBy(b => b.T0).ToList();
                for (var i = 0; i < throws.Count; i++)
                {
                    if (throws[i].ToBase != "home") continue;
                    if (i > 0 && throws[i - 1].ToBase is null && throws[i - 1].T1 <= throws[i].T0 + 1e-9)
                        extras.Add(throws[i].T0 - throws[i - 1].T1 - nominal);
                    else directThrows++;
                }
            }
        }

        extras.Sort();
        double P(double q) => extras.Count == 0 ? 0 : extras[Math.Min(extras.Count - 1, (int)(q * extras.Count))];
        var over = extras.Count(x => x > 0.02);
        var lines = new List<string>
        {
            $"# 本塁への中継で握り替えを超えて持った秒（{games}試合・シード1..{games}・リーグ平均）",
            "",
            $"- 中継つき本塁送球: {extras.Count} 本（直接返球 {directThrows} 本）",
            $"- 握り替え（{nominal:F2}s）を 0.02s 超えて持った: {over} 本（{(extras.Count == 0 ? 0 : 100.0 * over / extras.Count):F1}%）",
            $"- 超過秒の分布（全中継）: p50={P(0.5):F3} p75={P(0.75):F3} p90={P(0.9):F3} p95={P(0.95):F3} p99={P(0.99):F3} max={P(1.0):F3}",
        };
        var overList = extras.Where(x => x > 0.02).ToList();
        if (overList.Count > 0)
        {
            double Q(double q) => overList[Math.Min(overList.Count - 1, (int)(q * overList.Count))];
            lines.Add($"- 超過した本だけの分布: p50={Q(0.5):F3} p75={Q(0.75):F3} p90={Q(0.9):F3} p99={Q(0.99):F3} max={Q(1.0):F3}");
            lines.Add($"- 超過が 0.10s 以上: {extras.Count(x => x >= 0.10)} 本 / 0.20s 以上: {extras.Count(x => x >= 0.20)} 本");
        }
        foreach (var l in lines) _out.WriteLine(l);
        var dir = Environment.GetEnvironmentVariable("KOKOSIM_RELAY_HOLD_OUT") ?? "relay-hold.md";
        File.WriteAllLines(dir, lines);
    }
}
