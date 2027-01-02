using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using KokoSim.Engine.Core;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// インフィールドフライ（設計書14 P3-18・issue #3531）。0・1アウトの一二塁か満塁で、内野手が普通に捕れるフェアのフライは、
/// 捕っても落としても打者アウト。走者は押し出されない。
/// </summary>
public sealed class InfieldFlyTests
{
    private readonly ITestOutputHelper _out;
    public InfieldFlyTests(ITestOutputHelper output) => _out = output;

    private static readonly FieldGeometry Field = new();
    private static readonly FieldingCoefficients C = new();
    private static readonly FieldingCoefficients Clean = C with { ErrorBaseProb = 0, ErrorMinProb = 0, FlyErrorBaseProb = 0, FlyMixupBaseProb = 0 };
    private static readonly FieldingCoefficients AlwaysMixup = C with { FlyMixupBaseProb = 10.0, FlyMixupMaxProb = 1.0, FlyMixupInfieldMult = 1.0 };

    private static FieldingPlay Hit(double evKmh, double laDeg, double bearingDeg)
        => FieldingResolver.ResolveDetailed(new BattedBall { ExitVelocityMps = evKmh / 3.6, LaunchAngleDeg = laDeg, BearingDeg = bearingDeg },
            Field, new Aerodynamics(), BatterAttributes.LeagueAverage, Field.StandardAlignment(), Clean, new Xoshiro256Random(7));

    private static readonly FieldingPlay PopUp = Hit(95, 70, -12);

    private static bool Called(FieldingPlay p, bool first = true, bool second = true, int outs = 0) => InfieldFlyRule.Applies(p, first, second, outs, C);

    [Theory]
    [InlineData(true, true, 0, true)]
    [InlineData(true, true, 1, true)]
    [InlineData(true, true, 2, false)]    // 2アウト
    [InlineData(true, false, 0, false)]   // 一塁だけ・一三塁（三塁走者は条件に関係しない）
    [InlineData(false, true, 0, false)]   // 二塁だけ・二三塁
    [InlineData(false, false, 1, false)]
    public void CalledOnlyWithFirstAndSecondOccupied_AndFewerThanTwoOuts(bool first, bool second, int outs, bool expected)
    {
        Assert.True(PopUp is { Result: BattedBallResult.Out, Class: BattedBallClass.Fly } && PopUp.RangeM < 45, "前提: 内野フライ");
        Assert.Equal(expected, Called(PopUp, first, second, outs));
    }

    [Fact]
    public void NotCalled_ForLiners_Grounders_Fouls_AndOutfieldFlies()
    {
        Assert.True(Called(PopUp));
        Assert.False(Called(PopUp with { Class = BattedBallClass.Liner }));
        Assert.False(Called(PopUp with { FoulFly = true }));
        var grounder = Hit(110, -5, -20); var liner = Hit(140, 13, -20); var outfield = Hit(130, 45, 0); var foul = Hit(95, 70, -60);
        Assert.False(grounder.IsFly); Assert.False(Called(grounder));
        Assert.False(Called(liner));
        Assert.True(outfield is { IsFly: true, RangeM: > 60 }); Assert.False(Called(outfield));
        Assert.False(Called(foul));
    }

    /// <summary>内野手が15mを超えて走る打球と、滞空の短い打球は「普通の守備」に入らない。</summary>
    [Fact]
    public void OrdinaryEffort_IsDecidedByTimeAndDistance()
    {
        int called = 0, total = 0;
        for (var bearing = -40.0; bearing <= 40.0; bearing += 2.0)
            for (var la = 30.0; la <= 80.0; la += 2.5)
                for (var ev = 60.0; ev <= 130.0; ev += 5.0)
                {
                    var p = Hit(ev, la, bearing); total++;
                    if (!Called(p)) continue;
                    called++;
                    var id = $"{ev}km/h {la}° {bearing}°";
                    Assert.True(p.Result == BattedBallResult.Out && p.HangTimeSeconds >= C.InfieldFlyMinHangSeconds, id);
                    Assert.True(p.FielderRole is not (FieldPosition.LeftField or FieldPosition.CenterField or FieldPosition.RightField), $"{id}: 外野手の打球で宣告した");
                    var nearest = Field.StandardAlignment().Where(f => f.Position is not (FieldPosition.LeftField or FieldPosition.CenterField or FieldPosition.RightField))
                        .Min(f => Math.Sqrt(Math.Pow(f.Location.X - p.LandingX, 2) + Math.Pow(f.Location.Z - p.LandingZ, 2)));
                    Assert.True(nearest <= C.InfieldFlyMaxRunM + 1.5, $"{id}: いちばん近い内野手から{nearest:F1}m");
                    var at = InfieldFlyRule.CallAtSeconds(p, C);
                    Assert.True(at > p.HangTimeSeconds * 0.35 && at < p.HangTimeSeconds, $"{id}: 宣告 {at:F1}秒／滞空 {p.HangTimeSeconds:F1}秒");
                }
        _out.WriteLine($"{total}本中 {called}本");
        Assert.True(called > 200);
    }

    [Fact]
    public void Bunts_AreExcluded()
    {
        var pop = new AtBatResult(PlateAppearanceResult.InPlayOut, 1) { Play = PopUp };
        Assert.NotNull(InfieldFlyRule.Apply(pop, true, true, 0, C).Play!.InfieldFlyCallAtSeconds);
        var bunt = pop with { BuntOutcome = BuntResult.PopOut };
        Assert.Same(bunt, InfieldFlyRule.Apply(bunt, true, true, 0, C));
    }

