using System.Collections.Generic;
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
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Match.Fielding;

/// <summary>
/// 止まりかけのゴロを素手でつかんで一塁へ投げる場面（issue #3291・オーナー承認 2026-12-26）。走りながら投げる場面のうち、
/// 捕る瞬間の球が遅いときだけ素手になり、捕ってから投げるまでがグラブ版より決まった秒だけ短い。
/// ほかの場面の秒・捕る時刻・失策・乱数を引く回数は変えない。
/// </summary>
public sealed class BareHandPickupTests
{
    private readonly ITestOutputHelper _out;
    public BareHandPickupTests(ITestOutputHelper output) => _out = output;

    private static readonly FieldGeometry Field = new();
    private static readonly Aerodynamics Aero = new();
    private static readonly FieldingCoefficients Coeff = new();
    /// <summary>素手を切った係数（＝この issue の前と同じ）。</summary>
    private static readonly FieldingCoefficients Glove = new() { BareHandMaxBallSpeedMps = 0.0 };

    private static IReadOnlyList<Fielder> Alignment(int display)
        => Field.StandardAlignment().Select(f => f with
        {
            Attributes = new Player { Name = "x", Position = f.Position, Fielding = display }.ToFielder(new AbilityEffectCoefficients()),
        }).ToList();

    /// <summary>三遊間〜三塁線の緩いゴロを総当たりし、同じ打球・同じシードを素手あり／なしで解く。
    /// <c>NextDraw</c> は解いた後に引いた次の乱数＝引いた回数が同じなら一致する。</summary>
    private static IEnumerable<(FieldingPlay Now, FieldingPlay Glove, double NextNow, double NextGlove)> SlowGrounders(int display)
    {
        var fielders = Alignment(display);
        for (var ev = 6.0; ev <= 26.0; ev += 2.0)
        for (var bearing = -40.0; bearing <= -8.0; bearing += 4.0)
        for (ulong s = 1; s <= 6; s++)
        {
            var ball = new BattedBall { ExitVelocityMps = ev, LaunchAngleDeg = -6.0, BearingDeg = bearing };
            var seed = s * 7919 + (ulong)(ev * 100) + (ulong)((bearing + 90) * 10);
            var r1 = new Xoshiro256Random(seed);
            var r2 = new Xoshiro256Random(seed);
            var now = FieldingResolver.ResolveDetailed(ball, Field, Aero, BatterAttributes.LeagueAverage, fielders, Coeff, r1);
            var glove = FieldingResolver.ResolveDetailed(ball, Field, Aero, BatterAttributes.LeagueAverage, fielders, Glove, r2);
            yield return (now, glove, r1.NextDouble(), r2.NextDouble());
        }
    }

    [Fact]
    public void OnlySlowBallsInRunningThrows()
    {
        var max = Coeff.BareHandMaxBallSpeedMps;
        Assert.True(max > 0.0, "素手の場面が無効になっている");
        Assert.True(FieldingResolver.IsBareHand(runningThrow: true, max - 0.01, Coeff));
        Assert.False(FieldingResolver.IsBareHand(runningThrow: true, max, Coeff));
        Assert.False(FieldingResolver.IsBareHand(runningThrow: false, 0.0, Coeff));
    }

    [Theory]
    [InlineData(20)]
    [InlineData(50)]
    [InlineData(90)]
    public void BareHand_ThrowArrivesEarlierByTheSavingOnly(int display)
    {
        int bare = 0, gloveRunning = 0, other = 0;
        foreach (var (now, glove, n1, n2) in SlowGrounders(display))
        {
            Assert.False(glove.BareHand);
            Assert.Equal(glove.RunningThrow, now.RunningThrow);
            Assert.Equal(glove.FieldedAtSeconds, now.FieldedAtSeconds);
            Assert.Equal(glove.FieldedX, now.FieldedX);
            if (now.BareHand) Assert.True(now.RunningThrow, "走りながら投げない場面に素手の印が付いた");
            // 早まってセーフ→アウトに変わった打球は失策の抽選が始まる＝引く回数が変わるのは当然なので、結果が同じものだけ比べる
            if (now.Result == glove.Result && now.ErrorKind == glove.ErrorKind) Assert.Equal(n2, n1);
            if (now.ThrowArriveSeconds is not { } arrive || glove.ThrowArriveSeconds is not { } arriveGlove) continue;
            if (now.BareHand)
            {
                Assert.Equal(Coeff.BareHandTransferSavingSeconds, arriveGlove - arrive, 9);
                Assert.Equal(glove.FirstThrowSpeedMps, now.FirstThrowSpeedMps);   // 送球の速さは同じ
                bare++;
            }
            else
            {
                Assert.Equal(arriveGlove, arrive);
                if (now.RunningThrow) gloveRunning++; else other++;
            }
        }
        _out.WriteLine($"守備{display}: 素手 {bare}・グラブで走りながら投げる {gloveRunning}・ほか {other}");
        Assert.True(bare >= 10, $"素手の場面が {bare} 件しか見つからない");
        Assert.True(gloveRunning >= 10, $"グラブ版の場面が {gloveRunning} 件しか見つからない");
        Assert.True(other >= 10, $"対象外の場面が {other} 件しか見つからない");
    }

    [Fact]
    public void Mark_ReachesPlaybackOnlyWithTheRunningThrow()
    {
        var fielders = Alignment(80);
        int bare = 0, glove = 0;
        foreach (var (play, _, _, _) in SlowGrounders(80))
        {
            if (play.ThroughInfield || play.FielderRole is null || play.IsFly) continue;
            var pb = PlayTimelineAdapter.ToPlaybackPlay(TimelineBuilder.BuildBattedBall(play, fielders, Field, null, runnersOn: false,
                TimelineBuilder.DescribeResult(play)));
            Assert.Equal(play.BareHand && pb.RunningThrowBy is not null, pb.BareHandPickup);
            if (pb.BareHandPickup) bare++;
            else if (pb.RunningThrowBy is not null) glove++;
        }
        Assert.True(bare >= 10, $"素手の印が {bare} 件しか届いていない");
        Assert.True(glove >= 10, $"グラブ版の印が {glove} 件しか届いていない");
    }
}
