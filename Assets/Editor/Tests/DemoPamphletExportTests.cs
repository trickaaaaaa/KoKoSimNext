using KokoSim.Unity.Tournament;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 大会展望の「HTMLで開く」は体験版では出さない（issue #2299）。書き出したパンフレットを file:// で開く作りで、
    /// ブラウザ版では押しても何も起きないため。製品版は今までどおり出す。
    /// </summary>
    public class DemoPamphletExportTests
    {
        [Test]
        public void Demo_HidesThePamphletExport()
            => Assert.IsFalse(TournamentPreviewController.ShowsPamphletExport(demo: true));

        [Test]
        public void FullGame_KeepsThePamphletExport()
            => Assert.IsTrue(TournamentPreviewController.ShowsPamphletExport(demo: false));
    }
}
