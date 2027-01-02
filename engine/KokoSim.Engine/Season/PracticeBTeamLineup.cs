using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Season;

/// <summary>
/// 練習試合のBチームを初めて開いたときのスタメン（issue #3662）。乱数不使用・UnityEngine 非依存。
/// 怪我をしていない、ベンチ入りしていない部員を先に使い、足りない枠だけをほかの部員で埋める
/// ＝Aチームと同じ顔ぶれにならない（Bチームは、ふだん試合に出ない部員を試す場）。
/// 先発は投手力、野手8人は打撃力の高い順に選び、守備位置は適性の合計がいちばん高い並び、打順は自校の初期案と同じ規則。
/// </summary>
public static class PracticeBTeamLineup
{
    /// <summary>初期のスタメン。部員が9人に満たなければ null。</summary>
    public static LineupMemory? Seed(IReadOnlyList<DevelopingPlayer> roster, TeamStrengthCoefficients coeff)
    {
        if (roster.Count < LineupMemory.Slots) return null;
        var all = Enumerable.Range(0, roster.Count)
            .Select(i => (Index: i, Strength: PlayerStrengthProfile.Compute(roster[i], coeff), Later: (roster[i].Injury != InjurySeverity.None ? 2 : 0) + (roster[i].UniformNumber >= 1 ? 1 : 0)))
            .ToList();

        var pitcher = all.OrderBy(x => x.Later).ThenByDescending(x => x.Strength.Pitching).First().Index;
        var fielders = all.Where(x => x.Index != pitcher)
            .OrderBy(x => x.Later).ThenByDescending(x => x.Strength.Batting)
            .Take(RosterTeamBuilder.FieldSlots.Length).Select(x => x.Index).ToList();

        var spots = RosterTeamBuilder.AssignFieldPositions(fielders.Select(i => roster[i]).ToList(), new FieldingCoefficients());
        var placed = fielders.Select((i, k) => (i, RosterTeamBuilder.FieldSlots[spots[k]])).ToList();
        var order = DefaultLineupOrder.Arrange(roster, placed, pitcher);
        return new LineupMemory(
            order.Select(o => roster[o.RosterIndex].Id).ToArray(), order.Select(o => o.Position).ToArray(), StartingPitcherId: null);
    }
}
