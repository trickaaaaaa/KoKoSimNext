using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Tests.Match.Fielding;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// 外野手が打球を取りに行く絵（issue #3651・オーナー指摘 2027-01-02「取りに行ってないような、ベストを尽くしてないような」）。
/// 直す前は、①フェンス際で落下点に先に着いて待ち、目の前に落ちる球を捕らない（1試合0.8本）②約1秒立ち止まってから走り出す
/// （1試合1.8本）③捕れるフライは全部、先に着いて止まって待つ（走りながら捕る場面が無い）だった。
/// </summary>
public sealed class OutfieldEffortTests
{
    private readonly ITestOutputHelper _out;
    public OutfieldEffortTests(ITestOutputHelper o) { _out = o; }

    private const double Hang = 5.4;   // 中堅の守備位置からフェンスまで約33m＝人の足で届く滞空
    private static readonly FieldGeometry Field = new();
    private static readonly FieldingCoefficients Coeff = new();
    private static double LandAt => TimelineBuilder.ContactAt + Hang;
    private static double FenceM => Field.FenceDistance(0.0);

    private static PlayTimeline Build(FieldingPlay play) => TimelineBuilder.BuildBattedBall(
        play, Field.StandardAlignment(), Field, null, runnersOn: false, TimelineBuilder.DescribeResult(play), fieldingCoeff: Coeff);

    private static FielderMove[] Legs(PlayTimeline tl) => tl.Moves.Where(m => m.Role == FieldPosition.CenterField).OrderBy(m => m.T0).ToArray();

    private static FieldingPlay PickedAtLanding(double beforeFenceM, double margin) =>
        FieldingPlayFixtures.OutfieldHit(FieldPosition.CenterField, landingX: 0, landingZ: FenceM - beforeFenceM,
            fieldedAtSeconds: Hang, fieldedX: 0, fieldedZ: FenceM - beforeFenceM, hangTimeSeconds: Hang, apexHeightM: 25, isFly: true)
        with { CatchMarginSeconds = margin };

    private static FieldingPlay Caught(double landingZ, double margin, double landingX = 8) =>
        FieldingPlayFixtures.CaughtFly(FieldPosition.CenterField, landingX: landingX, landingZ: landingZ, hangTimeSeconds: Hang) with { CatchMarginSeconds = margin };

    /// <summary>フェンスのすぐ前: 跳んでも届かず、奥へ抜けた球の跳ね返りを拾う。落ちた瞬間に落下点で待っていない。</summary>
    [Theory]
    [InlineData(0.4)]
    [InlineData(2.0)]
    [InlineData(3.5)]
    public void AtTheWall_HeIsStillRunningWhenItLands_AndPicksUpTheRebound(double beforeFenceM)
    {
        var tl = Build(PickedAtLanding(beforeFenceM, -0.2));
        Assert.Equal(FieldPosition.CenterField, tl.WallLeapBy);
        var leg = Assert.Single(Legs(tl));
        Assert.InRange(leg.T1 - LandAt, 0.24, 0.40);
        var after = tl.Ball.Where(b => b.T0 >= LandAt - 1e-9).OrderBy(b => b.T0).Take(2).ToArray();
        Assert.Equal(BallSegmentKind.Bounce, after[0].Kind);
        Assert.True(after[0].To.Z > after[0].From.Z, "球が奥へ抜けていない");
        Assert.True(after[0].To.Z <= FenceM + 1e-6 || beforeFenceM < 0.5, "球がフェンスを突き抜ける");
        Assert.Equal(leg.T1, after[1].T1, 6);      // 拾う瞬間に、球と野手が会う
        Assert.Equal(leg.To, after[1].To);
    }

    /// <summary>壁から離れたフェンス際は、ほかの打球と同じく、弾んだ球を走りながら掬う。</summary>
    [Fact]
    public void NearTheWall_ButNotAtIt_ScoopsOnTheRun()
    {
        var tl = Build(PickedAtLanding(7.0, -0.2));
        Assert.Null(tl.WallLeapBy);
        Assert.Equal(MoveProfile.RunIn, Legs(tl)[0].Profile);
        Assert.Contains(tl.Ball, b => b.Kind == BallSegmentKind.Bounce);
    }

