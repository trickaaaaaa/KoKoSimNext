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

        [Test]
        public void YipsOvercome_Effect_UsesActualRaisedAmount_AndHidesNumberAtZero()
        {
            var p = new DevelopingPlayer { Name = "田中" };
            var c = new GrowthEventCoefficients();
            var two = new GrowthNotice(p, GrowthEventType.YipsOvercome, AbilityKind.Control)
            { Gains = new[] { new AbilityGain(AbilityKind.Control, 2) } };
            var s2 = GrowthEventText.Effect(two, c).Sentence;
            Assert.That(s2, Does.Contain("＋2"));
            Assert.That(s2, Does.Not.Contain("＋" + c.YipsAbilityDrop));
            var zero = new GrowthNotice(p, GrowthEventType.YipsOvercome, AbilityKind.Control);
            var s0 = GrowthEventText.Effect(zero, c).Sentence;
            Assert.That(s0, Does.Not.Contain("＋"));
            Assert.That(s0, Does.Contain("克服"));
        }

        [Test]
        public void Yips_Onset_UsesActualDrop()
        {
            var p = new DevelopingPlayer { Name = "田中", YipsDrop = 2 };
            var c = new GrowthEventCoefficients();
            var n = new GrowthNotice(p, GrowthEventType.Yips, AbilityKind.Control);
            Assert.That(GrowthEventText.Effect(n, c).Sentence, Does.Contain("−2"));
            Assert.That(GrowthEventText.Feed(n, c), Does.Contain("−2"));
        }
    }
}
