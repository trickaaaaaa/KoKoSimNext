namespace KokoSim.Engine.Nation.Tournaments;

/// <summary>同じ回で負けた1校ぶんの材料（負けた学校・勝った相手の校ID・点差）。</summary>
public readonly record struct RoundLoss(School Loser, int WinnerId, int Margin);

/// <summary>
/// 同じ回で負けた学校どうしの並べ方（設計書05 §4・issue #1852）。順位表を深い回から上へ積むとき、
/// 同じ回の敗者をこの関数で並べる。<see cref="Knockout.Run"/>（裏で解く大会）と
/// <see cref="KnockoutPlacement.FromMatches"/>（自校が出た大会）の両方が使う＝同じ結果から同じ順位になる。
/// 乱数は使わない。
/// </summary>
public static class LoserOrdering
{
    /// <summary>
    /// 次の順で比べる。
    /// 1) 負けた相手の最終順位が上（優勝校に負けた学校 ＞ 準優勝校に負けた学校 ＞ …）
    /// 2) 負けた試合の点差が小さい
    /// 3) 強さの高い順 → 学校ID順（決定論のための最後の決め手）
    /// <paramref name="rankOf"/> は積み終えた順位表（校ID→0始まりの順位）。相手が表に無ければ最下位扱い。
    /// </summary>
    public static IEnumerable<School> Order(
        IEnumerable<RoundLoss> losses, IReadOnlyDictionary<int, int> rankOf)
        => losses
            .OrderBy(l => rankOf.TryGetValue(l.WinnerId, out var r) ? r : int.MaxValue)
            .ThenBy(l => l.Margin)
            .ThenByDescending(l => l.Loser.Strength)
            .ThenBy(l => l.Loser.Id)
            .Select(l => l.Loser);

    /// <summary>順位表（先頭が優勝校）から 校ID→順位 の引き表を作る。</summary>
    public static Dictionary<int, int> RankIndex(IReadOnlyList<School> placement)
    {
        var d = new Dictionary<int, int>(placement.Count);
        for (var i = 0; i < placement.Count; i++) d[placement[i].Id] = i;
        return d;
    }
}
