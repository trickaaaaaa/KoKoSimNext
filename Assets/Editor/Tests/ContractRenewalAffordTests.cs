using System.Linq;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>年契約の更新（第45週）でも、払えない段へは上げられない（issue #2482・オーナー決定）。</summary>
    public class ContractRenewalAffordTests
    {
        [SetUp]
        public void NewGame() { SaveGameIO.ResetForNewGame(); ContractRenewalService.Clear(); }

        [TearDown]
        public void Cleanup() { ContractRenewalService.Clear(); SaveGameIO.ResetForNewGame(); }

        /// <summary>契約中の系統が1つ（Lv1）の更新画面を開き、その系統の最上段を返す。</summary>
        private static (string Id, int Max) OpenWithOneContract(double funds)
        {
            var def = ManagerService.ContractList.Contracts.First(d =>
                d.Id != KokoSim.Engine.Season.ScoutPitch.ContractId && d.MaxLevel >= 2);
            ManagerService.Contracts.SetLevel(def.Id, 1);
            ManagerService.Manager.Funds = funds;
            Assert.IsTrue(ContractRenewalService.Begin(), "前提: 更新の画面が開く");
            return (def.Id, def.MaxLevel);
        }

        private static ContractTierOption Option(int level)
            => ContractRenewalService.BuildView().Card.Options.First(o => o.Level == level);

        [Test]
        public void UnaffordableTier_CannotBeSelected_AndTheContractStays()
        {
            var (id, max) = OpenWithOneContract(-100000);   // 年度末の収入の見込みを足しても足りない
            Assert.IsFalse(Option(max).Selectable, "払えない段が選べる");
            Assert.IsTrue(Option(1).Selectable, "いまの段は選べる");
            Assert.IsTrue(Option(0).Selectable, "やめるは選べる");

            ContractRenewalService.Select(max);
            ContractRenewalService.Confirm();
            Assert.AreEqual(1, ManagerService.Contracts.LevelOf(id), "払えない段へ上がった");
        }

        [Test]
        public void AffordableTier_CanBeSelected()
        {
            var (id, max) = OpenWithOneContract(100000);
            Assert.IsTrue(Option(max).Selectable);
            ContractRenewalService.Select(max);
            ContractRenewalService.Confirm();
            Assert.AreEqual(max, ManagerService.Contracts.LevelOf(id));
        }
    }
}
