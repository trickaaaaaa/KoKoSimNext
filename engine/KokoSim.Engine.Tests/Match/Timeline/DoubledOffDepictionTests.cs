using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// 飛び出し（DoubledOff）の絵（issue fly-out-runner-dp-table-and-doubled-off-depiction）。
/// 一塁走者は二塁方向へ飛び出し→捕球で反転→一塁へ戻る（Returning）。憤死は戻し送球の到達で Out 判定、
/// 帰塁セーフも「飛び出して戻った」レッグを持つ。戻し送球は捕球点→一塁の Throw セグメント。
/// </summary>
public sealed class DoubledOffDepictionTests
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

    private static PlayTimeline FlyTimeline() => TimelineBuilder.BuildBattedBall(
        ShallowFlyOut(), Field.StandardAlignment(), Field, null, runnersOn: true,
        TimelineBuilder.DescribeResult(ShallowFlyOut()));

    private static TimelinePoint First => new(Field.FirstBase.X, Field.FirstBase.Z);

    private static PlayTimeline Build(bool doubledOff, out RunnerMove move)
    {
        var r1 = new Player { Speed = 40 };
        move = new RunnerMove(r1, 1, 1, Out: doubledOff)
        {
            DoubledOffThrowArriveSeconds = 2.2 + 1.2, DoubledOffLeadM = 10.0, DoubledOffMaxLeadM = 12.0, CloseCall = !doubledOff,
        };
        var moves = new List<RunnerMove> { move };
        var tl = TimelineBuilder.AppendRunnerLegs(FlyTimeline(), moves, Field, Baserunning, Fielding, flyCaughtAtSeconds: 2.2);
        return TimelineBuilder.AppendDoubledOffThrow(tl, ShallowFlyOut(), moves, Field, Baserunning);
    }

    [Fact]
    public void DoubledOff_RunnerBreaksTowardSecond_ReversesAtCatch_AndIsOutReturning()
    {
        var tl = Build(doubledOff: true, out var move);
        var legs = tl.Runners.Where(l => l.Label == "走1").OrderBy(l => l.T0).ToList();
        Assert.NotEmpty(legs);

        // 二塁方向へ出るレッグ（To が一塁より二塁寄り）があり、最大リード（12m＋二次リード）まで出る
        var toward = legs.OrderByDescending(l => Dist(l.To, First)).First();
        Assert.True(Dist(toward.To, First) > Dist(toward.From, First));
        Assert.Equal(12.0, Dist(toward.To, First), 3);
        Assert.True(toward.T1 <= TimelineBuilder.ContactAt + 1.0 + 1e-9, "コミット上限より後まで飛び出し続けている");
        // 折り返し点から捕球まで塁の方へ戻り（10m の点）、捕球＋判断遅延で反転する
        var retreat = legs.First(l => l.T0 >= toward.T1 - 1e-9 && l.To != l.From);
        Assert.Equal(10.0, Dist(retreat.To, First), 3);
        Assert.Equal(TimelineBuilder.ContactAt + 2.2, retreat.T1, 6);

        // 反転は捕球＋判断遅延から。帰塁レッグは Returning・終端で Out
        var back = legs.Last();
        Assert.True(back.Returning);
        Assert.True(back.OutAtEnd);
        Assert.Equal(First, back.To);
        Assert.Equal(TimelineBuilder.ContactAt + 2.2 + Baserunning.DoubledOffReverseSeconds, back.T0, 6);
        // 戻りの尺は判定と同じ「リード÷脚力」
        var speed = move.Runner.ToFielder(Baserunning.AbilityEffect).SprintSpeedMps;
        Assert.Equal(back.T0 + 10.0 / speed, back.T1, 6);
        // 全レッグが連続（同一走者が瞬間移動しない）
        for (var i = 1; i < legs.Count; i++) Assert.Equal(legs[i - 1].To, legs[i].From);

        // Out 判定は戻し送球の到達（判定の守備所要）で確定
        var j = Assert.Single(tl.Judgements, j => j.Label == "走1");
        Assert.Equal(JudgementKind.Out, j.Kind);
        Assert.Equal(TimelineBuilder.ContactAt + 2.2 + 1.2, j.T, 6);

        // 戻し送球: 捕球点→一塁・投げ手は捕った中堅手
        var thr = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Throw && b.ToBase == "first");
        Assert.Equal(FieldPosition.CenterField, thr.FromRole);
        Assert.Equal(First, thr.To);
        Assert.True(thr.T0 >= TimelineBuilder.ContactAt + 2.2);
        Assert.Equal(TimelineBuilder.ContactAt + 2.2 + 1.2 - Baserunning.DoubledOffTagSeconds, thr.T1, 6);
    }

    [Fact]
    public void SafeReturn_IsDepictedToo_WithoutAnOut()
    {
        var tl = Build(doubledOff: false, out _);
        var legs = tl.Runners.Where(l => l.Label == "走1").ToList();
        Assert.NotEmpty(legs);
        Assert.DoesNotContain(legs, l => l.OutAtEnd);
        Assert.Contains(legs, l => l.Returning && l.To == First);
        // 際どい帰塁はセーフ判定を出す
        var j = Assert.Single(tl.Judgements, j => j.Label == "走1");
        Assert.Equal(JudgementKind.Safe, j.Kind);
        Assert.True(j.CloseCall);
    }

    [Fact]
    public void ReturnThrowToFirst_EvenWhenARunnerScoresOnTheSamePlay()
    {
        // issue #2621: 戻し送球を使う帰塁の勝負がある打席は、三塁走者が還っても球は帰塁の塁（一塁）へ1本だけ。
        var r1 = new Player { Speed = 40 };
        var r3 = new Player { Speed = 60 };
        var moves = new List<RunnerMove>
        {
            new(r3, 3, 4, Out: false) { TagUpCatchAtSeconds = 2.2 },
            new(r1, 1, 1, Out: false) { DoubledOffThrowArriveSeconds = 4.1, DoubledOffLeadM = 10.0, CloseCall = true },
        };
        var tl = TimelineBuilder.AppendRunnerLegs(FlyTimeline(), moves, Field, Baserunning, Fielding, flyCaughtAtSeconds: 2.2);
        var before = tl.Ball.Count;
        tl = TimelineBuilder.AppendDoubledOffThrow(tl, ShallowFlyOut(), moves, Field, Baserunning);
        Assert.Equal(before + 1, tl.Ball.Count);
        var thr = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Throw && b.ToBase == "first");
        Assert.Equal(First, thr.To);
    }

    [Fact]
    public void NoThrow_SacrificeFlyWithoutReturnContest()
    {
        // 帰塁の勝負に送球を使わない犠飛の絵は変わらない（戻し送球を積まない）。
        var r3 = new Player { Speed = 60 };
        var moves = new List<RunnerMove> { new(r3, 3, 4, Out: false) { TagUpCatchAtSeconds = 2.2 } };
        var tl = TimelineBuilder.AppendRunnerLegs(FlyTimeline(), moves, Field, Baserunning, Fielding, flyCaughtAtSeconds: 2.2);
        var before = tl.Ball.Count;
        tl = TimelineBuilder.AppendDoubledOffThrow(tl, ShallowFlyOut(), moves, Field, Baserunning);
        Assert.Equal(before, tl.Ball.Count);
    }

    /// <summary>捕った打球と、飛び出した走者の戻り（送球は捕球から <paramref name="throwSeconds"/> 秒でタッチまで終わる）の絵。</summary>
    private static PlayTimeline Caught(FieldPosition by, double x, double z, double hang, int baseNo, double throwSeconds)
    {
        var play = new FieldingPlay
        {
            Result = BattedBallResult.Out, IsFly = true, LandingX = x, LandingZ = z, HangTimeSeconds = hang, ApexHeightM = 3.0,
            RangeM = Math.Sqrt(x * x + z * z), BearingDeg = Math.Atan2(x, z) * 180.0 / Math.PI, FielderRole = by,
            FieldedAtSeconds = hang, BatterToFirstSeconds = 4.2,
        };
        var moves = new List<RunnerMove>
        {
            new(new Player { Speed = 40 }, baseNo, baseNo, Out: true)
                { DoubledOffThrowArriveSeconds = hang + throwSeconds, DoubledOffLeadM = 10.0, DoubledOffMaxLeadM = 12.0 },
        };
        var tl = TimelineBuilder.BuildBattedBall(play, Field.StandardAlignment(), Field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        tl = TimelineBuilder.AppendRunnerLegs(tl, moves, Field, Baserunning, Fielding, flyCaughtAtSeconds: hang);
        return TimelineBuilder.AppendDoubledOffThrow(tl, play, moves, Field, Baserunning);
    }

    private static double DistanceAt(PlayTimeline tl, FieldPosition role, double t, TimelinePoint bag)
    {
        var at = PlaybackEvaluator.FielderAt(PlayTimelineAdapter.ToPlaybackPlay(tl), role, t).Pos;
        return Math.Sqrt(Math.Pow(at.X - bag.X, 2) + Math.Pow(at.Y - bag.Z, 2));
    }

    /// <summary>戻し送球が着くとき、受け手がその塁に居る（issue #3540）。直す前は、遊撃手が捕ると三塁手が守備位置に立ったままだった。</summary>
    [Theory]
    [InlineData(FieldPosition.Shortstop, -13.0, 36.0, 1.2, 3, 1.4)]     // 遊撃手のライナー→三塁（陣形表に三塁へ入る野手がいない）
    [InlineData(FieldPosition.SecondBase, 11.0, 37.0, 1.2, 3, 1.8)]
    [InlineData(FieldPosition.Shortstop, -8.0, 49.0, 2.5, 2, 0.8)]      // 遊撃手の後ろの飛球→二塁（二塁手は中継に出ていた）
    [InlineData(FieldPosition.FirstBase, 39.0, 36.0, 5.4, 1, 1.0)]      // 一塁手のファウルフライ→一塁（自分へ投げていた）
    [InlineData(FieldPosition.Shortstop, -13.0, 36.0, 1.2, 1, 1.9)]
    public void ReceiverIsOnTheBag_WhenTheReturnThrowArrives(FieldPosition by, double x, double z, double hang, int baseNo, double throwSeconds)
    {
        var tl = Caught(by, x, z, hang, baseNo, throwSeconds);
        var bagName = baseNo == 1 ? "first" : baseNo == 2 ? "second" : "third";
        var thr = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Throw && b.ToBase == bagName);
        Assert.NotEqual(thr.FromRole, thr.ToRole);
        Assert.InRange(DistanceAt(tl, thr.ToRole!.Value, thr.T1, thr.To), 0.0, 1.0);
        // 打つ前から塁へ向かわない
        Assert.All(tl.Moves.Where(m => m.Role == thr.ToRole), m => Assert.True(m.T0 >= TimelineBuilder.ContactAt - 1e-9));
    }

    /// <summary>一塁手が一塁の近くで捕ったライナーは、だれも間に合わなければ自分で踏む（自分へ投げない・issue #3540）。</summary>
    [Fact]
    public void FirstBaseman_StepsOnTheBagHimself_WhenNobodyCanCover()
    {
        var tl = Caught(FieldPosition.FirstBase, 18.0, 25.0, 1.0, 1, 1.1);
        Assert.DoesNotContain(tl.Ball, b => b.Kind == BallSegmentKind.Throw && b.ToBase == "first");
        var carry = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Carry && b.ToBase == "first");
        Assert.Equal(FieldPosition.FirstBase, carry.ToRole);
        Assert.Equal(TimelineBuilder.ContactAt + 1.0 + 1.1, carry.T1, 6);   // アウトの時刻は判定のまま
        Assert.InRange(DistanceAt(tl, FieldPosition.FirstBase, carry.T1, First), 0.0, 1.5);
    }

    [Theory]
    [InlineData(2, "second")]
    [InlineData(3, "third")]
    public void StealBreakRunnerOnSecondOrThird_ReturnsToItsOwnBase(int baseNo, string baseName)
    {
        // 三盗の二塁走者・重盗で本塁へ走った三塁走者（issue #1138）: 一塁走者と同じ飛び出し→反転→帰塁の絵。
        var runner = new Player { Speed = 40 };
        var moves = new List<RunnerMove>
        {
            new(runner, baseNo, baseNo, Out: true)
                { DoubledOffThrowArriveSeconds = 2.2 + 1.2, DoubledOffLeadM = 10.0, DoubledOffMaxLeadM = 12.0 },
        };
        var tl = TimelineBuilder.AppendRunnerLegs(FlyTimeline(), moves, Field, Baserunning, Fielding, flyCaughtAtSeconds: 2.2);
        tl = TimelineBuilder.AppendDoubledOffThrow(tl, ShallowFlyOut(), moves, Field, Baserunning);

        var ownBase = baseNo == 2 ? new TimelinePoint(Field.SecondBase.X, Field.SecondBase.Z)
                                  : new TimelinePoint(Field.ThirdBase.X, Field.ThirdBase.Z);
        var back = tl.Runners.Where(l => l.Label == "走1").OrderBy(l => l.T0).Last();
        Assert.True(back.Returning);
        Assert.True(back.OutAtEnd);
        Assert.Equal(ownBase, back.To);
        var thr = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Throw && b.ToBase == baseName);
        Assert.Equal(ownBase, thr.To);
    }

    private static double Dist(TimelinePoint a, TimelinePoint b)
        => System.Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));
}
