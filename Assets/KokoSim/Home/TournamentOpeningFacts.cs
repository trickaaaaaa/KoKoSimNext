using System;
using System.Text.RegularExpressions;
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
        /// <summary>勝ち上がった先（「甲子園へ」「関東大会へ」「県大会へ」）。先の決まらない大会は空文字＝出さない。</summary>
        public string GoalLabel = "";
        /// <summary>勝ち上がれる学校の数。</summary>
        public int GoalSchools;
        /// <summary>自校の最初の試合の日（"7月14日"）。</summary>
        public string FirstMatch = "";
        /// <summary>最初の相手。まだ決まっていなければ空文字＝出さない。</summary>
        public string Opponent = "";
        /// <summary>最初の相手の総合ランク。</summary>
        public string OpponentGrade = "";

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
            if (s.Runner.NextOpponent is { } opponent)
            {
                facts.Opponent = opponent.Name;
                facts.OpponentGrade = OpponentRank.Of(opponent).ToString();
            }
            return facts;
        }

        private static (string, int) GoalOf(GameSession s)
        {
            switch (s.Kind)
            {
                case TournamentKind.Summer:
                    return (DisplayNames.Current.Koshien + "へ", 1);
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
