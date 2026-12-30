using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;
using KokoSim.Unity.Home;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>大会の順位の名声が、大会が終わったその場で1回だけ入り、試合後の会話の最後の行に出る（issue #3524）。</summary>
    public class PlacingFameTests
    {
        [SetUp]
        public void NewGame() { SaveGameIO.ResetForNewGame(); EventService.Clear(); }

        [TearDown]
        public void Cleanup() { EventService.Clear(); SaveGameIO.ResetForNewGame(); }

        private static List<BracketMatch> Best8()
        {
            var me = NationService.ManagerSchoolId;
            return new List<BracketMatch>
            {
                new BracketMatch("4回戦", 4, "自校", "相手", me, 1, 3, 1, true),
                new BracketMatch("準々決勝", 3, "相手", "自校", 2, me, 3, 1, true),
            };
        }

        [Test]
        public void Best8_RaisesFame_AndStopsAtTheTop()
        {
            ManagerService.Manager.Fame = 40;
            Assert.AreEqual("ベスト8、名声 ＋2！", ManagerService.ApplyPlacingFame(TournamentKind.Summer, Best8()));
            Assert.AreEqual(42, ManagerService.Manager.Fame, 1e-9);
            ManagerService.Manager.Fame = 100;
            Assert.IsNull(ManagerService.ApplyPlacingFame(TournamentKind.Summer, Best8()), "上がっていないのに上がったと出る");
            Assert.AreEqual(100, ManagerService.Manager.Fame, 1e-9);
        }

        /// <summary>夏の県大会を本物の経路で最後まで戦う。途中の試合では動かず、終わった試合で1回だけ動き、結果を閉じても二重に入らない。</summary>
        [Test]
        public void WholeTournament_RaisesFameOnce_AndTheTalkSaysSo()
        {
            foreach (var p in RosterService.Roster)
                foreach (var k in AbilityKinds.All) { p.SetCap(k, 99); p.SetLevel(k, 85); }
            TournamentEntry.Enter(TournamentKind.Summer);
            var s = GameSession.Current;
            Assume.That(s.InTournament, "前提: 大会に入っている");
            var title = HomeState.TitleWithoutYear(s.Title);
            ManagerService.Manager.Fame = 40;
            while (s.InTournament)
            {
                EventService.Clear();
                Assert.AreEqual(40, ManagerService.Manager.Fame, 1e-9, "大会の途中で動いた");
                HomeState.Current.PlayMatch();
            }
            var line = s.PendingTournamentWrapUp.PlacingFameLine;
            Assume.That(line, Is.Not.Null, "前提: この種で上位に入る");
            var gained = ManagerService.Manager.Fame - 40;
            Assert.Greater(gained, 0.5);
            StringAssert.EndsWith("名声 ＋" + gained.ToString("0") + "！", line);
            Assert.IsTrue(EventService.Pending.Any(e => e.Effect != null && e.Effect.Sentence == title + line), "会話の最後の行に出ていない");
            HomeState.Current.DismissResult();
            Assert.AreEqual(40 + gained, ManagerService.Manager.Fame, 1e-9, "結果を閉じたら二重に入った");
        }
    }
}
