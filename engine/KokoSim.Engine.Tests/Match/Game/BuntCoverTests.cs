using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// バントの送球を受ける野手が塁に着く時刻（issue #3539）。球だけ先に着いても、踏む野手がいなければアウトにならない。
/// 判定と絵が同じ時刻（<see cref="BuntResolver.CoverAtSeconds"/>）を使う。
/// </summary>
public sealed class BuntCoverTests
{
    private static readonly BaserunningCoefficients C = new();
    private static readonly FieldGeometry Field = new();
    private static readonly FieldingCoefficients FieldingCoeff = new();
    /// <summary>一塁手と三塁手が前へ出たバントシフトの形（標準の位置だと、この2人がバントを捕る場面がほとんど出ない）。</summary>
    private static readonly IReadOnlyList<Fielder> Fielders = Field.StandardAlignment()
        .Select(f => f.Position is FieldPosition.FirstBase or FieldPosition.ThirdBase ? f with { Location = f.Location * 0.5 } : f).ToList();
    private static readonly Player Batter = new() { Bunt = 50, Speed = 50 };

    /// <summary>一塁側の前へ転がり、<paramref name="by"/> が接触の <paramref name="at"/> 秒後に拾ったバント。</summary>
    private static BuntResolver.BuntFielding FieldedBy(FieldPosition by, double x = 6.0, double at = 1.6)
        => new(by, new HomePlaySituation(new Vector3D(x, 0, 9.0), at, 33.0, 50, 50), 8.0, 30.0);

    /// <summary><paramref name="role"/> を、<paramref name="basePoint"/> から <paramref name="metres"/> だけ外野側へ離した守備。</summary>
    private static List<Fielder> WithCoverAt(FieldPosition role, Vector3D basePoint, double metres)
        => Fielders.Select(f => f.Position == role ? f with { Location = new Vector3D(basePoint.X, 0, basePoint.Z + metres) } : f).ToList();

    [Theory]
    [InlineData(FieldPosition.FirstBase, 1, FieldPosition.SecondBase)]
    [InlineData(FieldPosition.Pitcher, 1, FieldPosition.FirstBase)]
    [InlineData(FieldPosition.ThirdBase, 3, FieldPosition.Shortstop)]
    [InlineData(FieldPosition.Pitcher, 3, FieldPosition.ThirdBase)]
    [InlineData(FieldPosition.Pitcher, 2, FieldPosition.SecondBase)]
    public void CoverRole_IsNeverTheFielderWhoThrows(FieldPosition thrower, int toBase, FieldPosition cover)
        => Assert.Equal(cover, BuntResolver.CoverRole(thrower, toBase));

    [Fact]
    public void CoverAtSeconds_IsTheRunFromTheChargedPositionToTheBase()
    {
        var far = WithCoverAt(FieldPosition.SecondBase, Field.FirstBase, 21.0);
        var speed = far.First(f => f.Position == FieldPosition.SecondBase).Attributes.SprintSpeedMps;
        var at = BuntResolver.CoverAtSeconds(far, FieldedBy(FieldPosition.FirstBase), 1, Field, C);
        // 立つ所は塁の中心から送球元へ0.4m寄る＝走る距離は 21m の前後0.4m以内
        Assert.InRange(at * speed, 20.6, 21.4 + 1e-9);
    }

    [Fact]
    public void LateCover_MakesTheThrowToFirstLoseToTheBatterMoreOften()
    {
        var slow = FieldedBy(FieldPosition.FirstBase, at: 2.7);
        double Hit(double coverAt) => BuntResolver.InfieldHitProbability(Batter, safety: false, Handedness.Right, Field,
            slow with { CoverAtSeconds = coverAt }, C, FieldingCoeff);
        var arrive = HomePlayResolver.ResolveThrowPath(slow.Situation, Field.FirstBase, C).ArriveAtSeconds;
        Assert.InRange(Hit(0.0), 0.05, 0.60);   // 確率の上下の端に張り付いていない場面で比べる

        // 球より早く着くなら、いつ着いても変わらない
        Assert.Equal(Hit(0.0), Hit(arrive - 0.01), 12);
        // 遅れたぶんだけ、送球そのものが遅れたのと同じ重さで効く
        var late = Hit(arrive + 0.5);
        Assert.True(late > Hit(0.0), $"カバーが0.5秒遅れても内野安打が増えない {Hit(0.0):F3}→{late:F3}");
        Assert.Equal(BuntResolver.InfieldHitProbability(Batter, false, Handedness.Right, Field, slow, C, FieldingCoeff, throwNoiseSeconds: 0.5), late, 12);
    }

