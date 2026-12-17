using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// 戻し送球が抜けたときの絵（issue #2327 A2/A3）。走者は飛び出し→捕球で反転→塁へ戻り、球が塁で抜けたのを見てから次の塁へ走る。
/// 戻し送球は捕球点→走者の塁へ投げられ、その塁で受け手が捕り損ねる（<see cref="TimelineBuilder.AppendWildThrowAtBase"/>）。
/// </summary>
public sealed class WildReturnThrowDepictionTests
{
    private static readonly FieldGeometry Field = new();
    private static readonly BaserunningCoefficients Baserunning = new();
    private static readonly FieldingCoefficients Fielding = new();

    private static FieldingPlay ShallowFlyOut() => new()
    {
        Result = BattedBallResult.Out, IsFly = true,
        LandingX = 5.0, LandingZ = 40.0, HangTimeSeconds = 2.2, ApexHeightM = 8.0,
        RangeM = 40.3, BearingDeg = 7.0, FielderRole = FieldPosition.CenterField,
        FieldedAtSeconds = 2.2, BatterToFirstSeconds = 4.2,
    };

    private static TimelinePoint P(Vector3D v) => new(v.X, v.Z);

    private static PlayTimeline Build(int fromBase, out RunnerMove move)
    {
        move = new RunnerMove(new Player { Speed = 40 }, fromBase, fromBase + 1, Out: false)
        {
            DoubledOffThrowArriveSeconds = 2.2 + 1.2, DoubledOffLeadM = 10.0, DoubledOffMaxLeadM = 12.0,
            WildThrowBy = FieldPosition.CenterField,
        };
        var moves = new List<RunnerMove> { move };
        var tl = TimelineBuilder.BuildBattedBall(ShallowFlyOut(), Field.StandardAlignment(), Field, null, runnersOn: true,
            TimelineBuilder.DescribeResult(ShallowFlyOut()));
        tl = TimelineBuilder.AppendRunnerLegs(tl, moves, Field, Baserunning, Fielding, flyCaughtAtSeconds: 2.2);
        return TimelineBuilder.AppendDoubledOffThrow(tl, ShallowFlyOut(), moves, Field, Baserunning);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Runner_GoesBackToTheBase_ThenRunsToTheNextAfterTheThrowArrives(int fromBase)
    {
        var tl = Build(fromBase, out var move);
        var basePt = fromBase switch { 1 => P(Field.FirstBase), 2 => P(Field.SecondBase), _ => P(Field.ThirdBase) };
        var nextPt = fromBase switch { 1 => P(Field.SecondBase), 2 => P(Field.ThirdBase), _ => new TimelinePoint(0, 0) };
        var legs = tl.Runners.Where(l => l.Label == "走1").OrderBy(l => l.T0).ToList();

        // 塁へ戻るレッグ（Returning・アウトにならない）
        var back = Assert.Single(legs, l => l.Returning);
        Assert.False(back.OutAtEnd);
        Assert.Equal(basePt, back.To);
        // 最後のレッグは塁→次の塁で、戻し送球が塁に着いてから出る
        var go = legs.Last();
        Assert.Equal(basePt, go.From);
        Assert.Equal(nextPt.X, go.To.X, 3);
        Assert.Equal(nextPt.Z, go.To.Z, 3);
        Assert.True(go.T0 >= TimelineBuilder.ContactAt + move.DoubledOffThrowArriveSeconds!.Value - 1e-9);
        // 瞬間移動しない
        for (var i = 1; i < legs.Count; i++) Assert.Equal(legs[i - 1].To, legs[i].From);
        // 戻りの勝負の「アウト」は立てない
        Assert.DoesNotContain(tl.Judgements, j => j.Label == "走1" && j.Kind == JudgementKind.Out);
    }

    [Theory]
    [InlineData(1, "first")]
    [InlineData(2, "second")]
    [InlineData(3, "third")]
    public void ReturnThrow_GoesToTheRunnersBase_AndIsRedrawnAsAMiss(int fromBase, string baseName)
    {
        var tl = Build(fromBase, out _);
        var throwSeg = tl.Ball.Last(s => s.Kind == BallSegmentKind.Throw && s.ToBase == baseName);

        // 塁の担当（決め打ち）を渡しても、捕り損ねるのは送球の宛先の野手（issue #2359）
        var byBase = fromBase switch { 1 => FieldPosition.FirstBase, 2 => FieldPosition.SecondBase, _ => FieldPosition.ThirdBase };
        var wild = TimelineBuilder.AppendWildThrowAtBase(tl, Field, baseName, byBase, null, "走1");
        var missed = Assert.Single(wild.Ball, s => s.MissedBy is not null);
        Assert.Equal(throwSeg.ToRole, missed.MissedBy);
        Assert.Contains(wild.Judgements, j => j.Kind == JudgementKind.Error);
        // 中堅のフライでは二塁は遊撃手がカバーする（二塁手は中継の位置にいる）
        if (fromBase == 2) Assert.Equal(FieldPosition.Shortstop, missed.MissedBy);
    }

    [Fact]
    public void WildReturnThrow_IsDrawn_EvenWhenAnotherRunnerScoresOnATagUp()
    {
        // 一・三塁のフライ: 一塁への戻し送球が抜けて一塁走者は二塁へ、三塁走者はタッチアップで生還（issue #2359）。
        // 別の走者の生還で先に抜けると、戻し送球も「エラー」も描かれなかった。
        var r1 = new RunnerMove(new Player { Speed = 40 }, 1, 2, Out: false)
        {
            DoubledOffThrowArriveSeconds = 2.2 + 1.2, DoubledOffLeadM = 10.0, DoubledOffMaxLeadM = 12.0,
            WildThrowBy = FieldPosition.CenterField,
        };
        var r3 = new RunnerMove(new Player { Speed = 60 }, 3, 4, Out: false) { TagUpCatchAtSeconds = 2.2 };
        var moves = new List<RunnerMove> { r3, r1 };
        var tl = TimelineBuilder.BuildBattedBall(ShallowFlyOut(), Field.StandardAlignment(), Field, null, runnersOn: true,
            TimelineBuilder.DescribeResult(ShallowFlyOut()));
        tl = TimelineBuilder.AppendRunnerLegs(tl, moves, Field, Baserunning, Fielding, flyCaughtAtSeconds: 2.2);
        tl = TimelineBuilder.AppendDoubledOffThrow(tl, ShallowFlyOut(), moves, Field, Baserunning);

        Assert.Contains(tl.Ball, s => s.Kind == BallSegmentKind.Throw && s.ToBase == "first");
        var wild = TimelineBuilder.AppendWildThrowAtBase(tl, Field, "first", FieldPosition.FirstBase, null, "走1");
        Assert.Contains(wild.Ball, s => s.MissedBy is not null);
        Assert.Contains(wild.Judgements, j => j.Kind == JudgementKind.Error);
    }
}
