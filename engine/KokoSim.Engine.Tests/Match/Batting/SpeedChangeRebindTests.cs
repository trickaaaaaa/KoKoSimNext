using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Batting;

/// <summary>打席途中の交代と緩急（issue #2628）。代打は前の打者が見た球との差を引き継がない・継投だけなら残す。</summary>
public sealed class SpeedChangeRebindTests
{
    private static readonly PitcherAttributes P = PitcherAttributes.LeagueAverage with
    {
        Repertoire = new[]
        {
            PitchSlot.FastballOf(55),
            new PitchSlot { Type = PitchType.Curve, Power = 55, Sharpness = 55 },
        },
    };

    /// <summary>1球投げて続いている打席で、交代を入れて次の1球の緩急[km/h]を返す。続かなければ null。</summary>
    private static double? NextPitchDelta(ulong seed, bool batterChanged)
    {
        var ctx = new AtBatContext { Fielders = new FieldGeometry().StandardAlignment(), CaptureTrace = true };
        var session = AtBatSession.Begin(BatterAttributes.LeagueAverage, P, ctx);
        var rng = new Xoshiro256Random(seed);
        if (session.ThrowNextPitch(rng).EndsPlateAppearance) return null;
        session.RebindMatchup(BatterAttributes.LeagueAverage, P, ctx, null, batterChanged);
        session.ThrowNextPitch(rng);
        return session.PitchTraces[1].Mids.TryGet("speed_change_kmh", out var d) ? d : null;
    }

    [Fact]
    public void PinchHitter_FirstPitch_HasNoSpeedChange()
    {
        var n = 0;
        for (ulong s = 1; s <= 60; s++)
            if (NextPitchDelta(s, batterChanged: true) is { } d) { Assert.Equal(0.0, d); n++; }
        Assert.True(n > 10);
    }

    [Fact]
    public void RelieverOnly_KeepsTheSpeedChange()
    {
        var any = false;
        for (ulong s = 1; s <= 60; s++)
            if (NextPitchDelta(s, batterChanged: false) is { } d && d != 0.0) any = true;
        Assert.True(any);
    }
}
