using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Debugging;

/// <summary>
/// 強制発動 <see cref="ForcedOutcome.ThroughInfieldLeft"/> ほか（issue #1591 の撮影用）:
/// 初球が内野を抜ける単打になり、両側の内野手が打球を追う動きがタイムラインに出る。
/// </summary>
public sealed class ForcedThroughInfieldTests
{
    private static Player Pos(FieldPosition pos) => new()
    {
        Position = pos, Contact = 50 - AbilityScale.Delta, Power = 50 - AbilityScale.Delta, LaunchTendency = 50, Discipline = 50 - AbilityScale.Delta,
        Speed = 50 - AbilityScale.Delta, ArmStrength = 50 - AbilityScale.Delta, Fielding = 50 - AbilityScale.Delta, Catching = 50 - AbilityScale.Delta, Bunt = 50 - AbilityScale.Delta,
    };

    private static Team Team(string name)
    {
        var order = new List<Player>
        {
            Pos(FieldPosition.Catcher), Pos(FieldPosition.FirstBase), Pos(FieldPosition.SecondBase),
            Pos(FieldPosition.ThirdBase), Pos(FieldPosition.Shortstop), Pos(FieldPosition.LeftField),
            Pos(FieldPosition.CenterField), Pos(FieldPosition.RightField),
            Pos(FieldPosition.Pitcher) with { Name = name + "P", Pitching = PitcherAttributes.LeagueAverage },
        };
        return new Team { Name = name, BattingOrder = order, PitcherSlot = 8 };
    }

    [Theory]
    [InlineData(ForcedOutcome.ThroughInfieldLeft)]
    [InlineData(ForcedOutcome.ThroughInfieldMiddle)]
    [InlineData(ForcedOutcome.ThroughInfieldRight)]
    public void BallIsFound_ForEveryDirection(ForcedOutcome kind)
    {
        var field = new FieldGeometry();
        var ball = ForcedThroughInfieldBall.For(
            kind, field, new KokoSim.Engine.Match.Pitching.Aerodynamics(), field.StandardAlignment(), new FieldingCoefficients());
        Assert.NotNull(ball);
    }

    [Theory]
    [InlineData(ForcedOutcome.ThroughInfieldLeft, 1UL)]
    [InlineData(ForcedOutcome.ThroughInfieldMiddle, 1UL)]
    [InlineData(ForcedOutcome.ThroughInfieldRight, 1UL)]
    [InlineData(ForcedOutcome.ThroughInfieldLeft, 42UL)]
    public void FirstPitch_IsAThroughInfieldHit_WithTwoInfieldersChasing(ForcedOutcome force, ulong seed)
    {
        var prog = new MatchProgression(Team("A"), Team("H"), new GameContext { CaptureTimelines = true }, seed,
            new ScenarioStart { Inning = 1, IsTop = true, Outs = 0 });
        prog.ForceNext(force);
        Assert.Equal(AdvancePitchResult.Pitch, prog.AdvancePitch());
        Assert.Equal(AdvancePitchResult.PlateAppearance, prog.AdvancePitch());

        var play = prog.Current?.Play;
        Assert.NotNull(play);
        var infield = new[] { FieldPosition.FirstBase, FieldPosition.SecondBase, FieldPosition.ThirdBase, FieldPosition.Shortstop };
        var chasers = play!.Moves
            .Where(kv => infield.Contains(kv.Key) && kv.Value.Any(m => m.T0 < TimelineBuilder.ContactAt + 0.6))
            .Select(kv => kv.Key).ToList();
        Assert.True(chasers.Count >= 2, $"打球を追う内野手が2人未満: {string.Join(",", chasers)}");
    }

