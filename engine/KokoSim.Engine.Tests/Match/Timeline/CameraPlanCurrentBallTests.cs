using System;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>issue #2452: 打球を追う枠は、いまの球も必ず収める（先の球だけを映さない）。</summary>
public sealed class CameraPlanCurrentBallTests
{
    private static readonly CameraFraming Field3D =
        new(40.0, 2.0, CameraFraming.Default.PitchZoom, ThrowFollowsBall: true, ReturnsToWide: false);

    /// <summary>三遊間を抜ける速いゴロ（約28m/s・左翼の浅いところまで）。</summary>
    private static PlaybackPlay FastGrounderThroughSsHole() => new()
    {
        Name = "ss-hole", Dur = 6.0, Result = "安打", ResAt = 2.6,
        Ball = new PlaybackBallSegment[]
        {
            EndpointBallSegment.From(new BallSegment
            {
                Kind = BallSegmentKind.Roll, T0 = 0.85, T1 = 2.5,
                From = new TimelinePoint(0, 0), To = new TimelinePoint(-22, 38),
            }),
        },
        Runners = Array.Empty<PlaybackRunner>(),
    };

    [Theory]
    [InlineData(0.18)]
    [InlineData(0.30)]
    public void Plan_KeepsCurrentBallInView_FromTheFirstFrame(double afterHit)
    {
        var play = FastGrounderThroughSsHole();
        var seg = play.Ball[0];
        var start = seg.T0 + afterHit;
        var plan = CameraPlanBuilder.Build(play, Field3D, start);

        for (var t = start; t <= seg.T1; t += 0.05)
        {
            var b = PlaybackEvaluator.BallAt(play, t)!.Value;
            var vp = CameraEvaluator.ViewportAt(plan, t);
            var halfW = 760.0 / 3.35 / vp.ZoomMult / 2.0;
            var halfH = 520.0 / 3.35 / vp.ZoomMult / 2.0;
            Assert.True(Math.Abs(b.X - vp.Cx) <= halfW && Math.Abs(b.Y - vp.Cy) <= halfH,
                $"t={t:F2} 球({b.X:F1},{b.Y:F1}) が枠({vp.Cx:F1},{vp.Cy:F1}) zoom {vp.ZoomMult:F2} の外");
        }
    }
}
