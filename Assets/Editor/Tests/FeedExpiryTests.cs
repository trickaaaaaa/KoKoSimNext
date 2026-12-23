using System.Collections.Generic;
using KokoSim.Unity.Home;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>通知フィード: その週（日）を過ぎた行は欄から落とす（issue #2508）。</summary>
    public class FeedExpiryTests
    {
        [Test]
        public void CurrentOnly_DropsRowsFromEarlierEpochs()
        {
            var items = new List<FeedItem>
            {
                new FeedItem { Text = "今回", Epoch = 3 },
                new FeedItem { Text = "前回", Epoch = 2 },
                new FeedItem { Text = "ずっと前", Epoch = 0 },
            };
            var kept = HomeState.CurrentOnly(items, 3);
            Assert.AreEqual(1, kept.Count);
            Assert.AreEqual("今回", kept[0].Text);
            Assert.AreEqual(0, HomeState.CurrentOnly(items, 4).Count, "次に進めたら全部落ちる");
        }
    }
}
