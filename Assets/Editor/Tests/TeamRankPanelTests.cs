using System.Linq;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Season;
using KokoSim.Unity.Home;
using KokoSim.Unity.Shell;
using KokoSim.Unity.Squad;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>ホームの「チームランク」を押すと広がるパネル（設計書06 §3.1a・2026-12-30 オーナー決定「A ホームに畳む」）。</summary>
    public class TeamRankPanelTests
    {
        private UiPanelForTest _panel;

        [SetUp]
        public void SetUp() => SaveGameIO.StartNewSchool("舞鶴", NationService.DefaultPrefectureId, null, 42UL);

        [TearDown]
        public void TearDown()
        {
            _panel?.Dispose();
            _panel = null;
            SaveGameIO.ResetForNewGame();
        }

        [Test]
        public void EveryFactorShowsItsThreeStrongestPlayers()
        {
            var v = new TeamStrengthState().BuildDetail();
            CollectionAssert.AreEqual(new[] { "打撃力", "投手力", "守備力", "機動力", "選手層", "精神力" }, v.Factors.Select(f => f.Label));
            foreach (var f in v.Factors.Where(f => f.Label != "選手層"))
            {
                Assert.AreEqual(3, f.Supporters.Count, f.Label);
                Assert.That(f.Supporters.Select(s => s.Value), Is.Ordered.Descending, f.Label);
            }
            var mental = RosterService.Active.Max(p => Tiers.DisplayPoints(p.Mental));
            Assert.AreEqual(mental, v.Factors[5].Supporters[0].Value);
            Assert.LessOrEqual(v.Factors[4].Supporters.Count, 1, "始めた日は10人＝控えはほとんど居ない");
        }

        [Test]
        public void TheCardAndThePanel_ShowTheSameOverall()
        {
            var card = new TeamStrengthState().BuildView();
            var panel = new TeamStrengthState().BuildDetail();
            Assert.AreEqual(card.OverallValue, panel.OverallValue);
            Assert.AreEqual(Tiers.DisplayPoints(TeamOverall.Of(RosterService.Active)), card.OverallValue);
        }

        [Test]
        public void NextOpponentCanBeOverlaid_OnlyDuringATournament()
        {
            Assert.AreEqual(2, TeamStrengthState.CompareTargets().Count);
            TournamentEntry.Enter(TournamentKind.Summer);
            var targets = TeamStrengthState.CompareTargets();
            Assert.AreEqual(3, targets.Count);
            var next = GameSession.Current.Runner.NextOpponent;
            StringAssert.Contains(next.Name, targets[0].Label);
            Assert.AreEqual(OpponentRank.ProfileOf(next).Overall, targets[0].Profile().Overall, 1e-9);
            Assert.Greater(targets[1].Profile().Overall, targets[0].Profile().Overall - 100);
        }

        [Test]
        public void KoshienSchoolsAreStrongerThanTheStartingTeam()
        {
            var koshien = TeamStrengthState.CompareTargets().Last();
            StringAssert.StartsWith(DisplayNames.Current.Koshien, koshien.Label);
            Assert.Greater(koshien.Profile().Overall, TeamOverall.Of(RosterService.Active) + 20);
        }

        [Test]
        public void OpenAndClose()
        {
            _panel = new UiPanelForTest("Assets/UI/Components/TeamRankPanel.uxml", 1552, 574);
            var panel = new TeamRankPanel(_panel.Content);
            panel.Refresh(Color.red);
            Assert.IsFalse(panel.IsOpen, "閉じている間は何もしない");
            panel.Open(Color.red);
            Assert.IsTrue(panel.IsOpen);
            _panel.Layout();
            Assert.AreEqual(6, _panel.Content.Query(className: "tr-row").ToList().Count);
            panel.Compare(1);
            Assert.IsTrue(_panel.Content.Q("tr-compare-1").ClassListContains("tr-seg__btn--on"));
            panel.Close();
            Assert.IsFalse(panel.IsOpen);
        }

        [Test]
        public void LongNamesFit()
        {
            foreach (var p in RosterService.Active) p.Name = "五十嵐　慎太郎";
            _panel = new UiPanelForTest("Assets/UI/Components/TeamRankPanel.uxml", 1552, 574);
            var panel = new TeamRankPanel(_panel.Content);
            panel.Open(Color.red);
            _panel.Content.style.marginRight = 0;
            _panel.Layout();
            _panel.Content.style.marginRight = 0;
            _panel.Layout();
            foreach (var l in _panel.Content.Query<Label>().ToList().Where(l => l.worldBound.width > 0))
                Assert.GreaterOrEqual(l.worldBound.width + 0.6f, UiPanelForTest.NeededWidth(l), l.text + " が欠ける");
            foreach (var r in _panel.Content.Query(className: "tr-who").ToList())
                Assert.GreaterOrEqual(r.worldBound.xMin, 690f, "選手が力の数字に重なる");
        }
    }
}
