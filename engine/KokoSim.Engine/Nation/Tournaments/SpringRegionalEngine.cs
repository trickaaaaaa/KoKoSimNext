using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;

namespace KokoSim.Engine.Nation.Tournaments;

/// <summary>1県の春季県大会の順位（先頭が優勝校・春季大会③）。</summary>
public sealed record SpringPrefectureResult(int PrefectureId, IReadOnlyList<int> PlacementIds);

/// <summary>
/// 春季地区大会（春季県大会の上位校が進む地区大会・issue #1814・計画書 design-05-spring-tournament-plan §2.2）の
/// 出場校の決め方。地区割りと県ごとの出場枠は <c>data/spring-regional-tournaments.yaml</c>（<see cref="RegionalFormat"/> と同じ形）。
///
/// <para>自校の県は対話で戦った順位（<see cref="KnockoutPlacement.FromMatches"/>）を、同じ地区の他県は
/// <see cref="RunPrefectures"/> が集計モデルで解いた順位を渡す。春は地区大会より後の大会（神宮・センバツ）に繋がらないので、
/// 他地区は一切計算しない（自地区限定・計画書 §3.1）。</para>
/// </summary>
public static class SpringRegionalEngine
{
    /// <summary>県大会の順位（先頭が優勝）から、この年の地区大会へ進む校までを切る。枠は最低1。</summary>
    public static IReadOnlyList<T> Qualifiers<T>(RegionalFormat fmt, string prefRomaji, int calendarYear, IReadOnlyList<T> placement)
        => placement.Take(Math.Max(1, fmt.BerthsFor(prefRomaji, calendarYear))).ToList();

    /// <summary>順位付き出場校ID列の中で校 <paramref name="schoolId"/> が何位（0基点）か。居なければ-1。</summary>
    public static int RankOf(IReadOnlyList<int> placement, int schoolId)
    {
        for (var i = 0; i < placement.Count; i++) if (placement[i] == schoolId) return i;
        return -1;
    }

    /// <summary>
    /// 地区大会の出場校。<paramref name="placementsByPref"/> は県ごとの県大会順位（県の並びは呼び出し側＝県ID順）。
    /// 順位の無い県（出場校が1校もない）は出ない。枠が埋まらなくても開催側（呼び出し元）が校数で判断する。
    /// </summary>
    public static List<School> Field(
        RegionalFormat fmt, int calendarYear, IEnumerable<(string Pref, IReadOnlyList<School> Placement)> placementsByPref)
    {
        var field = new List<School>();
        foreach (var (pref, placement) in placementsByPref)
            if (placement.Count > 0) field.AddRange(Qualifiers(fmt, pref, calendarYear, placement));
        return field;
    }

    /// <summary>
    /// 指定した県の春季県大会を集計モデルで解き、県ごとの順位を返す（県ID順）。自校の県は対話で戦うので渡さない。
    /// 県ごとの乱数は <paramref name="rng"/> から県IDで Fork する＝解く県の集合が変わっても、同じ県の結果は変わらない。
    /// </summary>
    public static IReadOnlyList<SpringPrefectureResult> RunPrefectures(
        Nation nation, IEnumerable<int> prefectureIds, NationCoefficients coeff, IRandomSource rng)
    {
        var results = new List<SpringPrefectureResult>();
        foreach (var prefId in prefectureIds.Distinct().OrderBy(id => id))
        {
            var field = nation.InPrefecture(prefId).ToList();
            if (field.Count < 2)
            {
                results.Add(new SpringPrefectureResult(prefId, field.Select(s => s.Id).ToList()));
                continue;
            }
            var prefRng = rng.Fork(TournamentForkKeys.SpringPrefectureStream(prefId));
            var knock = Knockout.Run(field, coeff, prefRng);
            results.Add(new SpringPrefectureResult(prefId, knock.Placement.Select(s => s.Id).ToList()));
        }
        return results;
    }
}
