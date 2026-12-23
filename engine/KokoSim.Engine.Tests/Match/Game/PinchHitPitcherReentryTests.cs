using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 代打で退いた投手が、攻守交代の間の継投操作で戻らない（リエントリー禁止・issue #2477）。
/// 継投の入口（ChangePitcherTo／RelieveWith／ConvertPitcherAndRelieve）が先に代打の選手をマウンドへ上げる。
/// </summary>
public sealed class PinchHitPitcherReentryTests
{
    private static Player At(FieldPosition pos, string name)
        => new() { Position = pos, Name = name, Contact = 50 };

    private static Player Pit(string name)
        => At(FieldPosition.Pitcher, name) with { Pitching = PitcherAttributes.LeagueAverage };

    /// <summary>投手が1番（打順の先頭）。代打X（控え野手）と控え投手Rがいる。</summary>
    private static TeamState Make(out Player x, out Player r)
    {
        x = At(FieldPosition.LeftField, "代打X");
        r = Pit("控え投手R");
        var order = new List<Player>
        {
            Pit("先発P"), At(FieldPosition.Catcher, "捕"), At(FieldPosition.FirstBase, "一"),
            At(FieldPosition.SecondBase, "二"), At(FieldPosition.ThirdBase, "三"), At(FieldPosition.Shortstop, "遊"),
            At(FieldPosition.LeftField, "左"), At(FieldPosition.CenterField, "中"), At(FieldPosition.RightField, "右"),
        };
        var state = new TeamState(new Team
        {
            Name = "T", BattingOrder = order, PitcherSlot = 0, Reserves = new List<Player> { x, r },
        });
        Assert.True(state.PinchHitNext(x));
        Assert.True(state.IsRetired(state.CurrentPitcher));
        return state;
    }

    private static void AssertNobodyReentered(TeamState s)
    {
        Assert.DoesNotContain(s.CurrentLineup, p => p.Name == "先発P");
        Assert.NotEqual("先発P", s.CurrentPitcher.Name);
    }

    [Fact]
    public void ChangePitcherTo_FromPinchHitter_RetiresPinchHitter()
    {
        var s = Make(out var x, out var r);
        Assert.True(s.ChangePitcherTo(r));
        Assert.Equal("控え投手R", s.CurrentPitcher.Name);
        Assert.True(s.IsRetired(x));
        AssertNobodyReentered(s);
    }

    [Fact]
    public void RelieveWith_FielderSwap_DoesNotBringBackRetiredPitcher()
    {
        var s = Make(out var x, out _);
        var cf = s.CurrentLineup.First(p => p.Name == "中");
        Assert.True(s.RelieveWith(cf, allowBenchBackfill: false));
        Assert.Equal("中", s.CurrentPitcher.Name);
        AssertNobodyReentered(s);
        Assert.Contains(s.CurrentLineup, p => p.Name == "代打X");   // Xは守備に回って残る
    }

    [Fact]
    public void ConvertPitcherAndRelieve_DoesNotBringBackRetiredPitcher()
    {
        var s = Make(out var x, out var r);
        Assert.True(s.ConvertPitcherAndRelieve(FieldPosition.CenterField, r));
        Assert.Equal("控え投手R", s.CurrentPitcher.Name);
        AssertNobodyReentered(s);
        Assert.Contains(s.CurrentLineup, p => p.Name == "代打X");
    }

    [Fact]
    public void ForcedChange_UsesPinchHitterPitchCount_NotRetiredPitchers()
    {
        var s = Make(out _, out _);
        Assert.False(s.CurrentPitcherAtWeeklyLimit());
    }
}
