using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Tests.Match.Game;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Broadcast;

/// <summary>
/// 「タイブレーク」テロップ（PR #2334）が頼る判定。画面は「この回がタイブレークに入る最初の回か」だけをここから引く。
/// </summary>
public sealed class TieBreakStartInningTests
{
    private static MatchProgression Game(GameContext ctx)
        => new(DeterminismCards.Team("A"), DeterminismCards.Team("H"), ctx, 42);

    [Fact]
    public void IsTieBreakStartInning_OnlyTheStartInning()
    {
        var prog = Game(new GameContext { TieBreakEnabled = true, TieBreakStartInning = 10 });
        for (var inning = 1; inning <= 9; inning++) Assert.False(prog.IsTieBreakStartInning(inning), $"{inning}回");
        Assert.True(prog.IsTieBreakStartInning(10));
        Assert.False(prog.IsTieBreakStartInning(11));
        Assert.False(prog.IsTieBreakStartInning(12));
    }

    [Fact]
    public void IsTieBreakStartInning_FollowsTheConfiguredStartInning()
    {
        var prog = Game(new GameContext { TieBreakEnabled = true, TieBreakStartInning = 13 });
        Assert.False(prog.IsTieBreakStartInning(10));
        Assert.True(prog.IsTieBreakStartInning(13));
    }

    [Fact]
    public void IsTieBreakStartInning_AlwaysFalseWhenTieBreakIsOff()
    {
        var prog = Game(new GameContext { TieBreakEnabled = false, TieBreakStartInning = 10 });
        for (var inning = 1; inning <= 15; inning++) Assert.False(prog.IsTieBreakStartInning(inning), $"{inning}回");
    }
}
