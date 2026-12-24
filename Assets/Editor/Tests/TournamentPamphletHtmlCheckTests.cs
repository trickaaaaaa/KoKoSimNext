using KokoSim.Unity.Tournament;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>大会パンフレット HTML の検査（約40項目）を毎回走らせる（issue #2563）。out/ には書かない。</summary>
    public class TournamentPamphletHtmlCheckTests
    {
        [Test]
        public void AllChecksPass()
        {
            var result = TournamentPamphletHtmlCheck.Run(false);
            Assert.IsTrue(result.StartsWith("ALL PASS"), result);
        }
    }
}
