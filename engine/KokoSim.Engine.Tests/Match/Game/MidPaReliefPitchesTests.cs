using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>issue #2957: 打席の途中で継投したとき、交代までの球数・疲労・週の球数は前の投手へ確定する。</summary>
public class MidPaReliefPitchesTests
{
    private static Team MakeTeam()
    {
        var slots = new[]
        {
            FieldPosition.Catcher, FieldPosition.FirstBase, FieldPosition.SecondBase, FieldPosition.ThirdBase,
            FieldPosition.Shortstop, FieldPosition.LeftField, FieldPosition.CenterField, FieldPosition.RightField,
        };
        var order = slots.Select((pos, i) => new Player { Name = "A" + i, Position = pos, SourceId = 100 + i }).ToList();
        var pit = new PitcherAttributes { MaxVelocityKmh = 135, Control = 50, StaminaPitches = 140, PitchRank = 50 };
        order.Add(new Player { Name = "AP", Position = FieldPosition.Pitcher, SourceId = 109, Pitching = pit });
        var reliever = new Player { Name = "AR", Position = FieldPosition.Pitcher, SourceId = 110, Pitching = pit };
        return new Team { Name = "A", BattingOrder = order, PitcherSlot = 8, Reserves = TeamReserves.Merge(new[] { reliever }, System.Array.Empty<Player>()) };
    }

    [Fact]
    public void CommitMidPaPitches_GoesToOutgoing_AndNewPitcherStartsFromZero()
    {
        var state = new TeamState(MakeTeam());
        var starter = state.CurrentPitcher;
        state.AddPitches(10);
        Assert.True(state.ChangePitcherTo(state.AvailablePitcherCandidates[0]));
        var reliever = state.CurrentPitcher;
        Assert.Equal(0, state.PitchesThrown);
        var fatigueBefore = state.FatiguePitches;

        state.CommitMidPaPitches(starter, 6, 7.5);

        // 新投手の球数・疲労は動かない。前の投手は週の球数にも6球が載る（成績の行も同じ）。
        Assert.Equal(0, state.PitchesThrown);
        Assert.Equal(fatigueBefore, state.FatiguePitches);
        Assert.Equal(6, state.WeeklyPitchesFor(starter));
        Assert.Equal(0, state.WeeklyPitchesFor(reliever));
        Assert.Equal(6, state.TodayPitchingOf(starter)!.Pitches);
    }
}
