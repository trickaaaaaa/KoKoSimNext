using System;
using System.Collections.Generic;
using System.IO;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using UnityEngine;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// 秋季地区大会の枠配分（data/pref-formats/regional-tournaments.yaml）の Unity 側プロバイダ
    /// （設計書05 §1.5b）。Unity は KokoSim.Config（YamlDotNet）を持たないため、Resources に
    /// 置いた同じ YAML を読み、解釈はエンジンの純パーサ <see cref="RegionalFormatParser"/> に委譲する
    /// （<see cref="DistrictPlanProvider"/> と同型）。IO は Shell 層に隔離（不変条件#3）。
    /// 決定論なので初回のみ読み込み静的キャッシュする。
    /// </summary>
    public static class RegionalFormatProvider
    {
        private const string RelativePath = "KokoSim/pref-formats/regional-tournaments.yaml";

        // 春季地区大会（data/spring-regional-tournaments.yaml・issue #1814）。秋と同じ形・同じパーサ。
        private const string SpringRelativePath = "KokoSim/spring-regional-tournaments.yaml";

        private static RegionalFormatSet _cached;
        private static RegionalFormatSet _springCached;

        public static RegionalFormatSet Set => _cached ?? (_cached = Load(RelativePath));

        /// <summary>春季地区大会の枠配分。</summary>
        public static RegionalFormatSet SpringSet => _springCached ?? (_springCached = Load(SpringRelativePath));

        /// <summary>指定地区（ローマ字。<see cref="PrefectureNames.RegionOf"/> と同じキー）の枠配分。</summary>
        public static RegionalFormat ForRegion(string region) => Set.ForRegion(region);

        /// <summary>指定地区の春季地区大会の枠配分。</summary>
        public static RegionalFormat SpringForRegion(string region) => SpringSet.ForRegion(region);

        /// <summary>
        /// 県が出る春季地区大会の枠配分。枠の表に県が載っている地区を先に引き、無ければ行政上の地区
        /// （<see cref="PrefectureNames.RegionOf"/>）で引く。春の東京は都大会が地区大会を兼ねず関東大会に出る（issue #1819）。
        /// </summary>
        public static RegionalFormat SpringFormatFor(int prefectureId)
            => SpringSet.RegionContaining(PrefectureNames.JisOrder[prefectureId])
               ?? SpringSet.ForRegion(PrefectureNames.RegionOf(prefectureId));

        /// <summary>春季地区大会に出る県の県ID（枠の表に載っている県・JIS順）。</summary>
        public static IEnumerable<int> SpringPrefectureIds(RegionalFormat fmt)
        {
            foreach (var name in fmt.MemberPrefectures())
            {
                var id = PrefectureNames.IdOf(name);
                if (id >= 0) yield return id;
            }
        }

        private static RegionalFormatSet Load(string relativePath)
        {
            try
            {
                var path = DataFiles.Describe(relativePath);
                if (DataFiles.TryReadText(relativePath, out var text))
                {
                    var set = RegionalFormatParser.Parse(text);
                    Debug.Log($"[地区大会枠] 読込成功（{relativePath}）: {set.Regions.Count} 地区");
                    return set;
                }
                Debug.LogWarning($"[地区大会枠] Resources に {relativePath} が無い（{path}）。空で継続。");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[地区大会枠] 読込失敗（{relativePath}・{e.Message}）。空で継続。");
            }
            return new RegionalFormatSet(Array.Empty<RegionalFormat>());
        }
    }
}
