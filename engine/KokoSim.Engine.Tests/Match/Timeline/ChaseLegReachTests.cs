using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// 抜けた打球を追う内野手の絵が、判定の到達（加速・強い打球の一歩目の遅れ・投手の遅れ）より早く着かないこと（issue #1940）。
/// 早く着くと「球の線の上で構えたまま球が抜けていく」怠慢に見える。
/// </summary>
public sealed class ChaseLegReachTests
{
    private readonly ITestOutputHelper _out;
    public ChaseLegReachTests(ITestOutputHelper output) => _out = output;

    private static readonly FieldGeometry Field = new();

    private static IEnumerable<FieldingPlay> ThroughInfieldPlays(IReadOnlyList<Fielder>? fielders = null)
    {
        var coeff = new FieldingCoefficients { ErrorBaseProb = 0, IrregularBounceProb = 0 };
        var alignment = fielders ?? Field.StandardAlignment();
        for (var exit = 26.0; exit <= 46.0; exit += 4.0)
        for (var launch = -10.0; launch <= 8.0; launch += 3.0)
        for (var bearing = -40.0; bearing <= 40.0; bearing += 5.0)
        {
            var play = FieldingResolver.ResolveDetailed(
                new KokoSim.Engine.Match.Batting.BattedBall
                {
                    ExitVelocityMps = exit, LaunchAngleDeg = launch, BearingDeg = bearing,
                },
                Field, new KokoSim.Engine.Match.Pitching.Aerodynamics(), BatterAttributes.LeagueAverage,
                alignment, coeff, new Xoshiro256Random(42));
            if (play.ThroughInfield && play.ClosestChase is not null) yield return play;
        }
    }

    private static PlayTimeline Build(FieldingPlay play, IReadOnlyList<Fielder>? fielders = null) =>
        TimelineBuilder.BuildBattedBall(
            play, fielders ?? Field.StandardAlignment(), Field, null, runnersOn: false, TimelineBuilder.DescribeResult(play));

    private static IEnumerable<(FieldPosition Role, ChaseTiming Timing, double X, double Z)> Chasers(FieldingPlay p)
    {
        if (p.ClosestInfielderRole is { } r1 && p.ClosestChase is { } c1)
            yield return (r1, c1, p.ClosestApproachX!.Value, p.ClosestApproachZ!.Value);
        if (p.SecondInfielderRole is { } r2 && p.SecondChase is { } c2)
            yield return (r2, c2, p.SecondApproachX!.Value, p.SecondApproachZ!.Value);
    }

    [Fact]
    public void ChaseLeg_NeverArrivesBeforeJudgementReach()
    {
        var coeff = new FieldingCoefficients { ErrorBaseProb = 0, IrregularBounceProb = 0 };
        var count = 0;
        foreach (var play in ThroughInfieldPlays())
        {
            var tl = Build(play);
            foreach (var (role, timing, x, z) in Chasers(play))
            {
                var fielder = Field.StandardAlignment().First(f => f.Position == role);
                // 判定の到達式（半径0）の下限。打球速度0でも判定はこれ以上かかる。
                var floor = FieldingResolver.FielderReachSeconds(fielder, new Vector3D(x, 0, z), 0.0, 0.0, coeff);
                Assert.True(timing.ArriveSeconds >= floor - 1e-9, $"{role}: 到着{timing.ArriveSeconds:F3} < 判定{floor:F3}");
                var leg = tl.Moves.Where(m => m.Role == role && m.Task == FielderTask.Chase).OrderBy(m => m.T0).First();
                Assert.True(leg.T1 >= TimelineBuilder.ContactAt + timing.ArriveSeconds - 1e-9,
                    $"{role}: 追うレッグの到着 {leg.T1 - TimelineBuilder.ContactAt:F3}s が判定の到達 {timing.ArriveSeconds:F3}s より早い");
                count++;
            }
        }
        Assert.True(count > 50, $"検査した追う内野手が少なすぎる（{count}）");
    }

