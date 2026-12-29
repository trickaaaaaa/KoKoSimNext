using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>練習試合の相手校の成績は通算にだけ積まれ、今大会・この秋には積まれない（issue #2554）。</summary>
    public class PracticeMatchOpponentStatsTests
    {
        private const int Hits = 3;
        private const int PlayerId = 777001;

        [SetUp]
        public void NewGame() => SaveGameIO.ResetForNewGame();

        [TearDown]
        public void Cleanup() => SaveGameIO.ResetForNewGame();

        [Test]
        public void CompletePracticeMatch_FoldsOpponentIntoCareerOnly()
        {
            var manager = NationService.ManagerSchool();
            var opponent = NationService.PrefectureSchools.First(s => s.Id != manager.Id);
            var stats = NationService.TournamentStats;
            stats.StartTournament(TournamentKind.Autumn, 1);

            var session = GameSession.Current;
            session.EnterPracticeMatchFlow(opponent, 10);
            // 先攻/後攻（BeginPracticeMatch の控え）が既定の false＝自校が後攻＝相手が先攻
            var result = new GameResult
            {
                AwayName = opponent.Name, HomeName = "自校", AwayRuns = 1, HomeRuns = 2,
                InningsPlayed = 9, TotalPitches = 0, PitcherChanges = 0,
                HomeBatting = new BattingLine[0],
                AwayBatting = new[]
                {
                    new BattingLine(1, FieldPosition.CenterField, "相手1番", 4, 4, Hits, 0, 0, 0, 0, 0, 0, SourceId: PlayerId),
                },
                HomePitching = new PitchingLine[0],
                AwayPitching = new PitchingLine[0],
            };
            session.CompletePracticeMatch(result);

            Assert.AreEqual(Hits, stats.CareerForSchool(opponent.Id)?.Get(PlayerId)?.Batting.Hits ?? 0, "通算には積む");
            Assert.AreEqual(0, stats.ForSchool(opponent.Id)?.Get(PlayerId)?.Batting.Hits ?? 0, "今大会には積まない");
            Assert.AreEqual(0, stats.AutumnSeasonForSchool(opponent.Id)?.Get(PlayerId)?.Batting.Hits ?? 0, "この秋には積まない");
        }

        /// <summary>新しく始めたら、前の進行の練習試合の先攻・後攻も忘れる（残ると、次の成績が自校と相手で入れ替わる）。</summary>
        [Test]
        public void NewGame_ForgetsWhoBattedFirstInTheLastPracticeMatch()
        {
            var field = typeof(GameSession).GetField("_practiceManagerIsAway",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            field.SetValue(GameSession.Current, true);
            SaveGameIO.ResetForNewGame();
            Assert.AreEqual(false, field.GetValue(GameSession.Current));
        }

        /// <summary>練習試合の分析記録の Week は年内の週（GameClock.Week）。通算の週（_practiceWeek）ではない（issue #3067）。</summary>
        [Test]
        public void CompletePracticeMatch_RecordsWeekOfYear_NotAbsolutePracticeWeek()
        {
            var opponent = NationService.PrefectureSchools.First(s => s.Id != NationService.ManagerSchool().Id);
            var session = GameSession.Current;
            session.EnterPracticeMatchFlow(opponent, 100);   // 通算の週（2年目相当）
            var before = session.Analytics.Games.Count;
            // 申込の受諾判定（運）を通さず、実際に試合を最後まで回す（空の試合は記録されない）
            var live = new PlayerMatchResolver().BeginLive(
                NationService.ManagerSchool(), opponent, GameSession.PracticeMatchRng(opponent.Id, 100), true);
            session.CompletePracticeMatch(live.Progression.FinishRemaining());
            var games = session.Analytics.Games;
            Assert.AreEqual(before + 1, games.Count, "分析記録が積まれていない");
            Assert.AreEqual(GameClock.Week, games[games.Count - 1].Header.Week);
            Assert.Less(games[games.Count - 1].Header.Week, 50);
        }
    }
}
