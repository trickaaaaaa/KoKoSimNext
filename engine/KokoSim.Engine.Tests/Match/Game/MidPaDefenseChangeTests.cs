using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 打席の途中の窓で守備位置を入れ替えたら、次の球から入った選手の守備で判定する（issue #2510）。
/// 以前は打者・投手の実体が替わったときだけ束縛し直していたので、打席の終わりまで退いた捕手の能力で解いていた。
/// 観測は各球に刻まれる捕手の SourceId（<see cref="Match.AtBat.PitchRecord.CatcherSourceId"/>）。
/// </summary>
public sealed class MidPaDefenseChangeTests
{
    private static (Team Away, Team Home) Teams(ulong seed)
    {
        var rng = new Xoshiro256Random(seed);
        var away = StrengthTeamFactory.Create(62.0, "相手校", rng.Fork(1));
        var home = StrengthTeamFactory.Create(58.0, "自校", rng.Fork(2));
        home = home with { BattingOrder = home.BattingOrder.Select((p, i) => p with { SourceId = 100 + i }).ToList() };
        return (away, home);
    }

    [Theory]
    [InlineData(1UL)]
    [InlineData(2UL)]
    [InlineData(3UL)]
    public void SwappingCatcherMidAtBat_UsesTheNewCatcherFromTheNextPitch(ulong seed)
    {
        var (away, home) = Teams(seed);
        var ctx = new GameContext { CapturePitches = true };
        var prog = new MatchProgression(away, home, ctx, seed);
        var catcherSlot = home.BattingOrder.ToList().FindIndex(p => p.Position == FieldPosition.Catcher);
        var otherSlot = home.BattingOrder.ToList().FindIndex(p => p.Position == FieldPosition.FirstBase);
        Assert.True(catcherSlot >= 0 && otherSlot >= 0);
        var oldId = home.BattingOrder[catcherSlot].SourceId!.Value;
        var newId = home.BattingOrder[otherSlot].SourceId!.Value;

        var swapped = false;
        for (var guard = 0; guard < 20000 && !swapped; guard++)
        {
            var r = prog.AdvancePitch();
            if (r == AdvancePitchResult.Finished) break;
            if (r == AdvancePitchResult.Pitch && prog.CurrentAtBat is { IsTop: true, PitchNumberInPa: 2 })
                swapped = prog.SwapDefensivePositions(teamIsAway: false, catcherSlot, otherSlot);
        }
        Assert.True(swapped);
        Assert.Equal(2, prog.CurrentAtBat!.PitchNumberInPa);
        while (prog.AdvancePitch() != AdvancePitchResult.Finished) { }
        var result = prog.BuildResult();
        // 窓の前の1球は退いた捕手、窓の後の球は入った選手＝1打席の中で捕手が切り替わる打席がちょうど1つある
        var mixed = result.Log.Where(e => e.PitchLog is { Count: > 1 }
            && e.PitchLog[0].CatcherSourceId == oldId && e.PitchLog[^1].CatcherSourceId == newId).ToList();
        var pa = Assert.Single(mixed);
        Assert.Equal(oldId, pa.PitchLog![0].CatcherSourceId);
        Assert.All(pa.PitchLog.Skip(1), rec => Assert.Equal(newId, rec.CatcherSourceId));
    }
}
