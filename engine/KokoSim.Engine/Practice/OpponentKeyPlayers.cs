using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Practice;

/// <summary>
/// 練習試合の相手校の注目選手2人。試合に出る選手から選ぶ＝見えた選手と実際に当たる。乱数を使わない。
/// </summary>
/// <param name="Pitcher">先発する投手。</param>
/// <param name="Batter">打線でいちばん打撃力の高い選手（先発投手を除く）。</param>
/// <param name="BatterStrength"><paramref name="Batter"/> の打撃力（選手画面の打撃力と同じ式・表示Lvのまま）。</param>
public sealed record OpponentKeyPlayers(Player Pitcher, Player Batter, double BatterStrength)
{
    public static OpponentKeyPlayers Of(Team team, TeamStrengthCoefficients c)
    {
        var pitcher = team.StartingPitcher ?? team.BattingOrder[team.PitcherSlot];
        Player? best = null;
        var strength = 0.0;
        foreach (var p in team.BattingOrder)
        {
            if (ReferenceEquals(p, pitcher) || (p.SourceId is { } id && id == pitcher.SourceId)) continue;
            var v = TeamStrengthProfile.BatterComposite(ScoutedTeamProfile.ToDeveloping(p), c);
            if (best is not null && v <= strength) continue;
            best = p;
            strength = v;
        }
        return new OpponentKeyPlayers(pitcher, best!, strength);
    }
}
