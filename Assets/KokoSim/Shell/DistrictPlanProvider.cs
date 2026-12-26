using System;
using System.Collections.Generic;
using System.IO;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using UnityEngine;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// 県内地区の数（data/pref-formats/*.yaml）の Unity 側プロバイダ（issue #585）。
    /// Unity は KokoSim.Config（YamlDotNet）を持たないため、Resources に置いた同じ YAML を読み、
    /// 解釈はエンジンの純パーサ <see cref="PrefFormatDistrictParser"/> に委譲する
    /// （<see cref="SchoolNameVocabProvider"/> / <see cref="TeamColorProvider"/> と同型）。
    /// IO は Shell 層に隔離（不変条件#3）。決定論なので初回のみ読み込み静的キャッシュする。
    ///
    /// 地区予選を持つ県（秋か春のどちらか。<c>districts:</c> を持つ県＝東京・神奈川・兵庫・愛知・北海道のほか春だけ持つ埼玉・京都など）が表に載る。
    /// それ以外の県は載らない。東京は秋季・春季にも東西2地区の予選を持つ（tokyo.yaml・issue #1819）。
    /// 夏の甲子園予選の都内の東東京/西東京の分割は <see cref="SummerRegions.SplitDistrictNames"/> が持つ（design-05 §1.1）。
    /// 北海道は逆に秋季側（10支部・<c>data/pref-formats/hokkaido.yaml</c>）が正で、夏の南北はそこから
    /// 導出される（<see cref="SummerRegions.RegionFor"/>）ので、ここでは他の地区あり県と同じ経路（<see cref="Plan"/>）で拾う。
    /// </summary>
    public static class DistrictPlanProvider
    {
        // Resources 配下の配置（tools/sync-engine-dll.sh が data/ から Assets/Resources/KokoSimData/ へ複製し、DataFiles が読む）。
        private const string RelativeDir = "KokoSim/pref-formats";

        private static IReadOnlyDictionary<int, int> _cached;
        private static IReadOnlyDictionary<int, PrefFormatDistrictParser.AutumnDistrictRule> _rules;

        /// <summary>県Id → 県内地区数。地区を持たない県は載らない。</summary>
        public static IReadOnlyDictionary<int, int> Plan => _cached ?? (_cached = Load());

        /// <summary>県Id → 秋季地区予選の規則（各地区の進出校数・夏代表の推薦。issue #688）。地区を持たない県は載らない。</summary>
        public static IReadOnlyDictionary<int, PrefFormatDistrictParser.AutumnDistrictRule> Rules
            => _rules ?? (_rules = LoadRules());

        private static IReadOnlyDictionary<int, IReadOnlyList<double>> _weights;

        /// <summary>県Id → 地区ごとの規模比率（<c>district_weights:</c>）。重みの無い県は載らず均等割当。</summary>
        public static IReadOnlyDictionary<int, IReadOnlyList<double>> Weights
        {
            get
            {
                if (_weights != null) return _weights;
                var map = new Dictionary<int, IReadOnlyList<double>>();
                foreach (var kv in Rules)
                    if (kv.Value.Weights != null) map[kv.Key] = kv.Value.Weights;
                return _weights = map;
            }
        }

        /// <summary>
        /// 自校の県の地区 <paramref name="districtId"/> から秋季県大会へ進む校数（issue #1819）。県の合計（advance_total）が
        /// あれば地区の学校数（自校を含む）で按分し、無ければ地区ごとに同じ数（advance_per_group）。
        /// </summary>
        public static int AdvanceForDistrict(int prefectureId, int districtId)
        {
            if (!Rules.TryGetValue(prefectureId, out var r)) return 1;
            if (r.AdvanceTotal == null) return r.AdvancePerDistrict;
            return r.AdvanceOf(districtId, DistrictSizes(r.Districts, null));
        }

        /// <summary>自校の県の地区ごとの学校数（地区Id順・自校を含む・<paramref name="exclude"/> の学校は数えない）。</summary>
        private static IReadOnlyList<int> DistrictSizes(int districtCount, ICollection<int> exclude)
        {
            var sizes = new int[Math.Max(0, districtCount)];
            foreach (var s in NationService.PrefectureSchools)
                if (s.DistrictId is { } d && d >= 0 && d < sizes.Length && (exclude == null || !exclude.Contains(s.Id))) sizes[d]++;
            var mine = NationService.DistrictId ?? 0;
            if (mine >= 0 && mine < sizes.Length && (exclude == null || !exclude.Contains(NationService.ManagerSchoolId))) sizes[mine]++;
            return sizes;
        }

        /// <summary>
        /// 秋季地区予選が「地区の中の少数校ブロックのリーグ戦」か（神奈川・issue #772）。偽＝地区ごとの1トーナメント。
        /// </summary>
        public static bool IsBlockLeagueOf(int prefectureId)
            => Rules.TryGetValue(prefectureId, out var r) && r.IsBlockLeague;

        /// <summary>ブロックリーグ戦の1ブロックの校数（リーグ戦でない県は0）。</summary>
        public static int TeamsPerBlockOf(int prefectureId)
            => Rules.TryGetValue(prefectureId, out var r) ? r.TeamsPerBlock : 0;

        /// <summary>ブロックリーグ戦の各ブロックから県大会へ進む校数（リーグ戦でない県は0）。</summary>
        public static int AdvancePerBlockOf(int prefectureId)
            => Rules.TryGetValue(prefectureId, out var r) ? r.AdvancePerBlock : 0;

        /// <summary>夏の代表校を秋季県大会へ推薦するか（<c>seed_exemption</c>）。</summary>
        public static bool SeedExemptionOf(int prefectureId)
            => Rules.TryGetValue(prefectureId, out var r) && r.SeedExemption;

        /// <summary>秋季県大会へ推薦する夏の代表校の数（<see cref="SummerSeedRecommendation.CountOf"/>）。夏に東西へ割れる東京は2校。</summary>
        public static int SummerSeedCountOf(int prefectureId)
            => SummerSeedRecommendation.CountOf(SeedExemptionOf(prefectureId), SummerRegions.NewGameSplitNames(prefectureId).Count > 0);

        /// <summary>その県の地区数（0＝地区なし・1＝地区が1つだけの県＝新規開始画面に地区欄を出さない）。東京だけ SummerRegions 側の2択を優先する。
        /// 新規開始画面の地区選択欄向け＝秋季大会の地区予選判定には <see cref="AutumnDistrictsOf"/>、春季には
        /// <see cref="SpringDistrictsOf"/> を使うこと（東京はここで夏の2択を返す。秋季・春季の地区数は pref-formats 側の値）。</summary>
        public static int DistrictsOf(int prefectureId)
        {
            var summerSplit = SummerRegions.NewGameSplitNames(prefectureId).Count;
            if (summerSplit > 0) return summerSplit;
            return Plan.TryGetValue(prefectureId, out var n) ? n : 0;
        }

        /// <summary>新規開始画面の選択肢の名前（夏が2分割の東京・北海道は夏の区画名、他は <see cref="DistrictLabel"/>）。</summary>
        public static string NewGameChoiceLabel(int prefectureId, int choice)
        {
            var names = SummerRegions.NewGameSplitNames(prefectureId);
            return choice >= 0 && choice < names.Count ? names[choice] : DistrictLabel(prefectureId, choice);
        }

        /// <summary>新規開始画面で選んだ選択肢→自校の DistrictId。夏が2分割の県は <see cref="SummerRegions.NewGameDistrictId"/>、他は添字そのもの。</summary>
        public static int NewGameDistrictId(int prefectureId, int choice)
            => SummerRegions.NewGameSplitNames(prefectureId).Count > 0
                ? SummerRegions.NewGameDistrictId(prefectureId, choice) : choice;

        /// <summary>
        /// その県の秋季地区予選の地区数（0＝地区予選なし・秋季県大会がいきなり始まる）。
        /// 秋の定義（<c>data/pref-formats/*.yaml</c> の stages）だけを見る＝<see cref="DistrictsOf"/> と違い
        /// 東京の夏2択（SummerRegions側）を混ぜず、春だけ地区予選がある県（岐阜・三重・京都・issue #1819）も0。
        /// </summary>
        public static int AutumnDistrictsOf(int prefectureId)
            => Rules.TryGetValue(prefectureId, out var r) ? r.Districts : 0;

        /// <summary>その県の春季地区予選の地区数（0＝地区予選なし・春季県大会がいきなり始まる・issue #1819）。</summary>
        public static int SpringDistrictsOf(int prefectureId)
            => Rules.TryGetValue(prefectureId, out var r) ? r.SpringDistricts : 0;

        /// <summary>前年秋の県大会の上位何校が春季地区予選を免除されるか（0＝免除なし・issue #1819）。</summary>
        public static int SpringExemptTopOf(int prefectureId)
            => Rules.TryGetValue(prefectureId, out var r) && r.Spring != null ? Math.Max(0, r.Spring.ExemptAutumnTop) : 0;

        /// <summary>
        /// 自校の県の春の地区 <paramref name="districtId"/> から春季県大会へ進む校数（issue #1819）。春の合計（spring.advance_total）が
        /// あれば、予選に出る学校の数（免除の学校を除き・自校を含む）で按分する。無ければ秋と同じ数。
        /// </summary>
        public static int SpringAdvanceForDistrict(int prefectureId, int districtId, ICollection<int> exemptIds)
        {
            if (!Rules.TryGetValue(prefectureId, out var r)) return 1;
            return r.SpringAdvanceOf(districtId, DistrictSizes(r.PlanDistricts, exemptIds));
        }

        /// <summary>
        /// 表示名。東京は夏のブラケット名（東東京/西東京）で出す（<see cref="SummerRegions.SplitDistrictNames"/>
        /// と同じ順序＝index 0/1 がそのまま Split 0/1 に対応）。地区予選のある県（神奈川・兵庫・愛知・北海道）は
        /// YAML の districts: の実名（地区Id順・issue #725）。名前の数が地区数と食い違う県だけ「第N地区」。
        /// </summary>
        public static string DistrictLabel(int prefectureId, int districtId)
        {
            var names = SummerRegions.SplitDistrictNames(prefectureId);
            if (districtId >= 0 && districtId < names.Count) return names[districtId];
            if (Rules.TryGetValue(prefectureId, out var rule) && rule.NameOf(districtId) is { } name) return name;
            return "第" + (districtId + 1) + "地区";
        }

        /// <summary>
        /// 大会名に添える地区名（例「湘南地区」。issue #725）。実名に「地区」を足し、番号の名前はそのまま。
        /// </summary>
        public static string DistrictTitleName(int prefectureId, int districtId)
        {
            var label = DistrictLabel(prefectureId, districtId);
            return label.EndsWith("地区", StringComparison.Ordinal) ? label : label + "地区";
        }

        private static IReadOnlyDictionary<int, PrefFormatDistrictParser.AutumnDistrictRule> LoadRules()
        {
            var texts = ReadAllYaml();
            if (texts == null) return new Dictionary<int, PrefFormatDistrictParser.AutumnDistrictRule>();
            try
            {
                return PrefFormatDistrictParser.BuildRules(texts);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[県内地区] 規則の解釈失敗（{e.Message}）。地区予選なしで継続。");
                return new Dictionary<int, PrefFormatDistrictParser.AutumnDistrictRule>();
            }
        }

        /// <summary>Resources（DataFiles）の県別 YAML を全部読む（regional-tournaments は地区表ではないので除く）。無ければ null。</summary>
        private static List<string> ReadAllYaml()
        {
            try
            {
                var files = DataFiles.ReadAll(RelativeDir);
                if (files.Count == 0) return null;
                var texts = new List<string>();
                foreach (var (name, text) in files)
                {
                    if (name == "regional-tournaments") continue;
                    texts.Add(text);
                }
                return texts;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[県内地区] 規則の読込失敗（{e.Message}）。進出校数は1校で継続。");
                return null;
            }
        }

        private static IReadOnlyDictionary<int, int> Load()
        {
            try
            {
                var dir = DataFiles.Describe(RelativeDir);
                var files = DataFiles.ReadAll(RelativeDir);
                if (files.Count > 0)
                {
                    var texts = new List<string>();
                    foreach (var (name, text) in files)
                    {
                        // 地区表ではない（大会の地区＝地方大会の枠表）ので読まない。
                        if (name == "regional-tournaments") continue;
                        texts.Add(text);
                    }
                    var plan = PrefFormatDistrictParser.BuildPlan(texts);
                    Debug.Log($"[県内地区] 読込成功: {plan.Count} 県が地区を持つ");
                    return plan;
                }
                Debug.LogWarning($"[県内地区] Resources に pref-formats が無い（{dir}）。地区なしで継続。");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[県内地区] 読込失敗（{e.Message}）。地区なしで継続。");
            }
            return new Dictionary<int, int>();
        }
    }
}