    /// <summary>ぎりぎりで間に合う後ろのフライは、止まらずに捕って、勢いのまま数歩運ぶ。</summary>
    [Fact]
    public void BarelyReachedFlyBehindHim_IsCaughtOnTheRun()
    {
        var tl = Build(Caught(FenceM - 12.0, margin: 0.2));
        var legs = Legs(tl);
        Assert.Equal(new[] { MoveProfile.RunIn, MoveProfile.RunOut }, legs.Select(l => l.Profile));
        Assert.Equal(LandAt, legs[0].T1, 6);       // 捕る時刻は判定のまま
        Assert.True(legs[1].To.Z > legs[0].To.Z);  // 下がる向きへ運ぶ
        Assert.True(legs[1].To.Z < FenceM - 0.9);  // フェンスへ入らない
    }

    /// <summary>余裕のあるフライ・前へ走るフライ・フェンスのすぐ前のフライは、従来どおり先に着いて待つ。</summary>
    [Theory]
    [InlineData(12.0, 1.2)]
    [InlineData(50.0, 0.2)]
    [InlineData(1.2, 0.2)]
    public void OtherCaughtFlies_StillWaitUnderTheBall(double beforeFenceM, double margin)
        => Assert.DoesNotContain(Legs(Build(Caught(FenceM - beforeFenceM, margin))), l => l.Profile == MoveProfile.RunOut);

    /// <summary>すぐ投げるときは、投げ始めまでに止まり、止まった所から投げる。投げ始め・着く時刻は変えない。</summary>
    [Fact]
    public void ThrowAfterARunningCatch_StartsWhereHeStopped()
    {
        var tl = Build(Caught(FenceM - 12.0, margin: 0.2));
        var at = tl.Ball.First(b => b.Kind == BallSegmentKind.Flight).To;
        var thrown = new BallSegment { Kind = BallSegmentKind.Throw, T0 = LandAt + 0.5, T1 = LandAt + 2.5, From = at, To = new TimelinePoint(0, 38.8), FromRole = FieldPosition.CenterField };
        var got = RunningCatchThrows.Apply(tl with { Ball = tl.Ball.Append(thrown).ToArray() });
        var stop = Legs(got)[1];
        var ball = got.Ball.Last();
        Assert.Equal(stop.To, ball.From);
        Assert.True(stop.T1 <= ball.T0 + 1e-9, "投げ始めまでに止まっていない");
        Assert.Equal((thrown.T0, thrown.T1, thrown.To), (ball.T0, ball.T1, ball.To));
        Assert.True(stop.To.Z < Legs(tl)[1].To.Z);
    }

    /// <summary>実際の試合（40試合）: 落ちる瞬間に落下点で止まって待つ・約1秒立ち止まってから走り出す、が無い。下がりながら捕る場面はある。</summary>
    [Fact]
    public void RealGames_OutfieldersNeverStandAndWatch()
    {
        int missed = 0, waiting = 0, lateStart = 0, onTheRun = 0, games = 0;
        foreach (var log in AllFiftyTimelineGames.Games(40))
        {
            games++;
            foreach (var e in log)
            {
                if (e.Timeline is not { } t || t.CatchMarginSeconds is not { } margin || t.MixupBy is not null) continue;
                var fly = t.Ball.FirstOrDefault(b => b.Kind == BallSegmentKind.Flight);
                var legs = t.Moves.Where(m => m.Role is FieldPosition.LeftField or FieldPosition.CenterField or FieldPosition.RightField
                    && m.Task is FielderTask.FieldBall or FielderTask.Chase).OrderBy(m => m.T0).ToArray();
                if (fly is null || legs.Length == 0 || t.FielderStarts is not { } starts || !starts.TryGetValue(legs[0].Role, out var from)) continue;
                if (margin >= 0) { if (RunningCatchThrows.FindCarry(t) is not null) onTheRun++; continue; }
                if (Dist(from, fly.To) < 3.0) continue;
                missed++;
                if (legs[0].T1 <= fly.T1 + 1e-6 && Dist(legs[0].To, fly.To) < 1.0) waiting++;
                if (legs[0].T0 - fly.T0 > 0.5) lateStart++;
            }
        }
        _out.WriteLine($"{games}試合 捕れなかった外野フライ {missed}・落下点で待つ {waiting}・出足0.5秒超 {lateStart}・下がりながら捕る {onTheRun}");
        Assert.True(missed > 200);
        Assert.True(waiting <= missed * 0.005, $"落下点で待っているのに捕らない {waiting}/{missed}");
        Assert.Equal(0, lateStart);
        Assert.InRange(onTheRun / (double)games, 0.8, 4.0);
    }

    private static double Dist(TimelinePoint a, TimelinePoint b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));
}
