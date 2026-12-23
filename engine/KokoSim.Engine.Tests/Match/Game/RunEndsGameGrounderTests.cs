using System;
using System.Linq;
using System.Threading.Tasks;
using KokoSim.Engine.Core;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 三塁走者が還ると負けが決まる場面（規定最終回以降の裏・同点・2アウト未満）の内野ゴロ（issue #2435）。
/// 守備隊形と学校の強さによらず、まず本塁で勝負する。
/// </summary>
public sealed class RunEndsGameGrounderTests
{
    private static readonly BaserunningCoefficients C = new();
    private static readonly FieldGeometry Field = new();
    private readonly ITestOutputHelper _out;
    public RunEndsGameGrounderTests(ITestOutputHelper output) => _out = output;

    private static HomePlayContext Grounder(
        bool runEndsGame, DefenseDepth depth, FieldPosition role, double x, double z, double fieldedAt = 1.5, double batterToFirst = 4.3)
        => new(Field,
            new HomePlaySituation(new Vector3D(x, 0, z), fieldedAt, new Player { ArmStrength = 55 }.ToFielder().ThrowSpeedMps),
            new TacticsCoefficients(), 0.5, depth, IsFly: false, BatterToFirstSeconds: batterToFirst,
            FielderRole: role, RunEndsGame: runEndsGame);

    private static (int Runs, int ExtraOuts, bool BatterSafe, System.Collections.Generic.IReadOnlyList<RunnerMove> Moves, BaseState Bases) Play(
        HomePlayContext home, int outs, IRandomSource rng, bool loaded = true, int speed = 50)
    {
        var bases = new BaseState
        {
            First = new Player { Speed = speed, Baserunning = speed },
            Second = loaded ? new Player { Speed = speed, Baserunning = speed } : null,
            Third = new Player { Speed = speed, Baserunning = speed },
        };
        var (runs, extra, _, safe, _, moves) = BaserunningModel.ApplyDetailed(
            bases, PlateAppearanceResult.InPlayOut, new Player { Speed = 50 }, outs, C, rng, collectMoves: true, home);
        return (runs, extra, safe, moves, bases);
    }

    [Theory]
    [InlineData(DefenseDepth.Normal, FieldPosition.Shortstop, -9, 34)]
    [InlineData(DefenseDepth.Deep, FieldPosition.SecondBase, 9, 36)]
    [InlineData(DefenseDepth.In, FieldPosition.ThirdBase, -17, 22)]
    [InlineData(DefenseDepth.Normal, FieldPosition.FirstBase, 18, 24)]
    public void NoOuts_BasesLoaded_AlwaysContestsHome(DefenseDepth depth, FieldPosition role, double x, double z)
    {
        var rng = new Xoshiro256Random(2435);
        int outAtHome = 0, safe = 0;
        for (var i = 0; i < 400; i++)
        {
            var r = Play(Grounder(true, depth, role, x, z), outs: 0, rng);
            Assert.DoesNotContain(r.Moves, m => m.Out && m.ToBase is 2 or 3);   // 二塁・三塁の封殺を先に取らない
            var lead = Assert.Single(r.Moves, m => m.FromBase == 3);
            if (lead.Out) { outAtHome++; Assert.Equal(0, r.Runs); Assert.True(lead.Force); }
            else { safe++; Assert.True(r.Runs >= 1); Assert.True(r.BatterSafe, "本塁へ投げたのに打者が一塁でアウトになっている"); }
        }
        Assert.True(outAtHome > 0, "本塁で一度も刺せない");
        _out.WriteLine($"{depth} {role}: 本塁アウト {outAtHome} / 生還 {safe}");
    }

    [Fact]
    public void NoOuts_BasesLoaded_InfieldIn_NotWalkOff_HomeSafeKeepsBatterOnFirst()
    {
        // issue #2566: サヨナラでない満塁・内野前進で本塁セーフのとき、投げていない一塁で打者がアウトにならない。
        var rng = new Xoshiro256Random(2566);
        int safe = 0;
        for (var i = 0; i < 600; i++)
        {
            var r = Play(Grounder(false, DefenseDepth.In, FieldPosition.ThirdBase, -17, 22), outs: 0, rng);
            var lead = r.Moves.FirstOrDefault(m => m.FromBase == 3);
            if (lead is null || lead.Out) continue;
            if (r.Moves.Any(m => m.WildThrowBy is not null)) continue;
            safe++;
            Assert.True(r.BatterSafe, "本塁へ投げたのに打者が一塁でアウトになっている");
            Assert.Equal(0, r.ExtraOuts);
            Assert.NotNull(r.Bases.First);
        }
        Assert.True(safe > 0, "本塁セーフが一度も出ない");
    }

    [Fact]
    public void NoOuts_FirstAndThird_NeverTakesTheLeadForceInstead()
    {
        var rng = new Xoshiro256Random(24351);
        for (var i = 0; i < 400; i++)
        {
            var r = Play(Grounder(true, DefenseDepth.Normal, FieldPosition.Shortstop, -9, 34), outs: 0, rng, loaded: false);
            Assert.DoesNotContain(r.Moves, m => m.Out && m.ToBase == 2);
            if (r.Runs > 0) Assert.True(r.Moves.Single(m => m.FromBase == 3) is { Out: false });
        }
    }

