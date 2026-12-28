using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Tactics;

/// <summary>
/// 強制交代（怪我・足つりで続けられない選手の代わり）の人選に渡す状況（設計書09 §6・issue #3305）。
/// <see cref="Candidates"/> は、いま出せる控え（退場済みと、途中から出すと約束を破る子は入っていない）。必ず1人以上いる。
/// </summary>
/// <param name="Position">退く選手の守備位置（代わりの選手が引き継ぐ。<see cref="ForcedSubRole.DesignatedHitter"/> では使わない）。</param>
/// <param name="IsDh">退く選手が DH の打順に入っているか（代わりの選手は守備に就かない）。</param>
public readonly record struct ForcedSubSituation(
    int Inning, int ScoreDiff, Player Outgoing, ForcedSubRole Role, FieldPosition Position, bool IsDh,
    MatchAilmentKind Reason, IReadOnlyList<Player> Candidates);

/// <summary>
/// 強制交代の既定の人選。代走・守備固め・継投の既存の評価を流用する（乱数は使わない）:
/// 投手＝救援の評価値、守備＝就く位置の守備力、走者＝走力＋引き継ぐ位置の守備力（試合の残りを守るため）、
/// DH＝打力（走者なら走力も）。守れる控えがいなければ、条件をゆるめて必ず1人を返す。
/// </summary>
public static class ForcedSubPicker
{
    public static Player? Pick(in ForcedSubSituation s)
    {
        if (s.Candidates.Count == 0) return null;
        if (s.Role == ForcedSubRole.Pitcher || (!s.IsDh && s.Position == FieldPosition.Pitcher)) return BestPitcher(s.Candidates);

        var running = s.Role is ForcedSubRole.BatterRunner or ForcedSubRole.Runner;
        var pos = s.Position;
        var isDh = s.IsDh;
        double Score(Player p) => (running ? p.Speed : 0) + (isDh ? (p.Contact + p.Power) / 2.0 : p.FieldingAt(pos));
        return Best(s.Candidates, Score, p => isDh ? p.Position != FieldPosition.Pitcher : StandardTacticsBrain.CanFillPosition(p, pos))
               ?? Best(s.Candidates, Score, p => p.Position != FieldPosition.Pitcher)
               ?? Best(s.Candidates, Score, _ => true);
    }

    /// <summary>投手として置かれた控えを先に、その中で救援の評価値が最も高い選手。いなければ控え全員から。</summary>
    private static Player? BestPitcher(IReadOnlyList<Player> bench)
        => Best(bench, p => p.Pitching.ReliefScore(), p => p.Position == FieldPosition.Pitcher)
           ?? Best(bench, p => p.Pitching.ReliefScore(), _ => true);

    /// <summary>同点は名簿順で先の選手（決定論）。</summary>
    private static Player? Best(IReadOnlyList<Player> bench, Func<Player, double> score, Func<Player, bool> allow)
    {
        Player? best = null;
        var bestScore = double.NegativeInfinity;
        foreach (var p in bench)
        {
            if (!allow(p)) continue;
            var v = score(p);
            if (v > bestScore) { bestScore = v; best = p; }
        }
        return best;
    }
}
