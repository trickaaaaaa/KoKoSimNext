using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;
using KokoSim.Unity.Tournament;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 大会展望の登録メンバー表の成績6列（打率・本・点・防・回・奪）と、秋の大会の「この秋」呼び名（issue #1849）。
    /// </summary>
    public class TournamentMemberStatsTests
    {
        private const int Batter = 1;
        private const int TwoWay = 2;
        private const int PitcherOnly = 3;
        private const int Bench = 4;

        private static PlayerStats StatsOf(int id)
        {
            var result = new GameResult
            {
                AwayName = "自校", HomeName = "相手", AwayRuns = 3, HomeRuns = 1, InningsPlayed = 9, TotalPitches = 0, PitcherChanges = 0,
                AwayBatting = new[]
                {
                    new BattingLine(1, FieldPosition.CenterField, "野手", 4, 4, 2, 0, 0, 1, 0, 1, 0, SourceId: Batter),
                    new BattingLine(2, FieldPosition.Pitcher, "二刀流", 4, 4, 1, 0, 0, 0, 0, 1, 0, SourceId: TwoWay),
                },
                AwayPitching = new[]
                {
                    new PitchingLine("二刀流", 27, 30, 5, 1, 8, 2, 100, SourceId: TwoWay),
                },
            };
            var book = new StatBook();
            book.FoldGame(result, managerIsAway: true);
            return book.Get(id);
        }

        private static TournamentPreviewState.MemberRow Fill(PlayerStats stats)
        {
            var row = new TournamentPreviewState.MemberRow();
            TournamentPreviewState.FillStats(row, stats);
            return row;
        }

        [Test]
        public void FillStats_PitcherWhoBatted_ShowsBothBattingAndPitching()
        {
            var row = Fill(StatsOf(TwoWay));
            Assert.AreNotEqual("—", row.Avg);
            Assert.AreNotEqual("—", row.HomeRuns);
            Assert.AreNotEqual("—", row.Rbi);
            Assert.AreNotEqual("—", row.Era);
            Assert.AreNotEqual("—", row.Innings);
            Assert.AreEqual("8", row.StrikeOuts);
        }

        [Test]
        public void FillStats_BatterWithoutPitching_ShowsDashForPitchingColumns()
        {
            var row = Fill(StatsOf(Batter));
            Assert.AreNotEqual("—", row.Avg);
            Assert.AreEqual("—", row.Era);
            Assert.AreEqual("—", row.Innings);
            Assert.AreEqual("—", row.StrikeOuts);
        }

        [Test]
        public void FillStats_NoRecord_ShowsDashEverywhere()
        {
            var row = Fill(StatsOf(Bench));
            foreach (var cell in new[] { row.Avg, row.HomeRuns, row.Rbi, row.Era, row.Innings, row.StrikeOuts })
                Assert.AreEqual("—", cell);
        }

        [Test]
        public void ScopeLabel_AutumnIsKonoAki()
            => Assert.AreEqual("この秋", TournamentPreviewState.ScopeLabel(TournamentPreviewState.StatScope.Autumn));

        [TestCase(TournamentKind.AutumnDistrict, TournamentPreviewState.StatScope.Autumn)]
        [TestCase(TournamentKind.Autumn, TournamentPreviewState.StatScope.Autumn)]
        [TestCase(TournamentKind.Regional, TournamentPreviewState.StatScope.Autumn)]
        [TestCase(TournamentKind.Jingu, TournamentPreviewState.StatScope.Autumn)]
        [TestCase(TournamentKind.Summer, TournamentPreviewState.StatScope.CurrentTournament)]
        [TestCase(TournamentKind.Spring, TournamentPreviewState.StatScope.CurrentTournament)]
        [TestCase(TournamentKind.SpringRegional, TournamentPreviewState.StatScope.CurrentTournament)]
        [TestCase(TournamentKind.SummerKoshien, TournamentPreviewState.StatScope.PrefQualifier)]
        [TestCase(TournamentKind.SenbatsuKoshien, TournamentPreviewState.StatScope.RegionalQualifier)]
        public void DefaultScopeOf_FollowsTheTournament(TournamentKind kind, TournamentPreviewState.StatScope expected)
            => Assert.AreEqual(expected, TournamentPreviewState.DefaultScopeOf(kind));
    }
}
