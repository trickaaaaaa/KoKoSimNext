using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// 内野手が弾く時刻の絵（issue #2594・表示専用）。拾い直してアウト（#817）と一塁手の捕球ミス（Receive・#810）は
/// 判定に弾いた時刻が無い／送球の区間なので、守備ビューが弾く芝居を出せなかった。弾いた時刻は区間の終わりと一致する。
/// </summary>
public sealed class InfieldFumblePictureTests
{
    private static readonly Aerodynamics Aero = new();
    private static readonly FieldGeometry Field = new();

    private static FieldingPlay Grounder(FieldingCoefficients c, ulong seed, Dictionary<FieldPosition, FielderAttributes>? align = null)
        => FieldingResolver.ResolveDetailed(
            new BattedBall { ExitVelocityMps = 34.0, LaunchAngleDeg = -4.0, BearingDeg = -12.0 },
            Field, Aero, BatterAttributes.LeagueAverage,
            align == null ? Field.StandardAlignment(new FielderAttributes()) : Field.AlignmentFrom(align),
            c, new Xoshiro256Random(seed));

    private static PlayTimeline Build(FieldingPlay p) => TimelineBuilder.BuildBattedBall(
        p, Field.StandardAlignment(), Field, null, runnersOn: false, TimelineBuilder.DescribeResult(p));

    [Fact]
    public void RecoveredCatchOut_FumbleAtIsTheEndOfTheGroundSegment_AndFielderMovesToPickUp()
    {
        var coeff = new FieldingCoefficients
            { ErrorBaseProb = 1.0, ErrorMaxProb = 1.0, CatchErrorLateralSlope = 0.0, TunnelShareProb = 0.0, CatchFumbleScatterSigmaM = 0.3 };
        int n = 0;
        for (ulong seed = 1; seed <= 400; seed++)
        {
            var p = Grounder(coeff, seed);
            if (p.Result != BattedBallResult.Out || p.RecoveredCatchScatterM is null || p.UnassistedPutout) continue;
            var tl = Build(p);
            if (tl.InfieldFumbleAt is not { } at) continue;   // 外野・複数走者などの別経路
            n++;
            var rollOut = tl.Ball.First(b => b.Kind == BallSegmentKind.Roll && b.FromRole == p.FielderRole);
            Assert.Equal(rollOut.T0, at, 6);
            Assert.True(tl.Moves.Any(m => m.Role == p.FielderRole && m.Task == FielderTask.Chase && m.T1 >= rollOut.T1 - 1e-6),
                "拾いに寄る移動が無い");
        }
        Assert.True(n > 0, "拾い直してアウトの打席が1つも無かった");
    }

    [Fact]
    public void ReceiveError_FumbleAtIsTheEndOfTheThrowSegment()
    {
        var coeff = new FieldingCoefficients
            { ErrorBaseProb = 0, ErrorMinProb = 0, ErrorMaxProb = 1.0, ThrowErrorBaseProb = 0, ReceiveErrorBaseProb = 1.0 };
        var align = new Dictionary<FieldPosition, FielderAttributes>
            { [FieldPosition.FirstBase] = new FielderAttributes { Catching = 10, ThrowAccuracy = 95 } };
        var p = Grounder(coeff, 1, align);
        Assert.Equal(FieldingErrorKind.Receive, p.ErrorKind);
        var tl = Build(p);
        var thr = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Throw && b.ToRole == FieldPosition.FirstBase);
        Assert.Equal(thr.T1, tl.InfieldFumbleAt!.Value, 6);
    }

    [Fact]
    public void CleanPlay_HasNoInfieldFumbleAt()
    {
        var p = Grounder(new FieldingCoefficients { ErrorBaseProb = 0, ErrorMinProb = 0, ThrowErrorBaseProb = 0, ReceiveErrorBaseProb = 0 }, 1);
        Assert.Null(Build(p).InfieldFumbleAt);
    }
}
