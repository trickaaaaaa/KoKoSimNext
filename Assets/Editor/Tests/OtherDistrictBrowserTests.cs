using System.Linq;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// ブラウザ版の地区予選（issue #2426）。ほかの地区の試合を1球ずつ解くと50秒以上固まるので、
    /// 県大会の裏の試合と同じく集計モデルで決める（#1588 の決定）。
    /// </summary>
    public class OtherDistrictBrowserTests
    {
        private const int Hokkaido = 0;
        private const int Kanagawa = 13;

        [SetUp]
        public void NewGame()
        {
            BackgroundWork.ResetForTests();
            BackgroundWork.SimulateBrowser = true;
            SaveGameIO.ResetForNewGame();
            GameSeed.Reset(0x2426UL);
            NationService.Reset();
        }

        [TearDown]
        public void Cleanup()
        {
            BackgroundWork.SimulateBrowser = false;
            BackgroundWork.ResetForTests();
            SaveGameIO.ResetForNewGame();
        }

        // 北海道＝勝ち抜き戦・神奈川＝ブロックリーグ戦。
        [TestCase(Hokkaido, false)]
        [TestCase(Hokkaido, true)]
        [TestCase(Kanagawa, false)]
        public void Browser_OtherDistricts_HaveQualifiers_WithoutFullGames(int prefectureId, bool spring)
        {
            NationService.SetSchoolIdentity("検証", prefectureId, 0);
            var districts = spring
                ? DistrictPlanProvider.SpringDistrictsOf(prefectureId) : DistrictPlanProvider.AutumnDistrictsOf(prefectureId);

            DistrictEntry.StartOtherDistrictSim(spring);
            var results = OtherDistrictBackgroundSim.WaitForResults(DistrictEntry.OtherDistrictKey(GameClock.YearIndex, spring));

            Assert.Greater(districts, 1, "地区予選のある県で確かめる");
            Assert.AreEqual(districts - 1, results.Count, "自校以外の全地区が揃っていない");
            Assert.IsTrue(results.Values.All(r => r.Qualifiers.Count > 0), "進出校が居ない地区がある");
            Assert.IsTrue(results.Values.All(r => r.Games.Count == 0), "ブラウザ版で1球ずつ解いている");
        }

        [Test]
        public void Desktop_StillRunsFullGames()
        {
            BackgroundWork.SimulateBrowser = false;
            Assert.IsNotNull(DistrictEntry.NewResolver(NationService.Rosters, 1, spring: false));
        }
    }
}
