using System;
using System.Linq;
using KokoSim.Config;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;

using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using Xunit;

namespace KokoSim.Engine.Tests.Debugging;

/// <summary>
/// 撮影用の場面（data/debug/scenarios.yaml）が、<b>最初の1打席で狙いの結果を出す</b>こと（issue #2994）。
/// 係数や選手の生成が変わって結果がずれたら赤くなる→シードを選び直す。
/// 見張る場面: home-tag-out-lab・if-grounder-1b-cover-lab・if-errant-toss-cover-lab・safety-pop-lab・fb-stretch-lab・fb-stretch-runner-lab・p-fly-lab・p-fly-lab-fast・dropped-third-strike-ai-lab。
/// </summary>
public sealed class CaptureScenarioFirstPlayTests
{
    private static ScenarioDefinition Def(string id)
    {
        Assert.True(DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet(id, out var def), id + " が無い");
        return def;
    }

    private static (MatchProgression Prog, PlayTimeline? Tl) FirstPlay(ScenarioDefinition def, ulong teamBase)
    {
        var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true, CapturePitches = true }, teamBase);
        var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
        Assert.True(prog.Advance(), "最初の打席が確定しない");
        return (prog, prog.PlayLog[^1].Timeline);
    }

    private static double PitcherSpeed(PlayTimeline tl)
    {
        var fs = tl.FielderStarts![FieldPosition.Pitcher];
        var m = tl.Moves.First(f => f.Role == FieldPosition.Pitcher);
        return Math.Sqrt((m.To.X - fs.X) * (m.To.X - fs.X) + (m.To.Z - fs.Z) * (m.To.Z - fs.Z)) / (m.T1 - m.T0);
    }

    [Fact]
    public void HomeTagOut_FirstPlateAppearance_IsASingleThrownDirectlyHomeForAnOut()
    {
        var def = Def("home-tag-out-lab");
        var (prog, tl) = FirstPlay(def, ScenarioBuilder.DeclaredSeedTeamBase);
        Assert.Contains("ヒット", tl!.Result);
        var throws = tl.Ball.Where(b => b.Kind == BallSegmentKind.Throw).ToList();
        Assert.Single(throws);
        Assert.Equal("home", throws[0].ToBase);
        Assert.Contains(tl.Runners, r => r.Label.StartsWith("走") && r.OutAtEnd);

        // 場面の force: Single でも、最初の打席は単打（撮影レシピは force: None で自然な打席を撮る）
        var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true, CapturePitches = true }, ScenarioBuilder.DeclaredSeedTeamBase);
        var forced = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
        forced.ForceNext(def.ResolveForce());
        Assert.True(forced.Advance());
        Assert.Equal(PlateAppearanceResult.Single, forced.PlayLog[^1].Result);
    }

    /// <summary>初球のセーフティバントを打ち上げ、捕手が捕る（issue #3605）。撮影レシピと同じく、毎球セーフティの指示を出す。</summary>
    [Fact]
    public void SafetyPop_FirstPitch_IsPoppedUpToTheCatcher()
    {
        var built = ScenarioBuilder.Build(Def("safety-pop-lab"), new GameContext { CaptureTimelines = true, CapturePitches = true }, ScenarioBuilder.DeclaredSeedTeamBase);
        var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
        for (var i = 0; i < 2 && prog.PlayLog.Count == 0; i++)
        {
            prog.SetPitchBattingOverride(true, KokoSim.Engine.Match.Tactics.PitchBattingOverride.SafetyBunt);
            prog.AdvancePitch();
        }
        var e = Assert.Single(prog.PlayLog);
        Assert.Equal((1, "小フライ"), (e.Pitches, e.Timeline!.Result));

        // 3m まで上がる球は、自由落下の秒で描く（判定の0.55秒だと実際の倍の速さになる）。捕手は見上げてから走り、球と同時に着く
        var fly = Assert.Single(e.Timeline.Ball, b => b.Kind == BallSegmentKind.Flight);
        Assert.InRange(fly.T1 - fly.T0, 1.0, 1.3);
        var run = Assert.Single(e.Timeline.Moves, m => m.Role == FieldPosition.Catcher);
        Assert.InRange(run.T0 - fly.T0, 0.2, 0.5);
        Assert.Equal(fly.T1, run.T1, 6);
    }

    /// <summary>一塁手の送球がそれ、カバーの投手が拾い直してアウト（issue #3602）。球が届くとき、投手はもう一塁に着いている。</summary>
    [Fact]
    public void ErrantTossToTheCoverer_FirstPlateAppearance_IsPickedUpByThePitcherWhoIsAlreadyThere()
    {
        var (prog, tl) = FirstPlay(Def("if-errant-toss-cover-lab"), ScenarioBuilder.DeclaredSeedTeamBase);
        Assert.True(prog.PlayLog[^1].ThrowRecovered, "送球がそれて拾い直した打席でない（シードを選び直す）");
        var thrown = Assert.Single(tl!.Ball, b => b.Kind == BallSegmentKind.Throw);
        Assert.Equal(FieldPosition.FirstBase, thrown.FromRole);
        var carry = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Carry);
        Assert.Equal(FieldPosition.Pitcher, carry.FromRole);
        var cover = tl.Moves.Where(m => m.Role == FieldPosition.Pitcher && m.Task == FielderTask.CoverBase).OrderBy(m => m.T1).First();
        Assert.True(cover.T1 <= thrown.T1, $"投手が一塁に着くのは {cover.T1:F2}s、送球が届くのは {thrown.T1:F2}s");
    }

    [Fact]
    public void FirstBaseCover_FirstPlateAppearance_IsAFirstBaseGrounderToThePitcher()
    {
        var (_, tl) = FirstPlay(Def("if-grounder-1b-cover-lab"), ScenarioBuilder.DeclaredSeedTeamBase);
        Assert.Contains("ファーストゴロ", tl!.Result);
        var t = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Throw);
        Assert.Equal(FieldPosition.FirstBase, t.FromRole);
        Assert.Equal(FieldPosition.Pitcher, t.ToRole);
        Assert.Contains(tl.Moves, m => m.Role == FieldPosition.Pitcher && m.Task == FielderTask.CoverBase);
    }

    /// <summary>一塁手が送球を受ける場面（design-18 §4.5-㉚）: 送球が一塁で終わり、二塁走者は三塁に残る。</summary>
    [Theory]
    [InlineData("fb-stretch-lab", "ショートゴロ", false)]
    [InlineData("fb-stretch-runner-lab", "セカンドゴロ", true)]
    public void FirstBaseStretch_FirstPlateAppearance_EndsWithTheThrowToFirst(string id, string expected, bool runnerOnThird)
    {
        var (_, tl) = FirstPlay(Def(id), 1UL);
        Assert.Contains(expected, tl!.Result);
        var last = tl.Ball[^1];
        Assert.Equal(BallSegmentKind.Throw, last.Kind);
        Assert.Equal(FieldPosition.FirstBase, last.ToRole);
        Assert.Equal(runnerOnThird, tl.Runners.Any(r => r.Label != "打" && !r.OutAtEnd && r.To.X < -15));
    }

    [Theory]
    [InlineData("p-fly-lab")]
    [InlineData("p-fly-lab-fast")]
    public void PitcherFly_FirstPlateAppearance_IsAPitcherFlyOnTheFirstPitch(string id)
    {
        var (prog, tl) = FirstPlay(Def(id), ScenarioBuilder.DeclaredSeedTeamBase);
        Assert.Contains("ピッチャーフライ", tl!.Result);
        Assert.Equal(1, prog.PlayLog[^1].Pitches);
    }

    [Fact]
    public void PitcherFlyFast_PitcherClosesInFasterThanTheNormalScene()
    {
        var slow = FirstPlay(Def("p-fly-lab"), ScenarioBuilder.DeclaredSeedTeamBase).Tl!;
        var fast = FirstPlay(Def("p-fly-lab-fast"), ScenarioBuilder.DeclaredSeedTeamBase).Tl!;
        Assert.True(PitcherSpeed(fast) > PitcherSpeed(slow), "p-fly-lab-fast の寄りが p-fly-lab より速くない");
    }

    [Fact]
    public void DroppedThirdStrike_FirstPlateAppearance_IsALowSwingingStrikeoutOnTheFirstPitch()
    {
        var def = Def("dropped-third-strike-ai-lab");
        var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true, CapturePitches = true }, ScenarioBuilder.DeclaredSeedTeamBase);
        var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
        prog.ForceNext(def.ResolveForce());
        Assert.True(prog.Advance());
        var e = prog.PlayLog[^1];
        Assert.Equal(PlateAppearanceResult.Strikeout, e.Result);
        Assert.Equal(1, e.Pitches);
        var last = e.PitchLog![^1];
        Assert.Equal(PitchKind.SwingingStrike, last.Kind);
        Assert.True(last.LocationY < 0.6, $"低めでない（LocationY={last.LocationY:F2}）");
    }
}
