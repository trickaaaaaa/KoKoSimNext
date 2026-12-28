using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Stats;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Season;
using KokoSim.Unity.Analytics;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>選手分析［一覧］の［大会別］は、いまの部員が出た大会だけを挙げる（issue #3067・設計書24 §14.0）。</summary>
    public class PlayerAnalyticsTeamTournamentTests
    {
        private static GameEventLog Game(int year, TournamentKind kind, params int[] batters)
        {
            var pas = batters.Select(b => new PlateAppearanceEvent
            {
                IsTop = true, BatterId = b, Result = default(PlateAppearanceResult),
            }).ToList();
            return new GameEventLog(new GameEventHeader
            {
                SchoolId = MatchRecordBook.ManagerKey, Year = year, Kind = kind, ManagerIsAway = true,
                OwnGrades = batters.ToDictionary(b => b, _ => 1),
            }) { PlateAppearances = pas };
        }

        [Test]
        public void TeamOptions_SkipTournamentsNoCurrentMemberPlayedIn()
        {
            var games = new List<GameEventLog>
            {
                Game(1, TournamentKind.Summer, 10, 11),   // 昔の部員だけ
                Game(2, TournamentKind.Summer, 10, 12),   // 昔の部員だけ
                Game(5, TournamentKind.Summer, 12, 99),   // いまの部員（12）が出た
            };
            var opts = PlayerAnalyticsState.BuildTournamentOptionsFor(games, new HashSet<int> { 12, 13 });
            Assert.AreEqual(1, opts.Count);
            Assert.AreEqual(5, opts[0].Year);
        }

        [Test]
        public void TeamOptions_MatchSinglePlayerOptions()
        {
            var games = new List<GameEventLog> { Game(1, TournamentKind.Summer, 10), Game(2, TournamentKind.Autumn, 10, 11) };
            Assert.AreEqual(2, PlayerAnalyticsState.BuildTournamentOptionsFor(games, new[] { 10 }).Count);
            Assert.AreEqual(1, PlayerAnalyticsState.BuildTournamentOptionsFor(games, new[] { 11 }).Count);
        }
    }
}
