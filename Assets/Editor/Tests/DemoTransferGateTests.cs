using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 体験版では年度末の転任の判定・打診を開かない（issue #2364）。中堅・強豪は名声が高いところから始まるので、判定を回すと1年目の3月に
    /// 実績ゼロのまま全国の転任候補が開きうる。製品版は従来どおり判定する。開始の名声が線（<c>FreeFameThreshold</c>）を超えるかは係数で
    /// 変わるので、ここでは線を必ず超える名声を入れて、止めているのが体験版の門であることを見る。
    /// </summary>
    public class DemoTransferGateTests
    {
        [TearDown]
        public void TearDown()
        {
            DemoGate.ForceInEditor = false;
            SaveGameIO.ResetForNewGame();
        }

        [TestCase(StartStrength.Strong)]
        [TestCase(StartStrength.Middle)]
        public void Demo_DoesNotOpenTheTransferOffer_AtTheEndOfTheFirstYear(StartStrength level)
        {
            DemoGate.ForceInEditor = true;
            SaveGameIO.StartNewSchool("舞鶴", NationService.DefaultPrefectureId, null, 42UL, level);
            Assert.AreEqual(1, GameClock.YearIndex);
            ManagerService.Manager.Fame = 95;

            ManagerService.ApplyYearlyGrowth(1);

            Assert.IsFalse(ManagerTransferService.Pending, "体験版で1年目の3月に転任の打診が開いた");
        }

        [Test]
        public void Product_StillOpensTheTransferOffer_ForAStartWithTheFreeAgentFame()
        {
            DemoGate.ForceInEditor = false;
            SaveGameIO.StartNewSchool("舞鶴", NationService.DefaultPrefectureId, null, 42UL, StartStrength.Strong);
            ManagerService.Manager.Fame = 95;

            ManagerService.ApplyYearlyGrowth(1);

            Assert.IsTrue(ManagerTransferService.Pending, "製品版の転任判定（フリー化資格）まで止めてしまった");
        }
    }
}
