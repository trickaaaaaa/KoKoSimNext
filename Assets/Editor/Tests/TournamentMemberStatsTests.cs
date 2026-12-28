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
        private const int SacOnly = 5;

        private static PlayerStats StatsOf(int id)
        {
            var result = new GameResult
            {
                AwayName = "自校", HomeName = "相手", AwayRuns = 3, HomeRuns = 1, InningsPlayed = 9, TotalPitches = 0, PitcherChanges = 0,
                AwayBatting = new[]
                {
                    new BattingLine(1, FieldPosition.CenterField, "野手", 4, 4, 2, 0, 0, 1, 0, 1, 0, SourceId: Batter),
                    new BattingLine(2, FieldPosition.Pitcher, "二刀流", 4, 4, 1, 0, 0, 1, 2, 1, 0, SourceId: TwoWay),
                    // 打席1・打数0・打点1（犠飛だけ）の代打（issue #3013）
                    new BattingLine(3, FieldPosition.LeftField, "代打", 1, 0, 0, 0, 0, 0, 1, 0, 0, SourceId: SacOnly, SacrificeFlies: 1),
                },
                AwayPitching = new[]
                {
                    new PitchingLine("二刀流", 27, 30, 5, 3, 8, 2, 100, SourceId: TwoWay, EarnedRuns: 3),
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
            // 列が入れ替わっても気づくよう、値そのもので突き合わせる（本塁打1・打点2・自責3を27アウトで防御率3.00）。
            Assert.AreEqual(".250", row.Avg);
            Assert.AreEqual("1", row.HomeRuns);
            Assert.AreEqual("2", row.Rbi);
            Assert.AreEqual("3.00", row.Era);
            Assert.AreEqual("9", row.Innings);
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
        public void FillStats_PlateAppearanceWithoutAtBat_ShowsRbiAndHomeRunsButDashAvg()
        {
            var row = Fill(StatsOf(SacOnly));
            Assert.AreEqual("—", row.Avg);
            Assert.AreEqual("0", row.HomeRuns);
            Assert.AreEqual("1", row.Rbi);
        }

        [Test]
        public void ScopeForTournament_ResetsOnlyWhenTournamentChanges()
        {
            var chosen = TournamentPreviewState.StatScope.CurrentTournament;
            var summer = (TournamentKind.SummerKoshien, 1);
            // 同じ大会（種類も年も同じ）の間は選んだ切替を保つ。
            Assert.AreEqual(chosen, TournamentPreviewState.ScopeForTournament(chosen, summer, summer));
            // 種類が替われば既定へ。年だけ替わっても（センバツ→次の年のセンバツ）既定へ。
            Assert.AreEqual(TournamentPreviewState.StatScope.RegionalQualifier,
                TournamentPreviewState.ScopeForTournament(chosen, summer, (TournamentKind.SenbatsuKoshien, 1)));
            Assert.AreEqual(TournamentPreviewState.StatScope.PrefQualifier,
                TournamentPreviewState.ScopeForTournament(chosen, summer, (TournamentKind.SummerKoshien, 2)));
            // 最初の描画（まだ何も覚えていない）も既定から。
            Assert.AreEqual(TournamentPreviewState.StatScope.PrefQualifier,
                TournamentPreviewState.ScopeForTournament(chosen, null, summer));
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
