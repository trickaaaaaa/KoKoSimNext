using KokoSim.Engine.Nation;
using KokoSim.Engine.Season;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// 他県の学校と当たる大会で、相手校の県名を出すかの判定と文言（issue #1848）。
    /// 県内だけの大会（県大会・地区予選）は全員が同じ県＝県名は情報にならないので出さない。
    /// ホームの次戦カードと大会展望の名簿が同じ判定を使う。
    /// </summary>
    public static class OpponentPrefecture
    {
        public static bool Shown(TournamentKind kind) =>
            kind is TournamentKind.Regional or TournamentKind.SpringRegional or TournamentKind.Jingu
                or TournamentKind.SummerKoshien or TournamentKind.SenbatsuKoshien;

        /// <summary>他県と当たる大会なら「茨城県」、そうでなければ空。</summary>
        public static string NameFor(TournamentKind kind, School school) =>
            school != null && Shown(kind) ? PrefectureNames.JapaneseOf(school.PrefectureId) : "";

        /// <summary>ランクチップの前に置く見出し。他県と当たる大会は「茨城県・ランク」、県内の大会は「ランク」。</summary>
        public static string RankLabel(TournamentKind kind, School school)
        {
            var name = NameFor(kind, school);
            return name.Length == 0 ? "ランク" : name + "・ランク";
        }
    }
}
