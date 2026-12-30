using System.Collections.Generic;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;

namespace KokoSim.Unity.NewGame
{
    /// <summary>県選択の右側に出す県の紹介（設計書06 §3.0a・2026-12-30 オーナー決定）。全国を作らずに引ける物だけで組む。</summary>
    public sealed class PrefectureProfile
    {
        /// <summary>地方の名前。県名と同じになる北海道・東京都は空文字。</summary>
        public string Region = "";
        public string Name = "";
        /// <summary>高校の数。</summary>
        public int Schools;
        /// <summary>いちばん多い県を1とした割合。</summary>
        public float SchoolsRatio;
        /// <summary>秋の大会の進み方（「地区予選」「県大会へ」「関東大会へ」と、その形式）。</summary>
        public List<(string Label, string Text)> Autumn = new List<(string, string)>();
        /// <summary>夏の決勝の球場。</summary>
        public string Stadium = "";

        public static PrefectureProfile Of(int prefectureId)
        {
            var name = PrefectureNames.JapaneseOf(prefectureId);
            var region = PrefectureNames.RegionDisplayName(PrefectureNames.RegionOf(prefectureId));
            var most = 1;
            for (var i = 0; i < PrefectureNames.JisOrder.Count; i++) most = System.Math.Max(most, NationGenerator.SchoolCountOf(i));
            var schools = NationGenerator.SchoolCountOf(prefectureId);
            return new PrefectureProfile
            {
                Region = region == name ? "" : region,
                Name = name,
                Schools = schools,
                SchoolsRatio = (float)schools / most,
                Autumn = AutumnOf(prefectureId),
                Stadium = RegionalStadiumTier.FinalStadiumFor(prefectureId, summer: true).Name,
            };
        }

        /// <summary>
        /// 秋の大会の進み方。地区予選の形と進める数は <c>data/pref-formats</c>、地区大会へ進める数は地区大会の枠の表から引く
        /// ＝ゲームで実際に行う形そのもの。
        /// </summary>
        private static List<(string, string)> AutumnOf(int prefectureId)
        {
            var main = MainTournament(prefectureId);
            var rows = new List<(string, string)>();
            if (DistrictPlanProvider.Rules.TryGetValue(prefectureId, out var rule) && rule.Districts > 0)
            {
                var unit = prefectureId == Hokkaido ? "支部" : "地区";
                rows.Add((unit + "予選", rule.Districts + unit + "・" + (rule.IsBlockLeague ? rule.TeamsPerBlock + "校ずつのリーグ戦" : "勝ち抜き戦")));
                rows.Add((main + "へ", rule.IsBlockLeague ? "各組の上位" + rule.AdvancePerBlock + "校"
                    : rule.AdvanceTotal is { } total ? "合わせて" + total + "校"
                    : "各" + unit + "の上位" + rule.AdvancePerDistrict + "校"));
            }
            else rows.Add((main, "予選なし・全校の勝ち抜き戦"));

            var format = RegionalFormatProvider.ForRegion(PrefectureNames.RegionOf(prefectureId));
            if (format == null) return rows;
            if (format.SinglePrefecture)
            {
                rows.Add((DisplayNames.Current.JinguShort + "へ", "優勝校"));
                return rows;
            }
            var name = PrefectureNames.JisOrder[prefectureId];
            rows.Add((PrefectureNames.RegionDisplayName(format.Region) + "大会へ", "上位" + format.BerthsFor(name, SeasonClock.SeasonBaseYear) + "校"
                + (format.PlayoffCandidateIndex(name, SeasonClock.SeasonBaseYear) != null ? "＋決定戦の勝者" : "")));
            return rows;
        }

        private const int Hokkaido = 0, Tokyo = 12, Kyoto = 25, Osaka = 26;

        private static string MainTournament(int prefectureId) => prefectureId switch
        {
            Hokkaido => "全道大会",
            Tokyo => "都大会",
            Kyoto or Osaka => "府大会",
            _ => "県大会",
        };
    }
}
