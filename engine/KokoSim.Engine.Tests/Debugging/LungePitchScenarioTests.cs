using System.Linq;
using KokoSim.Config;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline.Playback;
using Xunit;

namespace KokoSim.Engine.Tests.Debugging;

/// <summary>
/// 前へ出されて膝をつくスイングを撮る場面（issue #3636・#3637・data/debug/scenarios.yaml の lunge-*-lab）が、<b>1番打者の2球目</b>で
/// その条件（前の球より12km/h以上遅い球を、低めか外で振る・design-18 §4.5-55）に当てはまるか。崩れたらシードを選び直す。
/// 打球の本当の初速が、対決ビューの読む再生データ（<see cref="PlaybackPlay.ExitSpeedKmh"/>）まで届くことも、実際の試合で見る。
/// </summary>
public sealed class LungePitchScenarioTests
{
    private const double SlowerKmh = 12.0, LowM = 0.65, OutsideM = 0.10, WeakKmh = 110.0;

    private static (PlayLogEntry Entry, PitchRecord Pitch, GameContext Ctx) SecondPitch(string id)
    {
        Assert.True(DebugScenarioLoader.LoadFromRepoOrEmpty().TryGet(id, out var def), $"{id} が無い");
        Assert.Null(def.Force);
        var built = ScenarioBuilder.Build(def, new GameContext { CaptureTimelines = true, CapturePitches = true }, 1UL);
        var prog = new MatchProgression(built.Away, built.Home, built.Ctx, built.Seed, built.Start);
        Assert.True(prog.Advance(), "最初の打席が確定しない");
        var entry = prog.PlayLog[0]; var log = entry.PitchLog!; var pitch = log[1];
        Assert.True(log[0].VelocityKmh - pitch.VelocityKmh >= SlowerKmh, $"前の球との差 {log[0].VelocityKmh - pitch.VelocityKmh:F1}km/h");
        Assert.True(pitch.LocationY < LowM || (pitch.LocationY <= 0.95 && pitch.LocationX > OutsideM), $"コース ({pitch.LocationX:F2}, {pitch.LocationY:F2})");
        return (entry, pitch, built.Ctx);
    }

    [Theory]
    [InlineData("lunge-miss-lab", PitchKind.SwingingStrike, FoulViewKind.None)]
    [InlineData("lunge-foul-lab", PitchKind.Foul, FoulViewKind.None)]
    [InlineData("lunge-chased-foul-lab", PitchKind.Foul, FoulViewKind.ChasedFly)]
    public void TheAtBatGoesOnAfterTheLunge(string id, PitchKind kind, FoulViewKind view)
    {
        var (entry, pitch, ctx) = SecondPitch(id);
        Assert.Equal(kind, pitch.Kind);
        Assert.True(entry.PitchLog!.Count > 2, "打席が続かない");
        if (kind != PitchKind.Foul) return;
        var foul = PitchTokenFactory.From(pitch, ctx, false, false, false).FoulFlight!;
        Assert.Equal(view, foul.FoulView);
        Assert.InRange(foul.ExitSpeedKmh!.Value, 1.0, WeakKmh);
    }

    [Theory]
    [InlineData("lunge-strong-hit-lab", true)]
    [InlineData("lunge-weak-hit-lab", false)]
    public void TheRealExitSpeedReachesTheReplay_AndSeparatesStrongFromWeak(string id, bool strong)
    {
        var (entry, pitch, _) = SecondPitch(id);
        Assert.Equal(PitchKind.InPlay, pitch.Kind);
        var play = PlayTimelineAdapter.ToPlaybackPlay(entry.Timeline!);
        Assert.Equal(pitch.BattedBall!.ExitVelocityKmh, play.ExitSpeedKmh!.Value, 6);
        Assert.Equal(strong, play.ExitSpeedKmh.Value > WeakKmh);
        if (!strong) return;
        // 画面用の区間から測ると、強い打球でも線の下に出る＝直す前に膝をついていた場面（issue #3637）
        var hit = play.Ball.First(s => s is EndpointBallSegment { Kind: not Engine.Match.Timeline.BallSegmentKind.Pitch });
        var a = hit.At(0.0); var b = hit.At(0.05);
        double d = System.Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y) + (b.H - a.H) * (b.H - a.H));
        Assert.True(d / 0.05 * 3.6 <= WeakKmh, $"区間の速さ {d / 0.05 * 3.6:F0}km/h");
    }
}
