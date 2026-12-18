namespace KokoSim.Engine.Nation.Tournaments;

/// <summary>
/// 県内地区の割当計画（設計書05 §2.2 / CHANGELOG 28）。地理固定割（district_assignment=geographic）の県について
/// 「県Id → 地区数」を県フォーマットから導く。地区数＝地区予選 group_split ステージの Groups
/// （例: 神奈川=7 / 兵庫=5。地区の実名は districts 一覧＝同じ並び。issue #725）。
/// NationGenerator に渡すと学校へ DistrictId が付与され、group_split の地理割が実際に効く。
/// </summary>
public static class DistrictPlan
{
    public static IReadOnlyDictionary<int, int> Build(
        PrefectureTable prefTable, IReadOnlyDictionary<string, PrefFormat> prefFormats)
    {
        var map = new Dictionary<int, int>();
        foreach (var fmt in prefFormats.Values)
        {
            if (fmt.DistrictAssignment != DistrictAssignment.Geographic) continue;
            var count = PlanCount(fmt);
            if (count <= 0) continue;
            var info = prefTable.Prefectures.FirstOrDefault(p => p.Name == fmt.Pref);
            if (info is not null) map[info.Id] = count;
        }
        return map;
    }

    /// <summary>
    /// 県Id → 地区ごとの規模比率（<c>district_weights:</c>）。地理固定割で、重みの数が地区数と一致し全部が正の県だけ載せる
    /// （載らない県は均等割当のまま＝既存の生成列を変えない）。
    /// </summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<double>> BuildWeights(
        PrefectureTable prefTable, IReadOnlyDictionary<string, PrefFormat> prefFormats)
    {
        var map = new Dictionary<int, IReadOnlyList<double>>();
        foreach (var fmt in prefFormats.Values)
        {
            if (fmt.DistrictAssignment != DistrictAssignment.Geographic) continue;
            var count = PlanCount(fmt);
            if (count <= 0 || fmt.DistrictWeights.Count != count || fmt.DistrictWeights.Any(w => !(w > 0))) continue;
            var info = prefTable.Prefectures.FirstOrDefault(p => p.Name == fmt.Pref);
            if (info is not null) map[info.Id] = fmt.DistrictWeights;
        }
        return map;
    }

    /// <summary>
    /// 学校に付ける地区の数。秋の地区予選のブロック数。秋に地区予選が無くても春の地区予選（<c>spring:</c>）がある県
    /// （岐阜・三重・京都）は <c>districts:</c> の数。<see cref="PrefFormatDistrictParser"/> と同じ意味（issue #2363）。
    /// </summary>
    private static int PlanCount(PrefFormat fmt)
    {
        var groups = GeographicGroupCount(fmt);
        return groups > 0 ? groups : fmt.Spring is not null ? fmt.Districts.Count : 0;
    }

    /// <summary>地区予選（geographic な group_split）のブロック数。無ければ0。</summary>
    private static int GeographicGroupCount(PrefFormat fmt)
    {
        foreach (var st in fmt.Stages)
        {
            if (st.Type == StageType.GroupSplit && st.Grouping == GroupingMode.Geographic && st.Groups is { } g)
                return g;
        }
        return 0;
    }
}
