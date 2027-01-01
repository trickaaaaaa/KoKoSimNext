using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>打球の本当の初速が、再生データ（対決ビューが読む）まで表示専用の値として届く（issue #3637）。</summary>
public sealed class ExitSpeedDisplayTests
{
    [Theory]
    [InlineData(140.0, 22.0)]
    [InlineData(95.0, 28.0)]
    public void FoulFlight_CarriesTheRealExitSpeed(double kmh, double launch)
    {
        var ball = new BattedBall { ExitVelocityMps = kmh / 3.6, LaunchAngleDeg = launch, BearingDeg = 60.0 };
        var tl = TimelineBuilder.BuildFoulFlight(ball, new Aerodynamics(), new FieldingCoefficients(), new FieldGeometry(), false, false, false);
        Assert.Equal(kmh, tl.ExitSpeedKmh!.Value, 6);
        Assert.Equal(kmh, PlayTimelineAdapter.ToPlaybackPlay(tl).ExitSpeedKmh!.Value, 6);
    }

    [Fact]
    public void ResolvedPlay_CarriesTheRealExitSpeed_AndItIsNotTheShortenedViewSpeed()
    {
        var ball = new BattedBall { ExitVelocityMps = 140.0 / 3.6, LaunchAngleDeg = 22.0, BearingDeg = 0.0 };
        var field = new FieldGeometry();
        var play = FieldingResolver.ResolveDetailed(ball, field, new Aerodynamics(), BatterAttributes.LeagueAverage, field.StandardAlignment(),
            new FieldingCoefficients(), new KokoSim.Engine.Core.Xoshiro256Random(1));
        Assert.Equal(140.0, play.ExitSpeedKmh!.Value, 6);
    }
}
