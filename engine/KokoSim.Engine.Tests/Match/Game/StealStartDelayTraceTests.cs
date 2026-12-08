using System.Linq;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using KokoSim.Engine.Tests.Debugging;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 盗塁は見えない能力（issue #2052）。効く所＝スタートの出遅れ秒を純関数に切り出し（<see cref="StealResolver.StartDelaySeconds"/>）、
/// 盗塁を試みた球の1球トレースに載せる（入力 <c>steal</c>・途中 <c>steal_start_delay_s</c>）。判定の秒は今と1ビットも変わらない。
/// </summary>
public sealed class StealStartDelayTraceTests
{
    private static readonly BaserunningCoefficients C = new();

    private static Player Pos(FieldPosition pos, int steal) => new()
    {
        Name = pos.ToString(), Position = pos, Contact = 50, Power = 50, LaunchTendency = 50, Discipline = 50,
        Speed = 50, ArmStrength = 50, Fielding = 50, Catching = 50, Steal = steal, Lead = 50,
    };

    private static Team Team(string name, int steal) => new()
    {
        Name = name,
        BattingOrder = new System.Collections.Generic.List<Player>
        {
            Pos(FieldPosition.Catcher, steal), Pos(FieldPosition.FirstBase, steal), Pos(FieldPosition.SecondBase, steal),
            Pos(FieldPosition.ThirdBase, steal), Pos(FieldPosition.Shortstop, steal), Pos(FieldPosition.LeftField, steal),
            Pos(FieldPosition.CenterField, steal), Pos(FieldPosition.RightField, steal),
            Pos(FieldPosition.Pitcher, steal) with { Name = name + "P", Pitching = PitcherAttributes.LeagueAverage },
        },
        PitcherSlot = 8,
    };

    /// <summary>走者の秒＝距離÷速さ＋出遅れ。切り出した出遅れは、走者の秒から走る時間を引いたものとビット単位で同じ。</summary>
    [Theory]
    [InlineData(20, StartType.Normal)]
    [InlineData(50, StartType.Normal)]
    [InlineData(80, StartType.Normal)]
    [InlineData(99, StartType.Gamble)]
    public void StartDelay_IsTheRunnerTimeMinusTheRun(int steal, StartType start)
    {
        var runner = Pos(FieldPosition.FirstBase, steal);
        var run = C.StealLeadDistanceM / runner.ToFielder(C.AbilityEffect).SprintSpeedMps;
        Assert.Equal(StealResolver.RunnerTimeSeconds(runner, C, start), run + StealResolver.StartDelaySeconds(runner, C, start));
    }

    [Fact]
    public void StartDelay_ShrinksAsStealGrows()
    {
        Assert.True(StealResolver.StartDelaySeconds(Pos(FieldPosition.FirstBase, 20), C)
                    > StealResolver.StartDelaySeconds(Pos(FieldPosition.FirstBase, 80), C));
    }

    /// <summary>盗塁を試みた球のトレースに、走者の盗塁と出遅れ秒が載る（二盗・三盗）。試みない球には載らない。</summary>
    [Theory]
    [InlineData(false, 20)]
    [InlineData(false, 80)]
    [InlineData(true, 80)]
    public void StealPitch_CarriesTheStartDelay(bool third, int steal)
    {
        var sink = new RecordingTraceSink();
        var start = third
            ? new ScenarioStart { Inning = 1, IsTop = true, Outs = 0, OnSecond = true }
            : new ScenarioStart { Inning = 1, IsTop = true, Outs = 0, OnFirst = true };
        var prog = new MatchProgression(Team("A", steal), Team("H", 50),
            new GameContext { CaptureTimelines = true, CapturePitches = true, CaptureTrace = true, TraceSink = sink }, 20260736, start);
        prog.ForceNext(ForcedOutcome.StealSuccess);
        Assert.Equal(AdvancePitchResult.Pitch, prog.AdvancePitch());   // 最初の采配窓
        Assert.Equal(AdvancePitchResult.Pitch, prog.AdvancePitch());   // 初球（盗塁あり）
        Assert.NotNull(prog.LastPitch!.StealPlay);

        var trace = sink.Pitches.Last();
        Assert.True(trace.Inputs.TryGet("steal", out var lv));
        Assert.Equal(steal, lv);
        Assert.True(trace.Mids.TryGet("steal_start_delay_s", out var delay));
        Assert.Equal(StealResolver.StartDelaySeconds(Pos(FieldPosition.FirstBase, steal), C), delay);

        Assert.Equal(AdvancePitchResult.Pitch, prog.AdvancePitch());   // 2球目（盗塁なし）
        Assert.False(sink.Pitches.Last().Mids.TryGet("steal_start_delay_s", out _));
    }
}
