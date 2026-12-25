using System.Linq;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using KokoSim.Engine.Tests.Debugging;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Batting;

/// <summary>
/// 球威・キレの差の傾き（whiff_stuff_spread_slope／whiff_sharpness_spread_slope）を両方0にしても、
/// 高めの直球の伸び（whiff_ride_height_slope）が黙って消えない（issue #3018 項目1）。打席の組み立てを通して1球トレースで見る。
/// </summary>
public sealed class RideHeightWithoutSpreadSlopesTests
{
    private static Player Pos(FieldPosition pos) => new()
    {
        Name = pos.ToString(), Position = pos, Contact = 50, Power = 50, LaunchTendency = 50, Discipline = 50,
        Speed = 50, ArmStrength = 50, Fielding = 50, Catching = 50,
    };

    private static Team MakeTeam(string name, int fastballPower)
    {
        var pitching = PitcherAttributes.LeagueAverage with
        {
            Repertoire = new[] { new PitchSlot { Type = PitchType.Fastball, Power = fastballPower, Sharpness = 50 } },
        };
        return new Team
        {
            Name = name,
            BattingOrder = new System.Collections.Generic.List<Player>
            {
                Pos(FieldPosition.Catcher), Pos(FieldPosition.FirstBase), Pos(FieldPosition.SecondBase),
                Pos(FieldPosition.ThirdBase), Pos(FieldPosition.Shortstop), Pos(FieldPosition.LeftField),
                Pos(FieldPosition.CenterField), Pos(FieldPosition.RightField),
                Pos(FieldPosition.Pitcher) with { Name = name + "P", Pitching = pitching },
            },
            PitcherSlot = 8,
        };
    }

    private static int NonZeroRideTerms(double rideSlope)
    {
        var batting = new BattingCoefficients
        {
            WhiffStuffSpreadSlope = 0.0, WhiffSharpnessSpreadSlope = 0.0, WhiffRideHeightSlope = rideSlope,
        };
        var sink = new RecordingTraceSink();
        var prog = new MatchProgression(MakeTeam("A", 50), MakeTeam("H", 90),   // 守備側(H)の投手が球威90
            new GameContext { Batting = batting, CaptureTimelines = true, CapturePitches = true, CaptureTrace = true, TraceSink = sink },
            20261226);
        for (var i = 0; i < 400 && sink.Pitches.Count < 60; i++) prog.AdvancePitch();
        var n = 0;
        foreach (var t in sink.Pitches)
            if (t.Mids.TryGet("ride_height_whiff_logit", out var v) && v != 0.0) n++;
        return n;
    }

    [Fact]
    public void RideHeightTerm_SurvivesZeroSpreadSlopes()
    {
        Assert.True(NonZeroRideTerms(14.4) >= 5);
    }

    [Fact]
    public void RideHeightTerm_IsZero_WhenItsOwnSlopeIsZero()
    {
        Assert.Equal(0, NonZeroRideTerms(0.0));
    }
}
