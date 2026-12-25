using KokoSim.Engine.Season;
using KokoSim.Engine.Players;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>伸び悩みの通知文に分野が入り、空の差し込み（空白2つ）が出ない（issue #2932）。</summary>
    public class GrowthEventTextTests
    {
        [TestCase(GrowthDomain.Batting, "打撃")]
        [TestCase(GrowthDomain.Pitching, "投球")]
        [TestCase(GrowthDomain.Defense, "守備")]
        public void Plateau_Feed_And_Effect_NameTheDomain(GrowthDomain d, string word)
        {
            var p = new DevelopingPlayer { Name = "田中" };
            var n = new GrowthNotice(p, GrowthEventType.Plateau, null) { Domain = d };
            var c = new GrowthEventCoefficients();
            var feed = GrowthEventText.Feed(n, c);
            Assert.That(feed, Does.Contain(word));
            Assert.That(feed, Does.Not.Contain("  "));
            Assert.That(GrowthEventText.Effect(n, c).Sentence, Does.Contain(word));
        }

        [Test]
        public void EveryEventType_Feed_HasNoEmptySlot_EvenWithoutAbilityOrDomain()
        {
            var p = new DevelopingPlayer { Name = "田中" };
            var c = new GrowthEventCoefficients();
            foreach (GrowthEventType t in System.Enum.GetValues(typeof(GrowthEventType)))
            {
                var n = new GrowthNotice(p, t, null);
                Assert.That(GrowthEventText.Feed(n, c), Does.Not.Contain("  "), t.ToString());
            }
        }
    }
}
