using KokoSim.Config;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using Xunit;

namespace KokoSim.Engine.Tests.Debugging;

/// <summary>
/// 弱いゴロの撮影用の場面（issue #2453・data/debug/scenarios.yaml の soft-grounder-*-lab）が、最初の1打席でその打球を出すこと。
/// 係数を変えて打球が動いたら赤くなる→種を選び直す。
/// </summary>
public sealed class SoftGrounderScenarioTests
{
    [Theory]
    [InlineData("soft-grounder-hole-lab", PlateAppearanceResult.Single, FieldPosition.LeftField)]
    [InlineData("soft-grounder-middle-lab", PlateAppearanceResult.Single, FieldPosition.CenterField)]
    [InlineData("soft-grounder-deep-lab", PlateAppearanceResult.Single, FieldPosition.Shortstop)]
    [InlineData("soft-grounder-routine-lab", PlateAppearanceResult.InPlayOut, FieldPosition.Shortstop)]
    public void FirstPitch_IsASoftGrounder(string id, PlateAppearanceResult result, FieldPosition fieldedBy)
    {
        Assert.True(DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet(id, out var def), $"{id} が無い");
        var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true, CapturePitches = true }, 1UL);
        var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
        Assert.True(prog.Advance(), "最初の打席が確定しない");

        var play = prog.PlayLog[^1];
        var ball = Assert.Single(play.PitchLog!).BattedBall!;
        Assert.InRange(ball.ExitVelocityKmh, 75.0, 110.0);
        Assert.True(play.BattedClass is BattedBallClass.Grounder or BattedBallClass.Bouncer, $"ゴロでない（{play.BattedClass}）");
        Assert.Equal(result, play.Result);
        Assert.Equal(fieldedBy, play.FieldedBy);
    }

    /// <summary>
    /// 弱いゴロが三塁手の前を通って後ろの遊撃手が捕るとき、三塁手も球を追い、届かずに手前で見送る（2027-01-02）。前は構えたまま一歩も動かなかった。
    /// </summary>
    [Fact]
    public void ThirdBasemanGoesForTheBallThatPassesInFrontOfHim()
    {
        Assert.True(DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet("soft-grounder-deep-lab", out var def));
        var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true, CapturePitches = true }, 1UL);
        var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
        Assert.True(prog.Advance());
        var tl = prog.PlayLog[^1].Timeline!;

        var chase = Assert.Single(tl.Moves, m => m.Role == FieldPosition.ThirdBase && m.Task == FielderTask.Chase);
        var field = Assert.Single(tl.Moves, m => m.Role == FieldPosition.Shortstop && m.Task == FielderTask.FieldBall);
        var gap = System.Math.Sqrt(System.Math.Pow(chase.To.X - field.To.X, 2) + System.Math.Pow(chase.To.Z - field.To.Z, 2));
        Assert.True(gap >= 2.0, $"三塁手が遊撃手に近づきすぎる（{gap:F1}m）");

        // 球が三塁手の止まる所の横を通るとき、三塁手はまだ走っている＝先に着いて待っていない。
        var roll = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Roll);
        var (dx, dz) = (roll.To.X - roll.From.X, roll.To.Z - roll.From.Z);
        var u = ((chase.To.X - roll.From.X) * dx + (chase.To.Z - roll.From.Z) * dz) / (dx * dx + dz * dz);
        Assert.InRange(u, 0.5, 1.0);
        Assert.True(chase.T1 > roll.T0 + u * (roll.T1 - roll.T0), "三塁手が球より先に着いている");
    }
}
