using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Season;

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
        /// <summary>「夏の甲子園へ」。</summary>
        public string GoalLabel = "";
        /// <summary>夏の甲子園へ行ける数（北海道と東京は2校）。</summary>
        public int GoalSchools;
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
                GoalLabel = "夏の" + DisplayNames.Current.Koshien + "へ",
                GoalSchools = System.Math.Max(1, SummerRegions.NewGameSplitNames(prefectureId).Count),
                Stadium = RegionalStadiumTier.FinalStadiumFor(prefectureId, summer: true).Name,
            };
        }
    }
}
