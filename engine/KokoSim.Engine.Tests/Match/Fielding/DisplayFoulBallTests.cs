using System.Linq;
using System.Threading.Tasks;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Fielding;

/// <summary>
/// 打球のデータを持たないファウルの、表示専用の打球（issue #2433）。対決ビューで打った所に球が消えないこと、
/// 記録・守備ビューには混ざらないこと。
/// </summary>
public sealed class DisplayFoulBallTests
{
    private static (PitchRecord[] Fouls, GameContext Ctx) Fouls(int games)
    {
        var ctx = new GameContext { CaptureTimelines = true, CapturePitches = true };
        var all = new PitchRecord[games][];
        Parallel.For(0, games, i =>
        {
            var rng = new Xoshiro256Random(24330UL + (ulong)i);
            var r = GameEngine.Play(StrengthTeamFactory.Create(60, "A", rng), StrengthTeamFactory.Create(60, "B", rng), ctx, rng);
            all[i] = r.Log.Where(e => e.PitchLog != null).SelectMany(e => e.PitchLog!).Where(p => p.Kind == PitchKind.Foul).ToArray();
        });
        return (all.SelectMany(x => x).ToArray(), ctx);
    }

    [Fact]
    public void EveryFoulInRealGames_FliesOutOfTheDuelView_AndStaysOutOfTheRecords()
    {
        var (fouls, ctx) = Fouls(20);
        int made = 0, net = 0;
        foreach (var p in fouls)
        {
            var play = PitchTokenFactory.From(p, ctx, false, false, false).FoulFlight;
            Assert.NotNull(play);
            if (p.BattedBall is not null) continue;
            made++;

            Assert.Null(p.FoulChase);
            // 守備ビューへ移るのは、バックネットに直接当たる球だけ（issue #3675）
            if (play!.FoulView == FoulViewKind.Backstop) net++;
            else { Assert.Equal(FoulViewKind.None, play.FoulView); Assert.Empty(play.Judgements); }
            Assert.DoesNotContain(play.Moves.Values, m => m.Count > 0);   // 追う野手を作らない

            // 打った瞬間から動き、ファウルの向きへ、画面の外まで届く（横か後ろへ5m以上、または頭より上へ）。
            var ball = play.Ball.Cast<EndpointBallSegment>().First(b => b.Kind != BallSegmentKind.Pitch);
            var shown = System.Math.Min(1.5, ball.T1 - ball.T0);
            var end = ball.At(shown);
            var side = System.Math.Abs(end.X);
            Assert.True(side > System.Math.Max(0.0, end.Y), $"フェアの向きへ飛んでいる ({end.X:F1},{end.Y:F1})");
            var top = Enumerable.Range(0, 31).Max(k => ball.At(shown * k / 30).H);
            Assert.True(side > 5.0 || end.Y < -5.0 || top > 4.0, $"打った所の近くに残る ({end.X:F1},{end.Y:F1}) 高さ{top:F1}");
        }
        Assert.True(made > fouls.Length / 2, $"打球を持たないファウルが {made}/{fouls.Length} しかない（前提の確認）");
        Assert.InRange(net, 1, made / 10);
    }

    [Fact]
    public void SamePitch_AlwaysMakesTheSameBall_AndHeightTiltsTheKind()
    {
        static PitchRecord At(PitchRecord p, double y, int i, PitchBattingOverride? sign = null)
            => p with { LocationX = -0.2 + i * 0.001, LocationY = y, Sign = sign, BattedBall = null };
        var sample = Fouls(1).Fouls[0];
        Assert.Equal(DisplayFoulBall.For(sample), DisplayFoulBall.For(sample with { }));

        int Up(double y) => Enumerable.Range(0, 400).Count(i => DisplayFoulBall.For(At(sample, y, i)).LaunchAngleDeg > 30);
        int Down(double y) => Enumerable.Range(0, 400).Count(i => DisplayFoulBall.For(At(sample, y, i)).LaunchAngleDeg < 0);
        Assert.True(Up(1.1) > Up(0.45) + 60, $"高めほど後ろ上へ（高め{Up(1.1)}・低め{Up(0.45)}）");
        Assert.True(Down(0.45) > Down(1.1) + 60, $"低めほど叩きつけ（低め{Down(0.45)}・高め{Down(1.1)}）");

        foreach (var sign in new[] { PitchBattingOverride.Bunt, PitchBattingOverride.SafetyBunt, PitchBattingOverride.Squeeze })
            Assert.All(Enumerable.Range(0, 100), i => Assert.True(DisplayFoulBall.For(At(sample, 0.7, i, sign)).ExitVelocityMps <= 13.0));
    }
}
