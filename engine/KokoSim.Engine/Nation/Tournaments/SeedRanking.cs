namespace KokoSim.Engine.Nation.Tournaments;

/// <summary>
/// 夏の県大会のシード序列（設計書05 §1.2・春季大会計画 §4・issue #1816）。<b>序列を決めるのはここだけ</b>＝
/// 抽選（<see cref="TournamentDraw.Arrange"/>）と大会展望（<see cref="TournamentPreview"/>）が同じ並びを見る。
///
/// <para>「春の順位があれば順位、無ければ <see cref="School.Strength"/>」。春の順位を持つ校が先（順位の良い順）、
/// 持たない校はその後ろに強さ順で並ぶ。したがって
/// ①春季大会が無い県（自地区の外）は全校が持たない＝従来どおり強さ順
/// ②春を辞退した自校は他校が順位を持つ県で唯一持たない＝最後尾（ノーシード）。</para>
/// </summary>
public static class SeedRanking
{
    /// <summary>
    /// 出場校をシード順（強い方が先頭）に並べる。同じ順位・同強さは校IDで決定化する。
    /// <paramref name="springRanks"/> は校ID→春の県大会の順位（0＝優勝）。null／空なら強さ順のみ。
    /// </summary>
    public static List<School> Order(
        IEnumerable<School> entrants, IReadOnlyDictionary<int, int>? springRanks = null)
    {
        if (springRanks is null || springRanks.Count == 0)
            return entrants.OrderByDescending(s => s.Strength).ThenBy(s => s.Id).ToList();

        return entrants
            .OrderBy(s => springRanks.ContainsKey(s.Id) ? 0 : 1)
            .ThenBy(s => springRanks.TryGetValue(s.Id, out var rank) ? rank : 0)
            .ThenByDescending(s => s.Strength)
            .ThenBy(s => s.Id)
            .ToList();
    }

    /// <summary>春季県大会の順位（先頭が優勝の校ID列）を、校ID→順位（0基点）の辞書にする。</summary>
    public static Dictionary<int, int> RanksFromPlacement(IReadOnlyList<int> placementIds)
    {
        var ranks = new Dictionary<int, int>(placementIds.Count);
        for (var i = 0; i < placementIds.Count; i++) ranks[placementIds[i]] = i;
        return ranks;
    }
}