    [Fact]
    public void OneOut_EasyDoublePlay_EndsTheInningWithoutARun()
    {
        // 二塁のすぐ横の速いゴロ・足の遅い打者＝併殺がほぼ確実。走者は速い＝本塁は際どい。
        var rng = new Xoshiro256Random(24352);
        int dp = 0, n = 600;
        for (var i = 0; i < n; i++)
        {
            var r = Play(Grounder(true, DefenseDepth.Normal, FieldPosition.Shortstop, -4, 37, fieldedAt: 1.2, batterToFirst: 5.0), outs: 1, rng, speed: 80);
            if (1 + r.ExtraOuts + (r.BatterSafe ? 0 : 1) < 3) continue;
            dp++;
            Assert.Equal(0, r.Runs);
        }
        Assert.True(dp > n * 0.8, $"確実な併殺を取っていない（{dp}/{n}）");
    }

    [Fact]
    public void OneOut_DoublePlayUnlikely_GoesHome_AndNeverSettlesForTheLeadForce()
    {
        // 打者が速く転送が間に合わない＝併殺は見込み薄。封殺だけ取って負ける形にしない。
        var rng = new Xoshiro256Random(24353);
        for (var i = 0; i < 400; i++)
        {
            var r = Play(Grounder(true, DefenseDepth.Normal, FieldPosition.Shortstop, -9, 30, batterToFirst: 3.7), outs: 1, rng);
            Assert.DoesNotContain(r.Moves, m => m.ForceOnly);
            Assert.DoesNotContain(r.Moves, m => m.Out && m.ToBase == 2);
            Assert.Single(r.Moves, m => m.FromBase == 3);
        }
    }

    /// <summary>実試合: 9回裏同点・無死満塁から最初の打席。学校の強さ・采配能力によらず本塁へ投げ、サヨナラが減る。</summary>
    [Theory]
    [InlineData(30, 2)]
    [InlineData(90, 6)]
    public void InGames_NoOutsBasesLoaded_InfieldGroundersGoHome(int sense, int tierRank)
    {
        var m = Measure(9, isTop: false, scoreHome: 0, outs: 0, sense, tierRank, loaded: true, games: 3000);
        _out.WriteLine(m.ToString());
        Assert.True(m.Grounders > 200, $"標本不足 {m}");
        Assert.Equal(0, m.ForceAtSecondOrThird);
        Assert.True(m.Scored < m.Grounders * 0.70, $"まだ生還が多い {m}");
    }

    /// <summary>1点で負けが決まらない場面は、印が立たない＝送球先はこれまでどおり（二塁・三塁への封殺が出る）。</summary>
    [Theory]
    [InlineData(8, false, 0)]   // 8回裏・同点
    [InlineData(9, true, 0)]    // 9回表・同点
    [InlineData(9, false, -1)]  // 9回裏・後攻が1点を追う
    public void OtherSituations_KeepTheUsualThrows(int inning, bool isTop, int scoreHome)
    {
        var m = Measure(inning, isTop, scoreHome, outs: 0, 50, 4, loaded: true, games: 1500);
        _out.WriteLine(m.ToString());
        Assert.True(m.ForceAtSecondOrThird > 0, $"送球先が変わっている {m}");
    }

    internal sealed record Tally(int Grounders, int ForceAtSecondOrThird, int Scored);

    internal static Tally Measure(int inning, bool isTop, int scoreHome, int outs, int sense, int tierRank, bool loaded, int games)
    {
        var acc = new (int G, int F, int S)[games];
        Parallel.For(0, games, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
        {
            var rng = new Xoshiro256Random(24354UL + (ulong)i);
            var brain = new AiTacticsBrain(new AiProfile(sense, tierRank, SchoolStyle.Standard));
            var away = StrengthTeamFactory.Create(55, "A", rng) with { Tactics = brain };
            var home = StrengthTeamFactory.Create(55, "B", rng) with { Tactics = brain };
            var prog = new MatchProgression(away, home, new GameContext { CaptureTimelines = true }, 1UL + (ulong)i, new ScenarioStart
            {
                Inning = inning, IsTop = isTop, Outs = outs, OnFirst = true, OnSecond = loaded, OnThird = true,
                AwayScore = 3, HomeScore = 3 + scoreHome,
            });
            while (prog.AdvancePitch() == AdvancePitchResult.Pitch) { }
            if (prog.PlayLog.FirstOrDefault() is not { } e) return;
            if (e.Result != PlateAppearanceResult.InPlayOut || e.BattedIsFly || e.IsSacBunt
                || e.FieldedBy is not { } f || f is FieldPosition.LeftField or FieldPosition.CenterField or FieldPosition.RightField) return;
            acc[i] = (1, OutAtSecondOrThird(e.Timeline!) ? 1 : 0,
                (isTop ? prog.AwayScore > 3 : prog.HomeScore > 3 + scoreHome) ? 1 : 0);
        });
        return new Tally(acc.Sum(a => a.G), acc.Sum(a => a.F), acc.Sum(a => a.S));
    }

    private static bool OutAtSecondOrThird(Engine.Match.Timeline.PlayTimeline tl)
        => tl.Runners.Any(r => r.OutAtEnd && r.Label != "打"
            && (Near(r.To, Field.SecondBase) || Near(r.To, Field.ThirdBase)));

    private static bool Near(Engine.Match.Timeline.TimelinePoint p, Vector3D b)
        => Math.Abs(p.X - b.X) + Math.Abs(p.Z - b.Z) < 1.0;
}
