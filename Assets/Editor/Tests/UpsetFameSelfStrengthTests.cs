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
    }
}
