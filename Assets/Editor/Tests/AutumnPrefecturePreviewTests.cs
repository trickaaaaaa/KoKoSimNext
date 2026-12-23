using System.Linq;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;
using KokoSim.Unity.Tournament;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>秋季県大会の大会展望の出場枠と次の大会名が県ごとに引かれる（issue #2507）。</summary>
    public class AutumnPrefecturePreviewTests
    {
        private const int Year = 2027;

        [Test]
        public void Miyagi_ThreeBerths_ToTohokuTournament()
        {
            var r = TournamentPreviewState.AutumnPrefectureStageFor(3, Year);
            Assert.AreEqual(3, r.Berths);
            Assert.AreEqual("秋季東北大会", r.Next);
        }

        /// <summary>関東は各県2校＋開催県だけ1校増える。開催の年と、そうでない年の両方を固定値で見る。</summary>
        [Test]
        public void Kanagawa_TwoBerths_AndThreeWhenHosting()
        {
            const int kanagawa = 13;
            var fmt = RegionalFormatProvider.ForRegion(KokoSim.Engine.Nation.PrefectureNames.RegionOf(kanagawa));
            var id = KokoSim.Engine.Nation.PrefectureNames.JisOrder[kanagawa];
            var hosting = Enumerable.Range(2026, 20).First(y => fmt.HostFor(y) == id);
            var other = Enumerable.Range(2026, 20).First(y => fmt.HostFor(y) != id);

            Assert.AreEqual(2, TournamentPreviewState.AutumnPrefectureStageFor(kanagawa, other).Berths);
            Assert.AreEqual(3, TournamentPreviewState.AutumnPrefectureStageFor(kanagawa, hosting).Berths);
            Assert.AreEqual("秋季関東大会", TournamentPreviewState.AutumnPrefectureStageFor(kanagawa, other).Next);
        }

        /// <summary>滋賀・京都・奈良・和歌山は直接の2校だけを書く（3位の出場校決定戦には触れない・オーナー決定）。</summary>
        [TestCase(24)]
        [TestCase(25)]
        [TestCase(28)]
        [TestCase(29)]
        public void KinkiPlayoffPrefectures_ShowOnlyTheTwoDirectBerths(int prefId)
        {
            var r = TournamentPreviewState.AutumnPrefectureStageFor(prefId, Year);
            Assert.AreEqual(2, r.Berths);
            Assert.AreEqual("秋季近畿大会", r.Next);
        }

        [TestCase(12)]
        [TestCase(0)]
        public void TokyoAndHokkaido_OneBerth_ToJingu(int prefId)
        {
            var r = TournamentPreviewState.AutumnPrefectureStageFor(prefId, Year);
            Assert.AreEqual(1, r.Berths);
            Assert.AreEqual(DisplayNames.Current.Jingu, r.Next);
        }
    }
}
