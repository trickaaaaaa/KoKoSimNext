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
            AdvanceToNextYear();
            Assert.AreEqual(GameClock.YearIndex, GameSession.Current.Year);
            Assert.AreEqual("0勝0敗", ScoreboardStrip.RecordNow().Text);
        }

        [Test]
        public void Restore_OutsideTournament_TakesClockYear_EvenIfSavedYearIsStale()
        {
            AdvanceToNextYear();
            var s = SaveGameIO.Capture();
            Assert.IsNull(s.Tournament, "前提: 大会中ではない（week=" + GameClock.Week + " mode=" + GameSession.Current.Mode + "）");
            s.SessionYear = GameClock.YearIndex - 1;   // 4月に保存された旧セーブ
            SaveGameIO.Restore(s);
            Assert.AreEqual(GameClock.YearIndex, GameSession.Current.Year);
        }
    }
}