    private static (GameResult Game, ulong Seed)[] Games(int n, Func<GameContext, GameContext> with, bool timelines = false)
    {
        var r = new (GameResult, ulong)[n];
        Parallel.For(0, n, g =>
        {
            var seed = 5000UL + (ulong)g; var rng = new Xoshiro256Random(seed);
            var a = StrengthTeamFactory.Create(30 + g % 31, "A", rng); var h = StrengthTeamFactory.Create(30 + g * 7 % 31, "H", rng);
            r[g] = (GameEngine.Play(a, h, with(new GameContext { CaptureTimelines = timelines }), rng), seed);
        });
        return r;
    }

    /// <summary>落ちても打者はアウト1つ・走者はそのまま・得点なし。記録は捕るはずだった野手の凡打で、失策は付かない。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Dropped_BatterIsOut_AndNobodyIsForced(bool mixup)
    {
        var fielding = mixup ? AlwaysMixup with { FlyErrorBaseProb = 0, ErrorMinProb = 0 } : C with { FlyMixupBaseProb = 0, FlyErrorBaseProb = 10.0, FlyErrorRoutineMarginSeconds = 100.0 };
        var seen = 0;
        foreach (var (game, seed) in Games(mixup ? 320 : 160, c => c with { Fielding = fielding }, timelines: true))
        {
            foreach (var e in game.Log.Where(e => e.InfieldFly == InfieldFlyCall.Dropped))
            {
                seen++;
                var id = $"seed{seed} {e.Inning}回 {e.BatterName}";
                Assert.True(e.BaseFirstBefore && e.BaseSecondBefore && e.OutsBefore < 2, id);
                Assert.Equal(PlateAppearanceResult.InPlayOut, e.Result);
                Assert.Equal((1, 0, 0), (e.OutsThisPa, e.RunsScored, e.Rbi));
                Assert.Equal((e.BaseFirstBefore, e.BaseSecondBefore, e.BaseThirdBefore), (e.BaseFirstAfter, e.BaseSecondAfter, e.BaseThirdAfter));
                Assert.Null(e.ErrorKind);
                Assert.Equal(mixup, e.MixupBy is not null);
                if (mixup) Assert.Equal(e.MixupBy, e.FieldedBy);   // 刺殺は捕るはずだった野手
                Assert.NotNull(e.FieldedBy);

                var t = e.Timeline!;
                var call = Assert.Single(t.Judgements, j => j.Kind == JudgementKind.InfieldFly);
                var batterOut = Assert.Single(t.Judgements, j => j.Kind == JudgementKind.Out);
                Assert.True(batterOut.Label == "打" && call.T < batterOut.T, id);
                Assert.DoesNotContain(t.Judgements, j => j.Kind is JudgementKind.Error or JudgementKind.Safe);
                Assert.Equal("インフィールドフライでアウト", t.Result);
                Assert.All(t.Runners.Where(r => r.Label != "打"), r => Assert.Equal(r.From, r.To));   // 走者は塁に付いたまま
            }
            // チームの失策は、記録に残った失策の数と合う（落とした宣告は数えない）
            Assert.Equal(game.Log.Count(e => e.Result == PlateAppearanceResult.ReachedOnError || e.ErrorKind == FieldingErrorKind.Fumble)
                         + game.Log.Sum(e => e.ThrowErrors.Count), game.AwayErrors + game.HomeErrors);
        }
        _out.WriteLine($"{seen}本");
        Assert.True(seen >= 5);
    }

    /// <summary>撮影の場面（scenarios.yaml の infield-fly-lab／infield-fly-drop-lab）で、最初の打席がその形になる。</summary>
    [Theory]
    [InlineData("infield-fly-lab", InfieldFlyCall.Caught)]
    [InlineData("infield-fly-drop-lab", InfieldFlyCall.Dropped)]
    public void CaptureScenarios_StartWithTheCall(string id, InfieldFlyCall expected)
    {
        Assert.True(KokoSim.Config.DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet(id, out var def), id + " が無い");
        var built = ScenarioBuilder.Build(def, new GameContext(), 1UL);
        var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
        Assert.True(ForcedOutcomes.TryParse(def.Force, out var force));
        prog.ForceNext(force);
        while (prog.PlayLog.Count == 0 && prog.AdvancePitch() != AdvancePitchResult.Finished) { }
        Assert.Equal(expected, prog.PlayLog[0].InfieldFly);
    }

    /// <summary>捕れば普通のフライと同じ＝お見合いも落球も無ければ、ルールが有っても無くても試合は1打席も変わらない。宣告は約8試合に1回。</summary>
    [Fact]
    public void Caught_ChangesNothing_AndTheCallComesAboutOnceInEightGames()
    {
        const int n = 1500;
        var on = Games(n, c => c with { Fielding = Clean });
        var off = Games(n, c => c with { Fielding = Clean with { InfieldFlyMinHangSeconds = 99 } });
        var calls = 0;
        for (var i = 0; i < n; i++)
        {
            Assert.Equal(off[i].Game.Log.Select(e => (e.BatterName, e.Result, e.RunsScored, e.OutsThisPa, e.FieldedBy)),
                on[i].Game.Log.Select(e => (e.BatterName, e.Result, e.RunsScored, e.OutsThisPa, e.FieldedBy)));
            Assert.DoesNotContain(off[i].Game.Log, e => e.InfieldFly != InfieldFlyCall.None);
            calls += on[i].Game.Log.Count(e => e.InfieldFly == InfieldFlyCall.Caught);
        }
        _out.WriteLine($"{n}試合で {calls}回（{(double)n / calls:F1}試合に1回）");
        Assert.InRange((double)n / calls, 6.5, 11.0);
    }
}
