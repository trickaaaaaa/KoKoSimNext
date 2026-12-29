using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Match.Fielding;

/// <summary>
/// お見合い（オーナー承認 2026-12-30）: 2人がほぼ同時に着ける高いフライが、まれに間へ落ちて安打になる。10試合に1回ほど・捕球の低い2人ほど起きやすい。
/// </summary>
public sealed class FlyMixupTests
{
    private readonly ITestOutputHelper _out;
    public FlyMixupTests(ITestOutputHelper output) => _out = output;

    private static readonly FieldGeometry Field = new();
    private static readonly FieldingCoefficients Always = new() { ErrorBaseProb = 0, FlyErrorBaseProb = 0, FlyMixupBaseProb = 10.0, FlyMixupMaxProb = 1.0, FlyMixupInfieldMult = 1.0 };
    private static readonly FieldingCoefficients Never = Always with { FlyMixupBaseProb = 0.0 };

    private static FieldingPlay Resolve(double evKmh, double laDeg, double bearingDeg, FieldingCoefficients coeff, IReadOnlyList<Fielder>? fielders = null, ulong seed = 7)
        => FieldingResolver.ResolveDetailed(
            new BattedBall { ExitVelocityMps = evKmh / 3.6, LaunchAngleDeg = laDeg, BearingDeg = bearingDeg },
            Field, new Aerodynamics(), BatterAttributes.LeagueAverage, fielders ?? Field.StandardAlignment(), coeff, new Xoshiro256Random(seed));

    private static IEnumerable<(double Ev, double La, double Bearing)> Flies()
    {
        for (var bearing = -40.0; bearing <= 40.0; bearing += 2.0)
            for (var la = 35.0; la <= 70.0; la += 5.0)
                for (var ev = 85.0; ev <= 145.0; ev += 5.0)
                    yield return (ev, la, bearing);
    }

    private static double Dist(double x, double z, Fielder f) => Math.Sqrt((x - f.Location.X) * (x - f.Location.X) + (z - f.Location.Z) * (z - f.Location.Z));

    [Fact]
    public void HappensOnlyBetweenTwoFieldersWhoCouldBothCatchIt_AndIsAHit()
    {
        int mixups = 0, gap = 0, total = 0;
        foreach (var (ev, la, bearing) in Flies())
        {
            var off = Resolve(ev, la, bearing, Never);
            var on = Resolve(ev, la, bearing, Always);
            total++;
            Assert.Null(off.MixupBy);
            if (on.MixupBy is not { } by) { Assert.Equal(off.Result, on.Result); continue; }
            mixups++;
            Assert.Equal(BattedBallResult.Out, off.Result);   // 起きなければ捕れていた
            Assert.True(on.Result is BattedBallResult.Single or BattedBallResult.Double or BattedBallResult.Triple, $"安打でない（{on.Result}）");
            Assert.NotEqual(by, on.MixupWith);
            Assert.True(on.HangTimeSeconds >= Always.FlyMixupMinHangSeconds);
            // 2人とも人の足で落下点へ着ける
            foreach (var who in new[] { by, on.MixupWith!.Value })
            {
                var f = Field.StandardAlignment().First(x => x.Position == who);
                Assert.True(Dist(on.LandingX, on.LandingZ, f) <= (on.HangTimeSeconds - f.Attributes.ReactionDelaySeconds) * f.Attributes.SprintSpeedMps + 1e-6, $"{who} は間に合わない");
            }
            Assert.True(on.FieldedAtSeconds >= on.HangTimeSeconds + Always.FlyMixupHesitateSeconds - 1e-6, "ためらわずに拾っている");
            if (by is FieldPosition.LeftField or FieldPosition.CenterField or FieldPosition.RightField && on.MixupWith is FieldPosition.LeftField or FieldPosition.CenterField or FieldPosition.RightField) gap++;
        }
        _out.WriteLine($"{total}本中 {mixups}本（外野どうし {gap}本）");
        Assert.True(gap >= 10, "左中間・右中間で起きない");
        Assert.True(mixups < total * 0.35, "1人で捕るフライまで対象になっている");
    }

