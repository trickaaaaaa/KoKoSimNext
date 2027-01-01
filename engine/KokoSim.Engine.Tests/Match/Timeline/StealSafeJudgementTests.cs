using System.Linq;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>盗塁が成功したときも判定イベント「セーフ」を積む（issue #1790）。盗塁死の「アウト」は従来どおり。</summary>
public sealed class StealSafeJudgementTests
{
    private static readonly BaserunningCoefficients C = new();
    private static readonly FieldGeometry Field = new();
    private static readonly Player Runner = new() { Speed = 80, Steal = 75 };
    private static readonly Player Catcher = new() { Position = FieldPosition.Catcher, ArmStrength = 60 };

    [Theory]
    [InlineData(StealTarget.Second)]
    [InlineData(StealTarget.Third)]
    public void SafeSteal_HasSafeJudgementAtRunnerArrival(StealTarget target)
    {
        var tl = TimelineBuilder.BuildSteal(Runner, Catcher, StealResult.Safe, C, Field, target);
        var j = Assert.Single(tl.Judgements);
        Assert.Equal(JudgementKind.Safe, j.Kind);
        Assert.Equal("走", j.Label);
        Assert.Equal(tl.Runners.Single().T1, j.T, 6);
        Assert.True(j.BaseCall);
    }

    [Fact]
    public void CaughtStealing_StillHasOutJudgement()
    {
        var tl = TimelineBuilder.BuildSteal(Runner, Catcher, StealResult.CaughtStealing, C, Field);
        var j = Assert.Single(tl.Judgements);
        Assert.Equal(JudgementKind.Out, j.Kind);
        Assert.False(j.BaseCall);
    }

    [Fact]
    public void DoubleSteal_DoesNotAddJudgementForScorer()
    {
        var scorer = new Player { Speed = 80, Steal = 70 };
        var tl = TimelineBuilder.BuildSteal(Runner, Catcher, StealResult.Safe, C, Field, doubleStealScorer: scorer);
        var j = Assert.Single(tl.Judgements);
        Assert.Equal("走", j.Label);
    }

    [Fact]
    public void CloseCall_OnlyWhenGapBelowMargin()
    {
        var close = TimelineBuilder.BuildSteal(Runner, Catcher, StealResult.Safe, C, Field,
            runnerSeconds: 3.0, defenseSeconds: 3.05);
        var wide = TimelineBuilder.BuildSteal(Runner, Catcher, StealResult.Safe, C, Field,
            runnerSeconds: 3.0, defenseSeconds: 3.5);
        Assert.True(close.Judgements.Single().CloseCall);
        Assert.False(wide.Judgements.Single().CloseCall);
    }

    [Fact]
    public void SafeJudgement_ReachesPlaybackAndIsShownAtArrival()
    {
        var tl = TimelineBuilder.BuildSteal(Runner, Catcher, StealResult.Safe, C, Field);
        var play = PlayTimelineAdapter.ToPlaybackPlay(tl);
        var arrive = tl.Runners.Single().T1;
        var shown = PlaybackEvaluator.JudgementAt(play, arrive + 0.1, 0.6);
        Assert.Equal(JudgementKind.Safe, shown!.Value.Kind);
        Assert.True(play.Judgements.Single().BaseCall);
        Assert.True(PlaybackEvaluator.LastJudgementEndTime(play, 0.6)!.Value <= play.Dur);
    }
}

/// <summary>捕手が送球した盗塁は、セーフでもアウトでも滑り込む（issue #3608）。滑るかどうか・カメラで、判定の前に結果が分からない。</summary>
public sealed class StealSlideTests
{
    private static readonly BaserunningCoefficients C = new();
    private static readonly FieldGeometry Field = new();
    private static readonly Player Runner = new() { Speed = 80, Steal = 75 };
    private static readonly Player Catcher = new() { Position = FieldPosition.Catcher, ArmStrength = 60 };

    [Theory]
    [InlineData(StealTarget.Second, StealResult.Safe)]
    [InlineData(StealTarget.Second, StealResult.CaughtStealing)]
    [InlineData(StealTarget.Third, StealResult.Safe)]
    [InlineData(StealTarget.Third, StealResult.CaughtStealing)]
    public void Stealer_AlwaysSlides(StealTarget target, StealResult result)
    {
        var tl = TimelineBuilder.BuildSteal(Runner, Catcher, result, C, Field, target);
        Assert.True(tl.Runners.Single().Slide);
        Assert.True(PlayTimelineAdapter.ToPlaybackPlay(tl).Runners.Single().Segs.Single().Slide);
    }

