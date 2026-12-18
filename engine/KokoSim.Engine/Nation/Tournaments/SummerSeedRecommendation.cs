using System.Collections.Generic;
using System.Linq;

namespace KokoSim.Engine.Nation.Tournaments;

/// <summary>
/// 秋季県大会へ推薦する夏の代表校（<c>seed_exemption</c>・設計書05 §1.5）の一覧を決める純関数（issue #2382）。
/// 推薦校は自校の区画の優勝校に加え、夏に2区画へ割れる県（東京＝東東京・西東京）ではもう片方の区画の優勝校も入る
/// （実際の東京の秋は夏の東西の代表2校が一次予選を免除されて本大会64校になる）。
/// もう片方の代表は夏の全国裏試合の結果（自校の区画だけを除外して解くので、同じ県Idの結果として残る）から引く。
/// 乱数を引かない。
/// </summary>
public static class SummerSeedRecommendation
{
    /// <summary>推薦校の数。夏に2区画へ割れる県は2校、それ以外は1校、推薦なしの県は0。</summary>
    public static int CountOf(bool seedExemption, bool summerSplitPrefecture)
        => !seedExemption ? 0 : summerSplitPrefecture ? 2 : 1;

    /// <summary>
    /// 推薦する学校Id（自校の区画の代表→他の区画の代表の順・重複なし）。
    /// <paramref name="otherRegionResults"/> は夏の全国裏試合の結果（他県ぶんを含んでよい＝県Idで絞る）。
    /// </summary>
    public static IReadOnlyList<int> Ids(
        bool seedExemption, int prefectureId, int? homeChampionId, IEnumerable<PrefectureResult> otherRegionResults)
    {
        var ids = new List<int>();
        if (!seedExemption) return ids;
        if (homeChampionId is int home) ids.Add(home);

        var siblings = otherRegionResults
            .Where(r => r.PrefectureId == prefectureId && r.HasChampion)
            .OrderBy(r => r.PrefectureName, System.StringComparer.Ordinal);
        foreach (var r in siblings)
            if (!ids.Contains(r.ChampionId)) ids.Add(r.ChampionId);
        return ids;
    }
}
