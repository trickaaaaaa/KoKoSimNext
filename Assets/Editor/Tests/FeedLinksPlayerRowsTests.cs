using KokoSim.Engine.Season;
using KokoSim.Unity.Home;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>「大舞台で化けた」「練習試合で掴んだ」「約束の決着」の行も、押すと選手詳細へ飛べる（issue #3067）。</summary>
    public class FeedLinksPlayerRowsTests
    {
        [SetUp]
        public void NewGame() => SaveGameIO.ResetForNewGame();

        [Test]
        public void GrowthRow_CanOpenPlayerDetail()
        {
            var p = RosterService.Active[0];
            var n = new GrowthNotice(p, GrowthEventType.Breakthrough, null);
            var item = HomeState.GrowthFeedItem(n, new GrowthEventCoefficients());
            Assert.AreEqual(FeedLinks.Players, item.Screen);
            Assert.AreEqual(p.Id, item.PlayerId);
            Assert.IsTrue(FeedLinks.CanOpen(item));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void PromiseRow_CanOpenPlayerDetail(bool kept)
        {
            var p = RosterService.Active[0];
            var item = HomeState.PromiseFeedItem(new ScoutPromiseOutcome(p, ScoutPromiseKind.Regular, kept), "今週");
            Assert.AreEqual(FeedLinks.Players, item.Screen);
            Assert.IsTrue(FeedLinks.CanOpen(item));
        }

        [Test]
        public void GrowthRow_ForRetiredPlayer_CannotOpen()
        {
            var p = RosterService.Active[0];
            var item = HomeState.GrowthFeedItem(new GrowthNotice(p, GrowthEventType.Breakthrough, null), new GrowthEventCoefficients());
            p.IsRetired = true;
            Assert.IsFalse(FeedLinks.CanOpen(item));
        }
    }
}