    [Fact]
    public void OtherRunnerOfADoubleSteal_DoesNotSlide()
    {
        var home = TimelineBuilder.BuildSteal(Runner, Catcher, StealResult.Safe, C, Field, doubleStealScorer: Runner);
        var second = TimelineBuilder.BuildSteal(Runner, Catcher, StealResult.Safe, C, Field, StealTarget.Third, trailingRunner: Runner);
        foreach (var tl in new[] { home, second })
        {
            Assert.True(tl.Runners.Single(r => r.Label == "走").Slide);
            Assert.False(tl.Runners.Single(r => r.Label == "重盗").Slide);
        }
    }

    /// <summary>同じ秒の盗塁なら、走者が着くまでのカメラは成功でも失敗でも同じ。</summary>
    [Fact]
    public void CameraBeforeTheArrival_IsTheSameForSafeAndOut()
    {
        var safe = PlayTimelineAdapter.ToPlaybackPlay(TimelineBuilder.BuildSteal(Runner, Catcher, StealResult.Safe, C, Field,
            runnerSeconds: 3.6, defenseSeconds: 3.7));
        var run = safe.Runners.Single();
        var caught = safe with { Runners = new[] { run with { Segs = run.Segs.Select(s => s with { OutAtEnd = true }).ToArray() } } };
        var planSafe = CameraPlanBuilder.Build(safe);
        var planCaught = CameraPlanBuilder.Build(caught);
        for (var t = 0.0; t < 3.6; t += 0.1)
            Assert.Equal(CameraEvaluator.ViewportAt(planCaught, t), CameraEvaluator.ViewportAt(planSafe, t));
    }

    /// <summary>受け手と球の終点は、ベースの真ん中から、走者の来る側と反対へ外れる（滑り込んだ走者と重ならない）。</summary>
    [Theory]
    [InlineData(StealTarget.Second, FieldPosition.Shortstop)]
    [InlineData(StealTarget.Third, FieldPosition.ThirdBase)]
    public void Receiver_StandsPastTheBag(StealTarget target, FieldPosition receiver)
    {
        var tl = TimelineBuilder.BuildSteal(Runner, Catcher, StealResult.Safe, C, Field, target);
        var leg = tl.Runners.Single();
        var at = tl.Moves.Single(m => m.Role == receiver).To;
        double Dist(TimelinePoint a, TimelinePoint b) => System.Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));
        Assert.Equal(TimelineBuilder.StealReceiverPastBagM, Dist(at, leg.To), 6);
        Assert.Equal(Dist(leg.From, leg.To) + TimelineBuilder.StealReceiverPastBagM, Dist(leg.From, at), 6);
        Assert.Equal(at, tl.Ball[^1].To);
    }
}

/// <summary>撮影用の強制: 走者二塁のみで StealSuccess/StealCaught を予約すると三盗が起きる（issue #1790）。</summary>
public sealed class ForcedThirdStealTests
{
    private static Player Pos(FieldPosition pos) => new()
    {
        Position = pos, Contact = 50, Power = 50, LaunchTendency = 50, Discipline = 50,
        Speed = 50, ArmStrength = 50, Fielding = 50, Catching = 50, Steal = 50, Lead = 50,
    };

    private static KokoSim.Engine.Match.Game.Team Team(string name) => new()
    {
        Name = name,
        BattingOrder = new System.Collections.Generic.List<Player>
        {
            Pos(FieldPosition.Catcher), Pos(FieldPosition.FirstBase), Pos(FieldPosition.SecondBase),
            Pos(FieldPosition.ThirdBase), Pos(FieldPosition.Shortstop), Pos(FieldPosition.LeftField),
            Pos(FieldPosition.CenterField), Pos(FieldPosition.RightField),
            Pos(FieldPosition.Pitcher) with { Name = name + "P", Pitching = PitcherAttributes.LeagueAverage },
        },
        PitcherSlot = 8,
    };

    [Theory]
    [InlineData(ForcedOutcome.StealSuccess, JudgementKind.Safe)]
    [InlineData(ForcedOutcome.StealCaught, JudgementKind.Out)]
    public void Force_OnSecondOnly_StealsThird(ForcedOutcome force, JudgementKind expected)
    {
        var start = new ScenarioStart { Inning = 1, IsTop = true, Outs = 0, OnSecond = true };
        var prog = new MatchProgression(Team("A"), Team("H"),
            new GameContext { CaptureTimelines = true, CapturePitches = true }, 20260736, start);
        prog.ForceNext(force);
        Assert.Equal(AdvancePitchResult.Pitch, prog.AdvancePitch());   // 最初の采配窓
        Assert.Equal(AdvancePitchResult.Pitch, prog.AdvancePitch());   // 初球を投げる
        var play = prog.LastPitch!.StealPlay;
        Assert.NotNull(play);
        Assert.Equal(expected, Assert.Single(play!.Judgements).Kind);
        Assert.Equal(expected == JudgementKind.Safe, prog.LastPitch.BaseThird);
    }
}
