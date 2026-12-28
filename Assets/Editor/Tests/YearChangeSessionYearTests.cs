using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;
using KokoSim.Unity.Shell;
using KokoSim.Unity.Components;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>年度替わりの時点で GameSession.Year が暦の年度にそろう（issue #2496）。</summary>
    public class YearChangeSessionYearTests
    {
        [SetUp]
        public void NewGame() => SaveGameIO.StartNewSchool("舞鶴", NationService.DefaultPrefectureId, null, 42UL);

        [TearDown]
        public void Cleanup() => SaveGameIO.ResetForNewGame();

        private static void AdvanceToNextYear()
        {
            var y = GameClock.YearIndex;
            for (var i = 0; i < 80 && GameClock.YearIndex == y; i++) GameClock.Advance(1);
            Assert.AreEqual(y + 1, GameClock.YearIndex, "前提: 年度が替わった");
        }

        [Test]
        public void AfterYearChange_SessionYearFollowsClock_AndRecordIsEmpty()
        {
            // 年度の最後の週へ飛ぶ（セーブの週だけ書き換える。大会に入っていない状態で年を越すため）。
            var save = SaveGameIO.Capture();
            save.Week = new SeasonCalendar().WeeksPerYear - 1;
            SaveGameIO.Restore(save);
            Assert.IsFalse(GameSession.Current.InTournament, "前提: 大会に入っていない");

            // 1年目の公式戦を1つ入れる。年内は「1勝0敗」になる。
            var year = GameClock.YearIndex;
            GameSession.Current.Year = year;
            GameSession.Current.MatchHistory.Add(new MatchRecord
            {
                Year = year, Kind = TournamentKind.Summer, RoundName = "1回戦",
                OwnName = "舞鶴", OpponentName = "相手", OwnRuns = 3, OpponentRuns = 1,
            });
            var inYear = ScoreboardStrip.RecordNow();
            Assert.AreEqual("今季の公式戦", inYear.Label, "前提: 年内の見出し");
            Assert.AreEqual("1勝0敗", inYear.Text, "前提: 年内は前の試合が数えられる");

            GameClock.Advance(1);
            Assert.AreEqual(year + 1, GameClock.YearIndex, "前提: 年度が替わった");
            Assert.IsFalse(GameSession.Current.InTournament, "前提: 年明けは大会中ではない");
            Assert.AreEqual(GameClock.YearIndex, GameSession.Current.Year);
            var now = ScoreboardStrip.RecordNow();
            Assert.AreEqual("今季の公式戦", now.Label);
            Assert.AreEqual("0勝0敗", now.Text);
        }

        [Test]
        public void Restore_OutsideTournament_TakesClockYear_EvenIfSavedYearIsStale()
        {
            AdvanceToNextYear();
            var s = SaveGameIO.Capture();
            s.Tournament = null;   // 大会に入っていない時点で保存された旧セーブ
            s.SessionYear = GameClock.YearIndex - 1;   // 4月に保存された旧セーブ
            SaveGameIO.Restore(s);
            Assert.AreEqual(GameClock.YearIndex, GameSession.Current.Year);
        }
    }
}
