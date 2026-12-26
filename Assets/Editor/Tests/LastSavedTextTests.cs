using System.Linq;
using KokoSim.Engine.Match.Game;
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
        public void ProgressInTheSameDay_IsNotSaid_AsSaved()
        {
            EnterSenbatsu();
            Save();
            SaveGameIO.MarkProgress();   // 公式戦の消化（CompleteMatch / PlayMatch）が立てる印
            StringAssert.EndsWith("（保存していない進行があります）", SaveSlotsController.LastSavedText());
            Save();
            StringAssert.EndsWith("（保存済み）", SaveSlotsController.LastSavedText());
        }

        [Test]
        public void ProgressInTheSameWeekOutsideTournament_IsNotSaid_AsSaved()
        {
            Save();
            SaveGameIO.MarkProgress();   // 練習試合の消化（CompletePracticeMatch）が立てる印
            StringAssert.EndsWith("（保存していない進行があります）", SaveSlotsController.LastSavedText());
            GameClock.Advance(1);
            StringAssert.EndsWith("（1週前）", SaveSlotsController.LastSavedText());
        }

        [Test]
        public void WatchingAnOfficialMatch_MarksProgress_AndIsNotSaid_AsSaved()
        {
            EnterSenbatsu();
            Save();
            Assert.IsFalse(SaveGameIO.UnsavedProgress);
            var live = GameSession.Current.BeginMatch();   // ライブ観戦の経路（MatchStartFlow → CompleteMatch）
            var result = live.Progression.SkipDelegateToAi(live.ManagerIsAway, 50);
            GameSession.Current.CompleteMatch(result);
            Assert.IsTrue(SaveGameIO.UnsavedProgress, "CompleteMatch が印を立てる");
            StringAssert.EndsWith("（保存していない進行があります）", SaveSlotsController.LastSavedText());
        }

        [Test]
        public void AutoPlayingAnOfficialMatch_MarksProgress()
        {
            EnterSenbatsu();
            Save();
            GameSession.Current.PlayMatch();
            Assert.IsTrue(SaveGameIO.UnsavedProgress);
        }

        [Test]
        public void FinishingAPracticeMatch_MarksProgress()
        {
            var opponent = NationService.PrefectureSchools.First(x => x.Id != NationService.ManagerSchoolId);
            Save();
            GameSession.Current.EnterPracticeMatchFlow(opponent, 10);
            GameSession.Current.CompletePracticeMatch(new GameResult
            {
                AwayName = opponent.Name, HomeName = "自校", AwayRuns = 1, HomeRuns = 2, InningsPlayed = 9, TotalPitches = 0, PitcherChanges = 0,
                HomeBatting = new BattingLine[0], AwayBatting = new BattingLine[0],
                HomePitching = new PitchingLine[0], AwayPitching = new PitchingLine[0],
            });
            Assert.IsTrue(SaveGameIO.UnsavedProgress);
            StringAssert.EndsWith("（保存していない進行があります）", SaveSlotsController.LastSavedText());
        }

        [Test]
        public void BuyingAndContracts_MarkProgress_ButRefusedOnesDoNot()
        {
            var state = new KokoSim.Unity.Management.ManagementState();
            void Marks(string what, System.Action act)
            {
                Save();
                act();
                Assert.IsTrue(SaveGameIO.UnsavedProgress, what);
                StringAssert.EndsWith("（保存していない進行があります）", SaveSlotsController.LastSavedText());
            }
            ManagerService.Manager.Funds = 0;
            Save();
            state.Buy("gear_batting");
            Assert.IsFalse(SaveGameIO.UnsavedProgress, "買えなかったら何も変わっていない");

            ManagerService.Manager.Funds = 5000;
            Marks("購入", () => state.Buy("gear_batting"));
            Marks("契約", () => state.Sign("coach_batting"));
            Marks("解約", () => state.Cancel("coach_batting"));
            Marks("解約の取り消し", () => state.CancelCancel("coach_batting"));
            Marks("契約の更新の確定", () => ContractRenewalService.Confirm());
        }

        [Test]
        public void ResettingForANewGame_ClearsTheMark()
        {
            SaveGameIO.MarkProgress();
            SaveGameIO.ResetForNewGame();
            Assert.IsFalse(SaveGameIO.UnsavedProgress);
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