    /// <summary>
    /// 強制発動 <see cref="ForcedOutcome.SlowHandleGrounder"/>（送球へのステップの撮影用）: 初球が二塁ゴロになり、
    /// 二塁手が捕ってから約2秒（長い版は約2.9秒）持ってから一塁へ投げる＝表示側で立ち止まりを埋める芝居の撮影に使う。
    /// </summary>
    [Theory]
    [InlineData(ForcedOutcome.SlowHandleGrounder, 1UL, 1.9, 2.3, false)]
    [InlineData(ForcedOutcome.SlowHandleGrounder, 42UL, 1.9, 2.3, false)]
    [InlineData(ForcedOutcome.VerySlowHandleGrounder, 1UL, 2.7, 3.1, true)]
    public void SlowHandleGrounder_SecondBasemanHoldsTheBall(ForcedOutcome force, ulong seed, double holdMin, double holdMax, bool stepsAfterCatchTail)
    {
        var prog = new MatchProgression(Team("A"), Team("H"), new GameContext { CaptureTimelines = true }, seed,
            new ScenarioStart { Inning = 1, IsTop = true, Outs = 0 });
        prog.ForceNext(force);
        Assert.Equal(AdvancePitchResult.Pitch, prog.AdvancePitch());
        Assert.Equal(AdvancePitchResult.PlateAppearance, prog.AdvancePitch());

        var play = prog.Current!.Play!;
        Assert.True(HandleBobblePlanner.TryFindHold(play, out var fielder, out var catchT, out var releaseT));
        Assert.Equal(FieldPosition.SecondBase, fielder);
        Assert.InRange(releaseT - catchT, holdMin, holdMax);

        // 捕った形だけで待つなら、どちらも横歩きが足される
        Assert.NotSame(play, HandleBobblePlanner.ApplyStep(play, settleSeconds: 0.35, throwLeadSeconds: 0.76));
        // 捕球の収録の尻尾（収録により約1.0〜1.2秒）を流し切った後にも余るのは、長い版だけ
        var afterTail = HandleBobblePlanner.ApplyStep(play, settleSeconds: 1.2, throwLeadSeconds: 0.76);
        Assert.Equal(stepsAfterCatchTail, !ReferenceEquals(play, afterTail));
    }
    /// <summary>
    /// 強制発動 <see cref="ForcedOutcome.RecoveredWildThrowGrounder"/>（issue #1735 の撮影用）: 初球が二塁ゴロで、
    /// 一塁送球が逸れ、一塁手が拾い直して塁へ戻ってアウトになる。絵では一塁手がアウトの時刻に塁の上にいる。
    /// </summary>
    [Theory]
    [InlineData(1UL, false)]
    [InlineData(42UL, false)]
    [InlineData(1UL, true)]
    public void RecoveredWildThrowGrounder_FirstBasemanReturnsToTheBagForTheOut(ulong seed, bool runnerOnSecond)
    {
        var prog = new MatchProgression(Team("A"), Team("H"), new GameContext { CaptureTimelines = true }, seed,
            new ScenarioStart { Inning = 1, IsTop = true, Outs = 0, OnSecond = runnerOnSecond });
        prog.ForceNext(ForcedOutcome.RecoveredWildThrowGrounder);
        Assert.Equal(AdvancePitchResult.Pitch, prog.AdvancePitch());
        Assert.Equal(AdvancePitchResult.PlateAppearance, prog.AdvancePitch());

        var play = prog.Current!.Play!;
        var outJudge = Assert.Single(play.Judgements, j => j.Label == "打" && j.Kind == JudgementKind.Out);
        // 逸れた球を拾い直した打席＝一塁手が持ち運ぶ区間がある
        Assert.Contains(play.Ball, b => b.FromRole == FieldPosition.FirstBase && b.ToBase == "first");
        // アウトの瞬間に一塁手は一塁ベースの上にいる（issue #1735）
        var field = new FieldGeometry();
        var (pos, _) = PlaybackEvaluator.FielderAt(play, FieldPosition.FirstBase, outJudge.T + 0.01);
        Assert.InRange(System.Math.Sqrt((pos.X - field.FirstBase.X) * (pos.X - field.FirstBase.X) + (pos.Y - field.FirstBase.Z) * (pos.Y - field.FirstBase.Z)), 0.0, 0.5);
    }

    /// <summary>
    /// 強制発動 <see cref="ForcedOutcome.WildThrowFirstGrounder"/>（issue #2592 の撮影用）: 初球が二塁ゴロで、
    /// 一塁送球が大きく逸れて拾い直しが間に合わず、打者走者は一塁でアウトにならない。
    /// </summary>
    [Theory]
    [InlineData(1UL)]
    [InlineData(42UL)]
    public void WildThrowFirstGrounder_ThrowIsWildAndBecomesAnError(ulong seed)
    {
        var prog = new MatchProgression(Team("A"), Team("H"), new GameContext { CaptureTimelines = true }, seed,
            new ScenarioStart { Inning = 1, IsTop = true, Outs = 0 });
        prog.ForceNext(ForcedOutcome.WildThrowFirstGrounder);
        Assert.Equal(AdvancePitchResult.Pitch, prog.AdvancePitch());
        Assert.Equal(AdvancePitchResult.PlateAppearance, prog.AdvancePitch());

        var play = prog.Current!.Play!;
        Assert.DoesNotContain(play.Judgements, j => j.Label == "打" && j.Kind == JudgementKind.Out);
        Assert.NotNull(play.Ball.OfType<EndpointBallSegment>().FirstOrDefault(b => b.FromRole == FieldPosition.SecondBase && b.Kind == BallSegmentKind.Throw && b.ToBase == null));
        // 送球が逸れて回収にも間に合わない＝打者走者は一塁でアウトにならない
        Assert.NotEmpty(play.Judgements);
    }

    /// <summary>
    /// 強制発動 <see cref="ForcedOutcome.InfieldLineOut"/>（issue #1724 の撮影用）: 初球が、内野手が通り道で
    /// ノーバウンド捕球するライナーのアウトになる。
    /// </summary>
    [Theory]
    [InlineData(1UL)]
    [InlineData(42UL)]
    public void InfieldLineOut_FirstPitchIsALineDriveCaughtByAnInfielder(ulong seed)
    {
        var field = new FieldGeometry();
        Assert.NotNull(ForcedInfieldLineOutBall.For(
            ForcedOutcome.InfieldLineOut, field, new KokoSim.Engine.Match.Pitching.Aerodynamics(), field.StandardAlignment(), new FieldingCoefficients()));

        var prog = new MatchProgression(Team("A"), Team("H"), new GameContext { CaptureTimelines = true }, seed,
            new ScenarioStart { Inning = 1, IsTop = true, Outs = 0 });
        prog.ForceNext(ForcedOutcome.InfieldLineOut);
        Assert.Equal(AdvancePitchResult.Pitch, prog.AdvancePitch());
        Assert.Equal(AdvancePitchResult.PlateAppearance, prog.AdvancePitch());
        Assert.Equal(PlateAppearanceResult.InPlayOut, prog.Current!.Result);
        Assert.NotNull(prog.Current.Play);
    }
}
