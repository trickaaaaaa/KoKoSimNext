using System;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Fielding;

/// <summary>
/// 守備範囲の端まであと何m余っていたか（<see cref="FieldingPlay.ReachLeftM"/>・表示専用）。3D が「滑り込まないと捕れない打球」「あと一歩で抜けた打球」を
/// 選ぶのに使う。判定（内野で止まったか・抜けたか）と符号が食い違うと、楽に捕れる打球で滑ったり、抜けた打球で余裕があったことになる。
/// </summary>
public sealed class InfielderReachLeftTests
{
    private static readonly FieldGeometry Field = new();
    private static readonly FieldingCoefficients C = new() { ErrorBaseProb = 0, ThrowErrorBaseProb = 0, IrregularBounceProb = 0 };

    private static FieldingPlay Grounder(double ev, double bearing)
        => FieldingResolver.ResolveDetailed(new BattedBall { ExitVelocityMps = ev, LaunchAngleDeg = -4, BearingDeg = bearing },
            Field, new Aerodynamics(), BatterAttributes.LeagueAverage, Field.StandardAlignment(), C, new Xoshiro256Random(1));

    [Fact]
    public void Sign_AgreesWithWhetherTheInfieldStoppedTheBall()
    {
        int stopped = 0, through = 0, edge = 0;
        for (var ev = 20.0; ev <= 48.0; ev += 2.0)
            for (var bearing = -40.0; bearing <= 40.0; bearing += 1.0)
            {
                var p = Grounder(ev, bearing);
                if (p.IsFly || p.ReachLeftM is not { } left) continue;
                var at = $"初速{ev} 方向{bearing}: 余り{left:F2}";
                if (p.ThroughInfield) { through++; Assert.True(left < 0.0, at + " 抜けたのに足りている"); }
                else { stopped++; Assert.True(left >= 0.0, at + " 止めたのに足りない"); if (left < 0.5) edge++; }
            }
        Assert.True(stopped > 200 && through > 100 && edge > 10, $"標本が足りない: 止めた{stopped} 抜けた{through} ぎりぎり{edge}");
    }

    [Fact]
    public void GetsSmaller_AsTheBallGoesFartherFromTheFielder()
    {
        // 遊撃手（本塁から見て約-17°）の三塁側へ離れるほど余りが減り、守備範囲の端で抜ける。
        var left = Enumerable.Range(0, 8).Select(i => Grounder(38, -17.0 - i)).TakeWhile(p => p.FielderRole == FieldPosition.Shortstop && !p.ThroughInfield)
            .Select(p => p.ReachLeftM!.Value).ToList();
        Assert.True(left.Count >= 4, $"遊撃手が捕る向きが少ない（{left.Count}）");
        for (var i = 1; i < left.Count; i++) Assert.True(left[i] <= left[i - 1] + 1e-9, $"離れたのに余りが増えた: {string.Join(", ", left.Select(x => x.ToString("F2")))}");
        Assert.True(left[^1] < left[0] - 1.0);
    }

    [Fact]
    public void PlaybackCarriesIt_AndNamesTheNearestFielderOnlyWhenItGotThrough()
    {
        foreach (var bearing in new[] { -16.0, -22.0, -24.0 })
        {
            var p = Grounder(42, bearing);
            var tl = TimelineBuilder.BuildBattedBall(p, Field.StandardAlignment(), Field, null, false, TimelineBuilder.DescribeResult(p));
            var play = PlayTimelineAdapter.ToPlaybackPlay(tl);
            Assert.Equal(p.ReachLeftM, play.ReachLeftM);
            Assert.Equal(p.ClosestInfielderRole, play.NearMissBy);   // 抜けた打球と、弱いゴロに前を通られた三塁手
        }
    }
}
