using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>ホームのチーム成績（打撃・投手の2つの表）。部員の記録を合算してから率を出す。</summary>
    public class HomeTeamStatsTests
    {
        [SetUp]
        public void NewGame() => SaveGameIO.ResetForNewGame();

        private static string[] Values(string section)
            => TeamStatsService.TeamTotals().Where(r => r.Section == section).Select(r => r.Label + " " + r.Career).ToArray();

        [Test]
        public void TeamTotals_AddPlayersUp_ThenComputeRates()
        {
            var ids = RosterService.Active.Take(3).Select(p => p.Id).ToArray();
            var result = new GameResult
            {
                AwayName = "相手", HomeName = "自校", AwayRuns = 3, HomeRuns = 3,
                InningsPlayed = 9, TotalPitches = 120, PitcherChanges = 0,
                HomeBatting = new[]
                {
                    new BattingLine(1, FieldPosition.CenterField, "一番", PlateAppearances: 5, AtBats: 4, Hits: 2, Doubles: 1, Triples: 0, HomeRuns: 1,
                        Rbi: 3, Walks: 1, StrikeOuts: 0, SourceId: ids[0]),
                    new BattingLine(2, FieldPosition.LeftField, "二番", PlateAppearances: 4, AtBats: 4, Hits: 0, Doubles: 0, Triples: 0, HomeRuns: 0,
                        Rbi: 0, Walks: 0, StrikeOuts: 2, SourceId: ids[1]),
                },
                HomePitching = new[] { new PitchingLine("投手", Outs: 27, BattersFaced: 36, Hits: 6, Runs: 3, StrikeOuts: 8, Walks: 2, Pitches: 120, SourceId: ids[2], HitBatters: 1, EarnedRuns: 2) },
            };
            GameSession.Current.Stats.FoldGame(result, managerIsAway: false);

            CollectionAssert.AreEqual(new[] { "打率 .250", "OPS 1.083", "本塁打 1", "打点 3" }, Values("打撃"));
            CollectionAssert.AreEqual(new[] { "防御率 2.00", "WHIP 0.89", "奪三振 8", "与四死球 3" }, Values("投手"));
        }

        [Test]
        public void TeamTotals_WithoutRecords_ShowDashes()
        {
            Assert.AreEqual(8, TeamStatsService.TeamTotals().Count);
            Assert.IsTrue(TeamStatsService.TeamTotals().All(r => r.Career == "—" && r.Official == "—" && r.Tournament == "—"));
        }
    }
}