    [Fact]
    public void WeakerHands_MixUpMoreOften()
    {
        var spot = Flies().First(b => Resolve(b.Ev, b.La, b.Bearing, Always) is { MixupBy: { } by, MixupWith: { } with } && (Outfield(by) || Outfield(with)));
        var live = new FieldingCoefficients();
        double Rate(int catching)
        {
            var team = Field.StandardAlignment().Select(f => f with { Attributes = f.Attributes with { Catching = catching } }).ToList();
            return Enumerable.Range(1, 6000).Count(s => Resolve(spot.Ev, spot.La, spot.Bearing, live, team, (ulong)s).MixupBy is not null) / 6000.0;
        }
        double low = Rate(30), mid = Rate(50), high = Rate(75);
        _out.WriteLine($"捕球30 {low:P1} / 50 {mid:P1} / 75 {high:P1}");
        Assert.InRange(mid, live.FlyMixupBaseProb - 0.015, live.FlyMixupBaseProb + 0.015);
        Assert.True(low > mid + 0.025 && mid > high + 0.03, "捕球力の差が出ていない");
    }

    /// <summary>内野どうし（一塁と二塁など）は、外野手が絡むフライよりずっと少ない（オーナー決定 2026-12-30）。</summary>
    [Fact]
    public void TwoInfielders_MixUpFarLessOften_ThanWithAnOutfielder()
    {
        var live = new FieldingCoefficients();
        double Rate(Func<FieldPosition, FieldPosition, bool> pair)
        {
            var spot = Flies().First(b => Resolve(b.Ev, b.La, b.Bearing, Always) is { MixupBy: { } by, MixupWith: { } with } && pair(by, with));
            return Enumerable.Range(1, 8000).Count(s => Resolve(spot.Ev, spot.La, spot.Bearing, live, null, (ulong)s).MixupBy is not null) / 8000.0;
        }
        var gap = Rate((a, b) => Outfield(a) && Outfield(b));
        var shallow = Rate((a, b) => Outfield(a) != Outfield(b));
        var right = Rate((a, b) => (a, b) is (FieldPosition.FirstBase, FieldPosition.SecondBase) or (FieldPosition.SecondBase, FieldPosition.FirstBase));
        _out.WriteLine($"外野どうし {gap:P1} / 内野と外野 {shallow:P1} / 一塁と二塁 {right:P1}");
        Assert.InRange(gap, live.FlyMixupBaseProb - 0.015, live.FlyMixupBaseProb + 0.015);
        Assert.InRange(shallow, live.FlyMixupBaseProb - 0.015, live.FlyMixupBaseProb + 0.015);
        Assert.InRange(right, 0.005, live.FlyMixupBaseProb * 0.45);
    }

    private static bool Outfield(FieldPosition p) => p is FieldPosition.LeftField or FieldPosition.CenterField or FieldPosition.RightField;

    /// <summary>絵: 2人とも落下点の手前で止まり、球が落ちるまで重ならない。拾うのは落ちた後で、人の足で間に合う。</summary>
    [Fact]
    public void Timeline_BothStopShort_AndTheBallIsPickedUpAfterItLands()
    {
        var plays = 0;
        for (ulong g = 1; g <= 40; g++)
        {
            var rng = new Xoshiro256Random(g);
            var ctx = new GameContext { CaptureTimelines = true };
            ctx = ctx with { Fielding = ctx.Fielding with { FlyMixupBaseProb = 10.0, FlyMixupMaxProb = 1.0, FlyMixupInfieldMult = 1.0 } };
            var prog = new MatchProgression(StrengthTeamFactory.Create(50, "A", rng), StrengthTeamFactory.Create(50, "H", rng), ctx, g);
            while (prog.Advance())
            {
                if (prog.Current?.Play is not { MixupBy: { } by, MixupWith: { } with, MixupLandAt: { } landAt } play) continue;
                plays++;
                var ball = BallAt(play, landAt);
                var a = FielderAt(play, by, landAt); var b = FielderAt(play, with, landAt);
                var id = $"seed{g} {by}/{with}";
                Assert.True(Math.Min(D(a, ball), D(b, ball)) > 1.2, $"{id}: 落ちる瞬間に野手が球の真下にいる");
                Assert.True(Math.Max(D(a, ball), D(b, ball)) < 9.0, $"{id}: 2人が寄ってきていない（{D(a, ball):F1}m・{D(b, ball):F1}m）");
                Assert.True(D(a, b) > 1.5, $"{id}: 2人が重なる");
            }
        }
        _out.WriteLine($"{plays}本");
        Assert.True(plays >= 20);

        static (double X, double Z) FielderAt(PlaybackPlay p, FieldPosition who, double t) { var v = PlaybackEvaluator.FielderAt(p, who, t).Pos; return (v.X, v.Y); }
        static double D((double X, double Z) a, (double X, double Z) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));
    }

    private static (double X, double Z) BallAt(PlaybackPlay p, double t)
    {
        var b = PlaybackEvaluator.BallAt(p, t)!.Value;
        return (b.X, b.Y);
    }
}
