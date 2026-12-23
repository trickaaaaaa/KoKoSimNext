using System.Linq;
using KokoSim.Unity.Home;
using KokoSim.Unity.Players;
using KokoSim.Unity.Shell;
using KokoSim.Engine.Saves;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>引退した3年がロスターに残っていても、フィードの PlayerId から開いた詳細の選手が一致する（issue #2579）。</summary>
    public class FeedLinksRetiredIndexTests
    {
        [SetUp]
        public void NewGame() => SaveGameIO.ResetForNewGame();

        [Test]
        public void Open_WithRetiredSeniors_SelectsSamePlayer()
        {
            var all = RosterService.Roster;
            // 先頭側の数人を引退させる（添字がずれる状況を作る）
            foreach (var p in all.Take(10)) p.IsRetired = true;
            var target = RosterService.Active.Last();
            var item = new FeedItem { Screen = FeedLinks.Players, PlayerId = target.Id };

            Assert.IsTrue(FeedLinks.CanOpen(item));
            FeedLinks.Open(item);

            Assert.AreEqual(target.Id, RosterService.Active[PlayerSelection.Index].Id);
        }
    }
}
