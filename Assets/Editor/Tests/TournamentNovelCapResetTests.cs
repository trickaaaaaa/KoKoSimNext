using System.Reflection;
using KokoSim.Engine.Season;
using KokoSim.Unity.Home;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>大会中も練習1週（7日）ごとに「1週にノベルへ出すのは3件まで」を数え直す（issue #2505）。</summary>
    public class TournamentNovelCapResetTests
    {
        [SetUp]
        public void NewGame() { SaveGameIO.ResetForNewGame(); EventService.Clear(); }

        [TearDown]
        public void Cleanup() { EventService.Clear(); SaveGameIO.ResetForNewGame(); }

        private static int Queued()
            => (int)typeof(EventService).GetField("_queuedThisWeek", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);

        [Test]
        public void AdvanceDay_InTournament_ResetsNovelCountEveryPracticeWeek()
        {
            TournamentEntry.Enter(TournamentKind.Summer);
            var s = GameSession.Current;
            Assume.That(s.InTournament, "前提: 大会に入っている");
            EventService.Clear();

            for (var i = 0; i < 4; i++) EventService.Push("spring_entry", null, null);
            Assert.AreEqual(3, Queued(), "3件で止まる");

            var reset = false;
            for (var d = 0; d < 7 && !reset; d++)
            {
                HomeState.Current.AdvanceDay();
                reset = Queued() != 3;
                if (!reset) Assert.AreEqual(3, Queued(), "同じ週の間は3件のまま");
            }
            Assert.IsTrue(reset, "7日進めると数え直される");
        }
    }
}
