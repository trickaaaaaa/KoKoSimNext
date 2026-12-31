using System;
using System.Linq;
using KokoSim.Config;
using KokoSim.Engine.Core;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// エンドラン・盗塁のサインで走っていた走者は、ヒットのときに早く出た分だけ先の塁へ行きやすい（オーナー決定 2026-12-31・設計書12 §4.7.4）。
/// 以前は、走っていた事実が安打の進塁に入っておらず、エンドランは向いた選手で出しても損だった。
/// </summary>
public sealed class EarlyStartOnSignsTests
{
    private const double ContactAt = 0.85;

    private static PlayLogEntry FirstPlay(ScenarioDefinition def, Action<MatchProgression>? sign)
    {
        var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true, CapturePitches = true }, 1UL);
        var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
        for (var i = 0; i < 40 && prog.PlayLog.Count == 0; i++) { sign?.Invoke(prog); prog.AdvancePitch(); }
        return prog.PlayLog[0];
    }

    private static ScenarioDefinition Scenario(string id)
    {
        Assert.True(DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet(id, out var def), id + " が無い");
        return def;
    }

    private static double Length(RunnerLeg l) => Math.Sqrt(Math.Pow(l.To.X - l.From.X, 2) + Math.Pow(l.To.Z - l.From.Z, 2));
    private static double StartOf(PlayLogEntry e) => e.Timeline!.Runners.First(l => l.Label == "走1" && Length(l) > 5.0).T0;

    [Theory]
    [InlineData("endrun-single-lab", PlateAppearanceResult.Single, -19.4, 19.4)]
    [InlineData("endrun-double-lab", PlateAppearanceResult.Double, 0.0, 0.0)]
    public void Endrun_RunnerIsOnTheWayAtContact_AndTakesAnExtraBase(string id, PlateAppearanceResult result, double x, double z)
    {
        var e = FirstPlay(Scenario(id), p => p.SetOffensiveSign(true, OffensiveSign.HitAndRun));
        Assert.Equal(result, e.Result);
        Assert.Equal(1, e.Pitches);
        Assert.InRange(StartOf(e), 0.0, ContactAt - 0.3);
        var last = e.Timeline!.Runners.Last(l => l.Label == "走1");
        Assert.False(last.OutAtEnd);
        Assert.InRange(Math.Sqrt(Math.Pow(last.To.X - x, 2) + Math.Pow(last.To.Z - z, 2)), 0.0, 1.5);
    }

    /// <summary>サインを出さない安打では、走者は打ってから走り出す。盗塁は、2ストライクで走らせて打った球で早く出る。</summary>
    [Fact]
    public void Steal_WithTwoStrikes_IsEarlyToo_ButNoSignIsNot()
    {
        var def = Scenario("endrun-single-lab") with { Strikes = 2 };
        int plain = 0, steal = 0;
        for (var seed = 1UL; seed <= 400 && (plain < 8 || steal < 8); seed++)
        {
            var none = FirstPlay(def with { Seed = seed }, null);
            if (none.Result == PlateAppearanceResult.Single && none.Timeline is not null) { plain++; Assert.True(StartOf(none) >= ContactAt, $"種{seed}: サイン無しで {StartOf(none):F2}秒に走り出した"); }
            var run = FirstPlay(def with { Seed = seed }, p => p.SetStealAttempt(true, StartType.Normal));
            if (run is { Result: PlateAppearanceResult.Single, Pitches: 1, Timeline: not null }) { steal++; Assert.True(StartOf(run) < ContactAt - 0.3, $"種{seed}: 走っていたのに {StartOf(run):F2}秒に走り出した"); }
        }
        Assert.True(plain >= 8 && steal >= 8, $"サイン無し {plain}・盗塁 {steal}");
    }

    /// <summary>早く出た分が効くのは安打と失策だけ。ゴロ・フライのアウトの解決は1ビットも変わらない。</summary>
    [Fact]
    public void Outs_AreNotChanged()
    {
        var c = new BaserunningCoefficients(); var field = new FieldGeometry();
        var home = new HomePlayContext(field, new HomePlaySituation(new Vector3D(8, 0, 34), 1.6, new Player().ToFielder().ThrowSpeedMps),
            new TacticsCoefficients(), 0.5, DefenseDepth.Normal, IsFly: false);
        for (var seed = 1UL; seed <= 200; seed++)
        {
            (int, int, string) Run(PitchStartRunners started)
            {
                Player r1 = new() { Name = "一" }, r2 = new() { Name = "二" };
                var r = BaserunningModel.ApplyDetailed(new BaseState { First = r1, Second = r2 }, PlateAppearanceResult.InPlayOut, new Player { Name = "打" }, 0, c,
                    new Xoshiro256Random(seed), collectMoves: true, home, StartType.Contact, r2Contact: true, pitchStart: started);
                return (r.Runs, r.ExtraOuts, string.Join(" ", r.Moves.Select(m => $"{m.Runner.Name}{m.FromBase}{m.ToBase}{m.Out}{m.ExtraStartDelaySeconds:F6}")));
            }
            Assert.Equal(Run(default), Run(FullCountStart.WithSigns(default, true, true, false, 0.0)));
        }
    }
}
