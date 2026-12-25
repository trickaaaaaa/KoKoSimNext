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

    // 疲労（ギアの倍率込み）の分け方: 前の投手には交代までの倍率込みの値が載り、新投手は0のまま。
    [Fact]
    public void CommitMidPaPitches_SplitsGearWeightedFatigue_StarterGetsOwnShare()
    {
        var state = new TeamState(MakeTeam());
        var starter = state.CurrentPitcher;
        state.AddPitchesWithFatigue(10, 12.0);   // 打席前に投げた分（飛ばす気味の倍率込み）
        Assert.True(state.ChangePitcherTo(state.AvailablePitcherCandidates[0]));
        state.CommitMidPaPitches(starter, 6, 9.0);   // この打席で交代までに投げた6球（倍率1.5）
        Assert.Equal(0, state.PitchesThrown);
        Assert.Equal(0.0, state.FatiguePitches, 6);
        // 新投手の残りの球だけが新投手へ積まれる
        state.AddPitchesWithFatigue(3, 3.0);
        Assert.Equal(3, state.PitchesThrown);
        Assert.Equal(3.0, state.FatiguePitches, 6);
        Assert.Equal(6, state.WeeklyPitchesFor(starter));   // 登板記録に載るのはこの打席の6球（先の10球はテストでは記録していない）
    }

    // 前の投手が守備に回って再登板したとき、その打席の球数・疲労を含んだ値から始まる。
    [Fact]
    public void CommitMidPaPitches_ReturningPitcherResumesIncludingThatPaPitches()
    {
        var order = MakeTeam().BattingOrder.ToList();
        var swapIn = order[7] with { Pitching = new PitcherAttributes { MaxVelocityKmh = 130, Control = 50, StaminaPitches = 140, PitchRank = 50 } };
        order[7] = swapIn;
        var team = MakeTeam() with { BattingOrder = order };
        var state = new TeamState(team);
        state.NoteInning(5);
        var starter = state.CurrentPitcher;
        state.AddPitchesWithFatigue(10, 12.0);
        // 先発が右翼へ回り、右翼手がマウンドへ（投野交代）。打席の途中で起きた想定
        Assert.True(state.RelieveWith(state.CurrentLineup.First(p => p.Name == swapIn.Name), null, allowBenchBackfill: false));
        state.CommitMidPaPitches(starter, 6, 9.0);
        state.AddPitchesWithFatigue(2, 2.0);   // 右翼からの投手が残りの2球
        // 先発が戻る
        Assert.True(state.RelieveWith(state.CurrentLineup.First(p => p.Name == starter.Name), null, allowBenchBackfill: false));
        Assert.Equal(starter.Name, state.CurrentPitcher.Name);
        Assert.Equal(16, state.PitchesThrown);          // 10 + その打席の6
        Assert.Equal(21.0, state.FatiguePitches, 6);    // 12 + 9
    }
}
