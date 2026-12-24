using System.Reflection;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    public class OpponentRankCacheTests
    {
        [Test]
        public void ResetForNewGame_ClearsCachedRanks()
        {
            var cache = typeof(OpponentRank).GetField("Cache", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null)
                as System.Collections.IDictionary;
            cache[-999] = null;
            SaveGameIO.ResetForNewGame();
            Assert.AreEqual(0, cache.Count);
        }
    }
}
