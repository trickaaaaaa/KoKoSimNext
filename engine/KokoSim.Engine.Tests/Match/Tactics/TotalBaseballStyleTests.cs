using System;
using System.Linq;
using System.Threading.Tasks;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Nation;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Match.Tactics;

/// <summary>
/// 校風「全員野球」の采配が型なしと違う（代打・代走・継投が多い）ことと、ほかの校風が変わらないことの検査（issue #2478・設計書11 §3）。
/// </summary>
public sealed class TotalBaseballStyleTests
{
    private readonly ITestOutputHelper _out;
    public TotalBaseballStyleTests(ITestOutputHelper output) => _out = output;

    private const int Games = 120;

    private static (double Relief, double PinchHit, double PinchRun, string Log) Measure(
        SchoolStyle style, EnemyAiCoefficients? ai = null, double strength = 55, int tierRank = 3)
    {
        var ctx = new GameContext { CapturePitches = true };
        long relief = 0, ph = 0, pr = 0;
        var sig = new long[Games];
        var lk = new object();
        Parallel.For(0, Games, g =>
        {
            var rng = new Xoshiro256Random(0xB2_0000UL + (ulong)g);
            School S(int id) => new() { Id = id, Name = "T", PrefectureId = 0, Strength = strength, Style = style, TacticalSense = 20 + tierRank * 10 };
            var away = StrengthTeamFactory.Create(strength, "A", rng) with { Tactics = EnemyAiFactory.BrainFor(S(1), aiCoeff: ai) };
            var home = StrengthTeamFactory.Create(strength, "H", rng) with { Tactics = EnemyAiFactory.BrainFor(S(2), aiCoeff: ai) };
            var r = GameEngine.Play(away, home, ctx, rng);
            long h = 17, a = 0, b = 0, c = 0;
            foreach (var ev in r.SubstitutionLog)
                foreach (var e in ev.Entries)
                {
                    h = h * 31 + (int)e.Kind;
                    if (e.Kind == SubstitutionEntryKind.Relief) a++;
                    else if (e.Kind == SubstitutionEntryKind.PinchHit) b++;
                    else if (e.Kind == SubstitutionEntryKind.PinchRun) c++;
                }
            h = h * 31 + r.HomeRuns * 7 + r.AwayRuns;
            sig[g] = h;
            lock (lk) { relief += a; ph += b; pr += c; }
        });
        double n = Games * 2.0;
        return (relief / n, ph / n, pr / n, string.Join(",", sig));
    }

    [Fact]
    public void TotalBaseball_SubstitutesMoreThanStandard()
    {
        var std = Measure(SchoolStyle.Standard);
        var tb = Measure(SchoolStyle.TotalBaseball);
        _out.WriteLine($"Standard   relief={std.Relief:F2} PH={std.PinchHit:F2} PR={std.PinchRun:F2}");
        _out.WriteLine($"TotalBase  relief={tb.Relief:F2} PH={tb.PinchHit:F2} PR={tb.PinchRun:F2}");
        Assert.True(tb.PinchHit > std.PinchHit, "代打が型なしより多い");
        Assert.True(tb.PinchRun > std.PinchRun, "代走が型なしより多い");
        Assert.True(tb.Relief > std.Relief, "投手交代が型なしより多い");
        Assert.True(tb.PinchHit + tb.PinchRun + tb.Relief > (std.PinchHit + std.PinchRun + std.Relief) * 1.2, "合計で型なしの1.2倍以上");
    }

    [Fact]
    public void TotalBaseball_StaysWithinDesignGuide_AndReportsTable()
    {
        // 設計書11 §4.1 の目安（投手交代0.55〜2.2・代打<=3・代走0〜1）を超えない。型なしと並べた表を出す（PR 貼付用）。
        _out.WriteLine("| ティア | 校風 | 投手交代 | 代打 | 代走 | 合計比 |");
        foreach (var (tier, strength, rank) in new[] { ("E", 45.0, 2), ("D", 55.0, 3), ("C", 65.0, 4) })
        {
            var std = Measure(SchoolStyle.Standard, null, strength, rank);
            var tb = Measure(SchoolStyle.TotalBaseball, null, strength, rank);
            var ratio = (tb.Relief + tb.PinchHit + tb.PinchRun) / (std.Relief + std.PinchHit + std.PinchRun);
            _out.WriteLine($"| {tier} | 型なし | {std.Relief:F2} | {std.PinchHit:F2} | {std.PinchRun:F2} | 1.00 |");
            _out.WriteLine($"| {tier} | 全員野球 | {tb.Relief:F2} | {tb.PinchHit:F2} | {tb.PinchRun:F2} | {ratio:F2} |");
            Assert.InRange(tb.Relief, 0.55, 2.2);
            Assert.True(tb.PinchHit <= 3.0 && tb.PinchRun <= 1.0, $"{tier}: 代打{tb.PinchHit:F2}・代走{tb.PinchRun:F2}");
        }
    }

    [Fact]
    public void OtherStyles_AreUnaffectedByTotalBaseballCoefficients()
    {
        var off = new EnemyAiCoefficients
        {
            TotalBaseballPinchHitInningEarlier = 0, TotalBaseballPinchHitCeilingRelax = 0, TotalBaseballPinchHitImprovementRelax = 0,
            TotalBaseballPinchRunInningEarlier = 0, TotalBaseballPinchRunSpeedCeilingRelax = 0, TotalBaseballPinchRunImprovementRelax = 0,
            TotalBaseballReliefTierBonus = 0,
        };
        foreach (var style in new[] { SchoolStyle.Standard, SchoolStyle.SmallBall, SchoolStyle.PowerHitting, SchoolStyle.DefensiveMinded, SchoolStyle.AceDependent })
        {
            var a = Measure(style);
            var b = Measure(style, off);
            Assert.True(a.Log == b.Log, $"{style} の采配が全員野球の係数で変わった");
        }
        // 全員野球は係数を0にすると型なしと同じ采配になる（係数以外に分岐が無い）。
        Assert.Equal(Measure(SchoolStyle.Standard).Log, Measure(SchoolStyle.TotalBaseball, off).Log);
    }
}
