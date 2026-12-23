using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Unity.Saves;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 「タイトルへ戻る」の確認に出す、最後の保存からの経過（issue #2577）。大会は日で進み暦の週は止まる＝
    /// 週だけを見ていたので、大会中に何日進めても「（保存済み）」と出ていた。
    /// </summary>
    public class LastSavedTextTests
    {
        private System.IDisposable _sandbox;

        [SetUp]
        public void NewGame()
        {
            _sandbox = SaveSandbox.Enter(copyRealSlots: false);
            SaveGameIO.ResetForNewGame();
            NationService.SetSchoolIdentity("検証", NationService.DefaultPrefectureId, null);
        }

        [TearDown]
        public void Cleanup()
        {
            SaveGameIO.ResetForNewGame();
            _sandbox.Dispose();
        }

        private static void Save() => SaveGameIO.CompleteSave(SaveSlots.PathFor("manual1"), SaveGameIO.Capture());

        private static void EnterSenbatsu()
        {
            GameSession.Current.SetPendingSenbatsuField(new[] { NationService.ManagerSchoolId, 5 }, "");
            SenbatsuEntry.Announce();
            SenbatsuEntry.OpenIfPending();
            Assert.IsTrue(GameSession.Current.InTournament);
        }

        [Test]
        public void NeverSaved()
            => StringAssert.Contains("まだ一度も保存していません", SaveSlotsController.LastSavedText());

        [Test]
        public void OrdinaryWeeks_AreCountedInWeeks()
        {
            Save();
            StringAssert.EndsWith("（保存済み）", SaveSlotsController.LastSavedText());
            GameClock.Advance(2);
            StringAssert.EndsWith("（2週前）", SaveSlotsController.LastSavedText());
        }

        [Test]
        public void DuringATournament_AreCountedInDays()
        {
            EnterSenbatsu();
            Save();
            StringAssert.EndsWith("（保存済み）", SaveSlotsController.LastSavedText());

            for (var i = 0; i < 3; i++) GameSession.Current.AdvanceDay();

            StringAssert.EndsWith("（3日前）", SaveSlotsController.LastSavedText());
            Save();
            StringAssert.EndsWith("（保存済み）", SaveSlotsController.LastSavedText());
        }

        [Test]
        public void SavedBeforeTheTournament_CountsFromTheOpening()
        {
            Save();
            EnterSenbatsu();
            GameSession.Current.AdvanceDay();
            StringAssert.EndsWith("（1日前）", SaveSlotsController.LastSavedText());
        }

        [Test]
        public void DeletingTheSlotInPlay_StopsSayingSaved()
        {
            Save();
            Assert.IsTrue(SaveSlots.Delete("manual1"));
            StringAssert.Contains("まだ一度も保存していません", SaveSlotsController.LastSavedText());
        }
    }
}
