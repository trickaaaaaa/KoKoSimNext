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

        [Test]
        public void Kanagawa_TwoOrHostPlusOne_ToKantoTournament()
        {
            var r = TournamentPreviewState.AutumnPrefectureStageFor(13, Year);
            var fmt = RegionalFormatProvider.ForRegion(KokoSim.Engine.Nation.PrefectureNames.RegionOf(13));
            Assert.AreEqual(System.Math.Max(1, fmt.BerthsFor(KokoSim.Engine.Nation.PrefectureNames.JisOrder[13], Year)), r.Berths);
            Assert.GreaterOrEqual(r.Berths, 2);
            Assert.AreEqual("秋季関東大会", r.Next);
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
