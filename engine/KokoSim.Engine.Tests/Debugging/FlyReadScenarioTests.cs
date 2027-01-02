using System.Linq;
using KokoSim.Config;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using Xunit;

namespace KokoSim.Engine.Tests.Debugging;

/// <summary>
/// フライの読み（issue #1130）の絵を撮るシナリオ（data/debug/scenarios.yaml の flyread-*）が、最初の打席で
/// 宣言どおりの場面になること。強制発動は使わず自然な解決をシードで固定している（打球の軌道が要る）。
/// 係数変更で結果が動いたら、このテストが赤くなる→シードを選び直す。
/// </summary>
public sealed class FlyReadScenarioTests
{
    private static MatchProgression Start(string id)
    {
        Assert.True(DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet(id, out var def), id + " が無い");
        Assert.Null(def.Force);
        var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true, CapturePitches = true }, 1UL);
        var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
        Assert.True(prog.Advance(), "最初の打席が確定しない");
        return prog;
    }

    [Fact]
    public void Halfway_RunnerOnFirstWaitsThenRunsOnTheHit()
    {
        var prog = Start("flyread-halfway-lab");
        var e = prog.PlayLog[^1];
        Assert.True(e.Result is PlateAppearanceResult.Single or PlateAppearanceResult.Double, $"安打でない: {e.Result}");
        var r1 = e.Timeline!.Runners.Where(l => l.Label == "走1").ToList();
        Assert.Contains(r1, l => l.From == l.To && l.T1 - l.T0 > 0.5 && l.T0 > 1.2); // ハーフウェーで止まって待つ
        Assert.DoesNotContain(r1, l => l.OutAtEnd);
    }

    [Fact]
    public void OutfieldForce_RunnerOnFirstIsForcedAtSecond_AndTheBatterGetsNoHit()
    {
        var prog = Start("flyread-force-lab");
        var e = prog.PlayLog[^1];
        Assert.Equal(PlateAppearanceResult.InPlayOut, e.Result);
        Assert.True(e.BattedIsFly);
        Assert.EndsWith("ゴロ", e.Timeline!.Result);
        Assert.Contains(e.Timeline.Runners, l => l.Label == "走1" && l.OutAtEnd);
        Assert.True(e.BaseFirstAfter, "打者は野選で一塁に残る");
        Assert.False(e.BaseSecondAfter);
    }

    /// <summary>塁上の走者（札「走1」）が打った後に元の塁を離れて止まっていた秒。走らずに塁に居た分は数えない。</summary>
    private static double StandsOffBase(PlayTimeline t)
    {
        var legs = t.Runners.Where(r => r.Label == "走1").OrderBy(r => r.T0).ToList(); var b = legs[0].From;
        return legs.Where(r => r.From == r.To && r.T0 > 1.0 && System.Math.Abs(r.From.X - b.X) + System.Math.Abs(r.From.Z - b.Z) is > 2.5 and < 18).Sum(r => r.T1 - r.T0);
    }

    /// <summary>走者は落ちるかどうかを知らない（issue #3677）: ポテンヒットでは見て待つので、二塁から還れず三塁で止まる。</summary>
    [Fact]
    public void Blooper_RunnerOnSecondWatches_AndStopsAtThird()
    {
        var e = Start("runner-read-blooper-lab").PlayLog[^1];
        Assert.Equal(PlateAppearanceResult.Single, e.Result);
        Assert.True(StandsOffBase(e.Timeline!) > 0.5, "リードした所で見ていない");
        Assert.True(e.BaseThirdAfter && e.RunsScored == 0);
    }

    /// <summary>外野手の頭を大きく越す当たりは、打った瞬間に落ちると分かる: 止まらずに還る。</summary>
    [Fact]
    public void OverTheHead_RunnerOnSecondGoesAtOnce_AndScores()
    {
        var e = Start("runner-read-overhead-lab").PlayLog[^1];
        Assert.Equal(PlateAppearanceResult.Double, e.Result);
        Assert.Equal(0.0, StandsOffBase(e.Timeline!));
        Assert.Equal(1, e.RunsScored);
    }

    /// <summary>捕られると分かったら、捕る前から戻り始める（戻る区間が、小走りと捕球後の2つに分かれる）。</summary>
    [Fact]
    public void CaughtFly_RunnerStartsBackBeforeTheCatch()
    {
        var e = Start("runner-read-caught-lab").PlayLog[^1];
        Assert.Equal((PlateAppearanceResult.InPlayOut, 1), (e.Result, e.OutsThisPa));
        var caughtAt = e.Timeline!.Ball.First(b => b.Kind == BallSegmentKind.Flight).T1;
        Assert.Contains(e.Timeline.Runners, r => r.Label == "走1" && r.Returning && r.T0 < caughtAt - 0.1);
        Assert.True(e.BaseFirstAfter);
    }
}