    [Fact]
    public void ChaseTiming_StartDelay_MatchesJudgementDelayForPitcherAndFastBall()
    {
        var coeff = new FieldingCoefficients();
        var pitcher = Field.StandardAlignment().First(f => f.Position == FieldPosition.Pitcher);
        var ss = Field.StandardAlignment().First(f => f.Position == FieldPosition.Shortstop);
        Assert.Equal(
            ss.Attributes.ReactionDelaySeconds + coeff.PitcherFieldingReactionPenaltySeconds,
            FieldingResolver.FielderStartDelaySeconds(pitcher, 0.0, coeff) - 0.0
                + (ss.Attributes.ReactionDelaySeconds - pitcher.Attributes.ReactionDelaySeconds), 9);
        var slow = FieldingResolver.FielderStartDelaySeconds(ss, coeff.FastGrounderReactionThresholdMps - 1.0, coeff);
        var fast = FieldingResolver.FielderStartDelaySeconds(ss, coeff.FastGrounderReactionThresholdMps + 10.0, coeff);
        Assert.Equal(ss.Attributes.ReactionDelaySeconds, slow, 9);
        Assert.True(fast > slow, "強い打球ほど一歩目が遅れない");
    }

    /// <summary>絵の中で、抜けていく球（グラブの届く高さ）と追う内野手の体の中心の水平距離の最小[m]。</summary>
    private static double NearestBallDistance(FieldingPlay play, FieldPosition role, IReadOnlyList<Fielder> fielders)
    {
        var pb = PlayTimelineAdapter.ToPlaybackPlay(Build(play, fielders));
        var min = double.PositiveInfinity;
        for (var t = 0.0; t < 6.0; t += 0.02)
        {
            if (PlaybackEvaluator.BallAt(pb, t) is not { } b || b.H > 1.2) continue;
            if (Math.Sqrt(b.X * b.X + b.Y * b.Y) > 60.0) continue;
            var (pos, _) = PlaybackEvaluator.FielderAt(pb, role, t);
            min = Math.Min(min, Math.Sqrt((pos.X - b.X) * (pos.X - b.X) + (pos.Y - b.Y) * (pos.Y - b.Y)));
        }
        return min;
    }

    /// <summary>
    /// 抜けていく球が追う内野手の体の中心と1m未満に重なる（＝球の上で構えて見える）絵が出ない。
    /// 投手だけは別: 判定が「球が通り過ぎるまでに反応が間に合わない」としている打球がマウンドの真上を抜けるので、
    /// 走り出す前の体を球が通る（#1940 では直さない）。
    /// </summary>
    [Theory]
    [InlineData(50, 50)]
    [InlineData(90, 90)]
    [InlineData(20, 20)]
    public void ThroughBall_NeverPassesThroughChasersBody_ExceptPitcherWhoCannotReact(int speed, int fielding)
    {
        var fielders = Field.StandardAlignment(new FielderAttributes { Speed = speed, Fielding = fielding });
        var now = new List<double>();
        var before = new List<double>();
        foreach (var play in ThroughInfieldPlays(fielders))
        {
            // 追う式を判定と揃える前（反応＋距離÷脚力）の絵。
            var old = play with { ClosestChase = null, SecondChase = null };
            foreach (var (role, _, _, _) in Chasers(play))
            {
                var d = NearestBallDistance(play, role, fielders);
                before.Add(NearestBallDistance(old, role, fielders));
                now.Add(d);
                if (role != FieldPosition.Pitcher)
                    Assert.True(d >= 1.0, $"{role}: 球が体の中心の {d:F2}m を抜ける（最接近点 {play.ClosestApproachX:F1},{play.ClosestApproachZ:F1}）");
            }
        }
        now.Sort();
        before.Sort();
        _out.WriteLine($"走力{speed}・守備{fielding}: 追う内野手 {now.Count} 人  いま: 中央値 {now[now.Count / 2]:F2}m・下位10% {now[now.Count / 10]:F2}m"
                       + $"  以前: 中央値 {before[before.Count / 2]:F2}m・下位10% {before[before.Count / 10]:F2}m");
        Assert.True(now[now.Count / 10] >= before[before.Count / 10], "追う式を揃えたのに球と体が近づいている");
    }
}
