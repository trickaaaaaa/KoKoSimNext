using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 番狂わせの名声デルタは、畳み込みの遅れ（引退後）に関わらず、渡された試合時点の自校の強さで決まる（issue #2487）。
    /// </summary>
    public class UpsetFameSelfStrengthTests
    {
        [SetUp]
        public void NewGame() => SaveGameIO.ResetForNewGame();

        [Test]
        public void Delta_UsesGivenSelfStrength_NotCurrent()
        {
            var opp = NationService.SchoolById(1);
            Assume.That(opp, Is.Not.Null, "相手校が引けない（前提が崩れた）");
            var m = new BracketMatch("2回戦", 4, "自校", "相手", NationService.ManagerSchoolId, opp.Id, 3, 1, true);
            var list = new[] { m };

            ManagerService.RecordTournamentUpsets(list, opp.Strength);
            var sameTier = ManagerService.PendingUpsetFameDelta;

            SaveGameIO.ResetForNewGame();
            ManagerService.RecordTournamentUpsets(list, opp.Strength - 40);
            var weakSelf = ManagerService.PendingUpsetFameDelta;

            SaveGameIO.ResetForNewGame();
            ManagerService.RecordTournamentUpsets(list, opp.Strength);
            Assert.AreEqual(sameTier, ManagerService.PendingUpsetFameDelta, 1e-9, "同じ強さなら同じ値");
            Assert.Greater(weakSelf, sameTier, "弱い自校で勝つほうが金星＝値が大きい");
        }

        /// <summary>春季大会の勝ちだけを分けて数え、セーブを往復し、年度末の総括で 0 に戻る（issue #1820）。</summary>
        [Test]
        public void SpringWins_AreCountedSeparately_SavedAndCleared()
        {
            var me = NationService.ManagerSchoolId;
            BracketMatch Match(bool win) => win
                ? new BracketMatch("2回戦", 4, "自校", "相手", me, 1, 3, 1, true)
                : new BracketMatch("3回戦", 3, "相手", "自校", 1, me, 3, 1, true);

            ManagerService.RecordTournamentUpsets(new[] { Match(true), Match(true), Match(false) }, 50, spring: true);
            ManagerService.RecordTournamentUpsets(new[] { Match(true) }, 50);   // 夏・秋の勝ちは数えない

            var saved = new KokoSim.Engine.Saves.SaveState();
            ManagerService.Capture(saved);
            Assert.AreEqual(2, saved.ManagerSpringWinsThisYear);

            SaveGameIO.ResetForNewGame();
            ManagerService.Capture(saved);
            Assert.AreEqual(0, saved.ManagerSpringWinsThisYear, "新しいゲームに持ち越している");

            ManagerService.RecordTournamentUpsets(new[] { Match(true) }, 50, spring: true);
            ManagerService.ApplyYearlyGrowth(1);
            ManagerService.Capture(saved);
            Assert.AreEqual(0, saved.ManagerSpringWinsThisYear, "総括の後も残っている");
        }
    }
}
