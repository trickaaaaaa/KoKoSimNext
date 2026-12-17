using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 体験版では年度末の転任の判定・打診を開かない（issue #2364）。中堅・強豪の開始名声はフリー化資格
    /// （<c>FreeFameThreshold</c>・最低在任年数の対象外）を超えているので、判定を回すと1年目の3月に実績ゼロのまま
    /// 全国の転任候補が開く。製品版は従来どおり判定する。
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

            ManagerService.ApplyYearlyGrowth(1);

            Assert.IsFalse(ManagerTransferService.Pending, "体験版で1年目の3月に転任の打診が開いた");
        }

        [Test]
        public void Product_StillOpensTheTransferOffer_ForAStartWithTheFreeAgentFame()
        {
            DemoGate.ForceInEditor = false;
            SaveGameIO.StartNewSchool("舞鶴", NationService.DefaultPrefectureId, null, 42UL, StartStrength.Strong);

            ManagerService.ApplyYearlyGrowth(1);

            Assert.IsTrue(ManagerTransferService.Pending, "製品版の転任判定（フリー化資格）まで止めてしまった");
        }
    }
}