    [Fact]
    public void Resolve_CountsTheCover_WhenTheFirstBasemanFieldsTheBunt()
    {
        (int Hits, int Fielded) Run(IReadOnlyList<Fielder> fielders)
        {
            var hits = 0; var n = 0;
            for (var seed = 0UL; seed < 6000; seed++)
            {
                var r = BuntResolver.Resolve(Batter, PitcherAttributes.LeagueAverage, 0.0, 0.0, false, null, null, null, Field, fielders,
                    FieldingCoeff, C, new Xoshiro256Random(seed), out _, out var fielding);
                if (fielding is not { Fielder: FieldPosition.FirstBase }) continue;
                n++; if (r == BuntResult.InfieldHit) hits++;
            }
            return (hits, n);
        }
        var near = Run(WithCoverAt(FieldPosition.SecondBase, Field.FirstBase, 8.0));
        var far = Run(WithCoverAt(FieldPosition.SecondBase, Field.FirstBase, 32.0));
        Assert.True(near.Fielded > 200, $"一塁手が捕るバントが少なすぎる {near.Fielded}");
        Assert.Equal(near.Fielded, far.Fielded);   // だれが捕るかは変わらない
        Assert.True(far.Hits > near.Hits * 2 + 20, $"二塁手が遠くても内野安打が増えない 近{near.Hits} 遠{far.Hits}（{near.Fielded}本）");
    }

    /// <summary>三塁に入る遊撃手が間に合わないなら、守備は三塁へ投げない（だれもいない塁へ投げる判断をしない）。</summary>
    [Fact]
    public void Resolve_DoesNotThrowToThird_WhenNobodyCanCoverIt()
    {
        var r1 = new Player { Speed = 50 }; var r2 = new Player { Speed = 5 };
        int ThirdForces(IReadOnlyList<Fielder> fielders)
        {
            var n = 0;
            for (var seed = 0UL; seed < 6000; seed++)
            {
                var r = BuntResolver.Resolve(Batter, PitcherAttributes.LeagueAverage, 0.0, 0.0, false, r1, r2, null, Field, fielders,
                    FieldingCoeff, C, new Xoshiro256Random(seed), out _, out var fielding);
                if (fielding is { Fielder: FieldPosition.ThirdBase } && r == BuntResult.ForceOutAtThird) n++;
            }
            return n;
        }
        var near = ThirdForces(WithCoverAt(FieldPosition.Shortstop, Field.ThirdBase, 5.0));
        var far = ThirdForces(WithCoverAt(FieldPosition.Shortstop, Field.ThirdBase, 45.0));
        Assert.True(near > 20, $"遊撃手が近いときの三塁封殺が少なすぎる {near}");
        Assert.Equal(0, far);
    }

    [Theory]
    [InlineData(BuntResult.SacrificeSuccess)]
    [InlineData(BuntResult.InfieldHit)]
    public void Timeline_HoldsTheThrowUntilTheCoverIsOnFirst(BuntResult result)
    {
        var far = WithCoverAt(FieldPosition.SecondBase, Field.FirstBase, 28.0);
        var fielding = FieldedBy(FieldPosition.FirstBase);
        fielding = fielding with { CoverAtSeconds = BuntResolver.CoverAtSeconds(far, fielding, 1, Field, C) };
        var path = HomePlayResolver.ResolveThrowPath(fielding.Situation, Field.FirstBase, C);
        Assert.True(fielding.CoverAtSeconds > path.ArriveAtSeconds + 0.3, "カバーが遅れる場面になっていない");

        var tl = TimelineBuilder.BuildBunt(Batter, far, result, null, null, null, result == BuntResult.InfieldHit ? Batter : null, null, null, C, Field, fielding: fielding);

        AssertReceiverIsOnTheBase(tl);
        var thrown = tl.Ball.Single(b => b.Kind == BallSegmentKind.Throw);
        // 投げるのを待つ＝球の速さは変えない
        Assert.Equal(path.ArriveAtSeconds - path.ReleaseAtSeconds, thrown.T1 - thrown.T0, 9);
        Assert.True(thrown.T1 >= TimelineBuilder.ContactAt + fielding.CoverAtSeconds - 1e-9);
    }

    [Fact]
    public void Timeline_HoldsTheThrowUntilTheCoverIsOnThird()
    {
        var far = WithCoverAt(FieldPosition.Shortstop, Field.ThirdBase, 28.0);
        var fielding = FieldedBy(FieldPosition.ThirdBase, x: -6.0);
        fielding = fielding with { CoverAtSeconds = BuntResolver.CoverAtSeconds(far, fielding, 3, Field, C) };
        var tl = TimelineBuilder.BuildBunt(Batter, far, BuntResult.ForceOutAtThird, new Player(), new Player(), null, Batter, new Player(), null, C, Field, fielding: fielding);
        AssertReceiverIsOnTheBase(tl);
    }

    private static void AssertReceiverIsOnTheBase(PlayTimeline tl)
    {
        foreach (var t in tl.Ball.Where(b => b.Kind == BallSegmentKind.Throw))
        {
            var cover = tl.Moves.Single(m => m.Role == t.ToRole && m.Task == FielderTask.CoverBase);
            Assert.True(cover.T1 <= t.T1 + 1e-9, $"受ける{t.ToRole}が球より{cover.T1 - t.T1:F2}秒遅れて塁に着く");
        }
    }
}
