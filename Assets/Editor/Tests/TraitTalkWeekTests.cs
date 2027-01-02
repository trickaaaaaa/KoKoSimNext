using System.Linq;
using System.Reflection;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Season;
using KokoSim.Unity.Home;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>成績から見える特徴の会話（issue #3672）が、週送りから会話と通知欄へ届くか。選び方そのものは engine の TraitTalkTests が見る。</summary>
    public class TraitTalkWeekTests
    {
        [SetUp]
        public void NewGame()
        {
            SaveGameIO.ResetForNewGame(); EventService.Clear(); HomeState.Reset();
            var own = RosterTeamBuilder.Build(RosterService.Active.ToList(), "自校");
            for (var i = 0; i < 40; i++)
            {
                var r = GameEngine.Play(own, StrengthTeamFactory.Create(35, "相手", new Xoshiro256Random(700UL + (ulong)i)), new GameContext { CapturePitches = true }, new Xoshiro256Random(40UL + (ulong)i));
                GameSession.Current.Analytics.Add(GameEventFactory.From(r, new GameEventHeader { Year = GameClock.YearIndex, Week = GameClock.Week, Sequence = i, OpponentId = 1, OpponentTier = Tier.E, ManagerIsAway = true }));
            }
        }

        [TearDown]
        public void Cleanup() { EventService.Clear(); HomeState.Reset(); SaveGameIO.ResetForNewGame(); }

        private static void RunWeek() => typeof(HomeState).GetMethod("RunTraitTalkWeek", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(HomeState.Current, null);

        [Test]
        public void Week_ShowsOneConversation_AndLeavesALineWithTheName()
        {
            EventService.BeginWeek(); RunWeek();
            var said = GameSession.Current.TraitTalks; Assert.AreEqual(1, said.Count, "特徴の会話が出ていない");
            var e = EventService.Peek(); Assert.AreEqual(TraitTalkModel.EventId(said[0].Topic), e.Id);
            var name = RosterService.Active.First(p => p.Id == said[0].PlayerId).Name;
            Assert.IsFalse(e.Lines.Any(l => l.Say.Contains("{")), "差し込み語が残っている");
            var feed = HomeState.Current.BuildView().Feed.Single(f => f.PlayerId == said[0].PlayerId); StringAssert.Contains(name, feed.Text); Assert.IsTrue(FeedLinks.CanOpen(feed));

            EventService.Clear(); EventService.BeginWeek(); RunWeek();
            Assert.AreEqual(1, GameSession.Current.TraitTalks.Count, "次の週にも続けて話している");
        }

        [Test]
        public void Week_WithAnotherConversation_StaysQuiet()
        {
            EventService.BeginWeek(); EventService.Push("injury_occurred", RosterService.Active.First().Name, null, 1); RunWeek();
            Assert.AreEqual(0, GameSession.Current.TraitTalks.Count);
        }
    }
}
