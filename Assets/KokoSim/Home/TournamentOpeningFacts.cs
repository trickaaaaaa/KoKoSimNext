using System;
using System.Text.RegularExpressions;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;

namespace KokoSim.Unity.Home
{
    /// <summary>大会の開幕の幕に出す中身（設計書06 §3.10c）。いま入っている大会から組み立てる。</summary>
    public sealed class TournamentOpeningFacts
    {
        /// <summary>「2028年　夏」。</summary>
        public string Season = "";
        /// <summary>大会名（年は <see cref="Season"/> に出すので外す）。</summary>
        public string Name = "";
        /// <summary>出場校の数。</summary>
        public int Schools;
        /// <summary>勝ち上がった先（「関東大会へ」「県大会へ」）。夏の県大会（甲子園へ1校は当たり前）と、先の決まらない大会は空文字＝出さない。</summary>
        public string GoalLabel = "";
        /// <summary>勝ち上がれる学校の数。</summary>
        public int GoalSchools;
        /// <summary>自校の最初の試合の日（"7月14日"）。</summary>
        public string FirstMatch = "";
        /// <summary>最初の相手。まだ決まっていなければ空文字＝出さない。</summary>
        public string Opponent = "";
        /// <summary>最初の相手の総合ランク。</summary>
        public string OpponentGrade = "";
        /// <summary>決勝の球場（背景の絵を選ぶ）。地区予選は市営球場。</summary>
        public Stadium Stadium;
        /// <summary>背景に添える球場の名前（「決勝　横浜スタジアム」）。名前の無い汎用の球場は空文字＝出さない。</summary>
        public string StadiumLabel = "";

        /// <summary>いまの大会の中身。大会に入っていなければ null。</summary>
        public static TournamentOpeningFacts Current(string season)
        {
            var s = GameSession.Current;
            if (!s.InTournament) return null;
            var facts = new TournamentOpeningFacts
            {
                Season = season,
                Name = Regex.Replace(s.Title, "^\\d+年\\s*", ""),
                Schools = s.Runner.FieldSize,
                FirstMatch = s.NextMatchDateLabel,
            };
            (facts.GoalLabel, facts.GoalSchools) = GoalOf(s);
            facts.Stadium = FinalStadium(s.Kind, NationService.PrefectureId, MatchStadium.RegionalHostPrefectureId(s.Year));
            facts.StadiumLabel = LabelOf(facts.Stadium);
            if (s.Runner.NextOpponent is { } opponent)
            {
                facts.Opponent = opponent.Name;
                facts.OpponentGrade = OpponentRank.Of(opponent).ToString();
            }
            return facts;
        }

        /// <summary>
        /// その大会の決勝の球場。試合で実際に使う球場の引き方（<see cref="MatchStadium"/>）と同じ所から引く。
        /// 地区予選は決勝も市営球場で行うので、序盤の球場。
        /// </summary>
        /// <param name="hostPrefectureId">秋の地区大会の開催県（ほかの大会では使わない）。</param>
        public static Stadium FinalStadium(TournamentKind kind, int prefectureId, int? hostPrefectureId)
        {
            var district = kind == TournamentKind.AutumnDistrict || kind == TournamentKind.SpringDistrict;
            return MatchStadium.ForStadium(kind, district ? (int?)null : 1, null, prefectureId, hostPrefectureId);
        }

        internal static string LabelOf(Stadium stadium)
        {
            if (stadium == null || stadium.Id == Stadium.PrefLarge.Id || stadium.Id == Stadium.MunicipalSmall01.Id
                || stadium.Id == Stadium.MunicipalSmall02.Id) return "";
            return stadium.Id == Stadium.Koshien.Id ? DisplayNames.Current.Koshien : "決勝　" + stadium.Name;
        }

        private static (string, int) GoalOf(GameSession s)
        {
            switch (s.Kind)
            {
                case TournamentKind.AutumnDistrict:
                case TournamentKind.SpringDistrict:
                    return ("県大会へ", s.Runner is BlockLeagueRunner league
                        ? league.BuildBlockViews().Count * league.AdvancePerBlock
                        : s.DistrictKnockoutAdvance(s.Kind));
                case TournamentKind.Autumn:
                    return RegionalGoal(RegionalFormatProvider.ForRegion(PrefectureNames.RegionOf(NationService.PrefectureId)));
                case TournamentKind.Spring:
                    return RegionalGoal(RegionalFormatProvider.SpringFormatFor(NationService.PrefectureId));
                default:
                    return ("", 0);
            }
        }

        /// <summary>
        /// 県大会から地区大会へ進める数。県大会が地区大会を兼ねる北海道・東京（秋）と、最後の1校を県どうしの決定戦で決める年は、
        /// 県大会だけでは数が決まらないので出さない。
        /// </summary>
        private static (string, int) RegionalGoal(RegionalFormat format)
        {
            if (format == null || format.SinglePrefecture) return ("", 0);
            var prefecture = PrefectureNames.JisOrder[NationService.PrefectureId];
            var year = SeasonClock.SeasonBaseYear + (GameClock.YearIndex - 1);
            if (format.PlayoffCandidateIndex(prefecture, year) != null) return ("", 0);
            return (PrefectureNames.RegionDisplayName(format.Region) + "大会へ", Math.Max(1, format.BerthsFor(prefecture, year)));
        }
    }
}
