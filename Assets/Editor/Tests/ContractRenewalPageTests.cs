using System.Linq;
using KokoSim.Engine.Career;
using KokoSim.Engine.Season;
using KokoSim.Unity.Home;
using KokoSim.Unity.Shell;
using NUnit.Framework;
using UnityEditor;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>年契約の更新の画面（設計書04 §1.4a・2026-12-30 オーナー決定「A 1枚で全部決める」）。</summary>
    public class ContractRenewalPageTests
    {
        private const string Uxml = "Assets/UI/Components/ContractRenewal.uxml";
        private int _closed;
        private VisualElement _root;
        private UiPanelForTest _panel;

        [SetUp]
        public void SetUp()
        {
            SaveGameIO.StartNewSchool("舞鶴", NationService.DefaultPrefectureId, null, 42UL);
            _closed = 0;
        }

        [TearDown]
        public void TearDown()
        {
            _panel?.Dispose();
            _panel = null;
            SaveGameIO.ResetForNewGame();
        }

        private static ContractSet Sign(params string[] ids)
        {
            var set = ManagerService.Contracts;
            foreach (var d in ManagerService.ContractList.Contracts) set.SetLevel(d.Id, 0);
            foreach (var id in ids) set.SetLevel(id, id == ScoutPitch.ContractId ? 2 : 1);
            return set;
        }

        private ContractRenewalPage Open()
        {
            Assert.IsTrue(ContractRenewalService.Begin());
            _root = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(Uxml).Instantiate();
            var page = new ContractRenewalPage(_root, () => _closed++);
            Assert.IsTrue(page.OpenIfPending());
            return page;
        }

        private static void Press(Button b)
        {
            var m = typeof(Clickable).GetMethod("Invoke", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            m.Invoke(b.clickable, new object[] { null });
        }

        private int OptionsOf(string id) => _root.Q("cr-card-" + id).Query<Button>().ToList().Count;

        [Test]
        public void EveryContractIsOnThePage_ButOnlyTheActiveOnesCanBeChosen()
        {
            Sign(ScoutPitch.ContractId, "coach_batting");
            Open();
            Assert.AreEqual(ManagerService.ContractList.Contracts.Count, _root.Query(className: "cr-card").ToList().Count);
            Assert.AreEqual(2, OptionsOf("coach_batting"), "続ける・やめる");
            Assert.AreEqual(0, OptionsOf("coach_pitching"), "契約していないものは、ここでは契約できない");
            Assert.AreEqual(0, OptionsOf(ScoutPitch.ContractId), "スカウト網は夏に決める");
        }

        [Test]
        public void Dropping_MovesNextYear_ButNotThisYearEnd()
        {
            Sign(ScoutPitch.ContractId, "coach_batting", "expedition");
            var page = Open();
            var before = ContractRenewalService.BuildView();
            Assert.AreEqual(250 + 160 + 60, before.NextYearTotal, 1e-9);
            page.Select("coach_batting", 0);
            var after = ContractRenewalService.BuildView();
            Assert.AreEqual(250 + 60, after.NextYearTotal, 1e-9);
            Assert.AreEqual(before.NextYearNet + 160, after.NextYearNet, 1e-9);
            Assert.AreEqual(before.YearEndFunds, after.YearEndFunds, 1e-9, "今年の年額はもう引かれる（#1298）");
            Assert.AreEqual("310", _root.Q<Label>("cr-total").text);
            Assert.AreEqual(1, ManagerService.Contracts.LevelOf("coach_batting"), "決めるまで契約は動かない");
        }

        [Test]
        public void Confirm_WritesTheChoice_AndClosesOnce()
        {
            var set = Sign("coach_batting", "expedition");
            var page = Open();
            page.Select("coach_batting", 0);
            Press(_root.Q<Button>("cr-ok"));
            Press(_root.Q<Button>("cr-ok"));
            Assert.AreEqual(1, _closed);
            Assert.IsFalse(ContractRenewalService.Pending);
            Assert.AreEqual(0, set.ScheduledLevelOf("coach_batting"), "年度末にやめる予約");
            Assert.IsNull(set.ScheduledLevelOf("expedition"), "触らなければ続く");
        }

        [Test]
        public void RaisedInTheRenewalWeek_OnlyWhenSomethingIsSigned()
        {
            var week = ContractRenewal.RenewalWeek(new SeasonCalendar());
            GameClock.Restore(new KokoSim.Engine.Saves.SaveState { Week = week, YearIndex = 2 });
            Sign(ScoutPitch.ContractId);
            ContractRenewalService.RaiseForWeek();
            Assert.IsFalse(ContractRenewalService.Pending, "スカウト網だけなら聞かない");
            Sign("expedition");
            ContractRenewalService.RaiseForWeek();
            Assert.IsTrue(ContractRenewalService.Pending);
            GameClock.Restore(new KokoSim.Engine.Saves.SaveState { Week = week - 1, YearIndex = 2 });
            ContractRenewalService.Clear();
            ContractRenewalService.RaiseForWeek();
            Assert.IsFalse(ContractRenewalService.Pending, "ほかの週は聞かない");
        }

        [Test]
        public void EverythingFitsOnOneScreen()
        {
            Sign(ManagerService.ContractList.Contracts.Select(d => d.Id).ToArray());
            Assert.IsTrue(ContractRenewalService.Begin());
            _panel = new UiPanelForTest(Uxml, 1600, 900);
            var page = new ContractRenewalPage(_panel.Content, null);
            Assert.IsTrue(page.OpenIfPending());
            _panel.Layout();
            foreach (var c in _panel.Content.Query(className: "cr-card").ToList())
                Assert.LessOrEqual(c.worldBound.yMax, 890f, c.name + " が画面の外");
            foreach (var l in _panel.Content.Query<Label>().ToList().Where(l => !l.ClassListContains("cr-card__effect")))
                Assert.GreaterOrEqual(l.worldBound.width + 0.6f, UiPanelForTest.NeededWidth(l), l.text + " が欠ける");
            var ok = _panel.Content.Q<Button>("cr-ok").worldBound;
            Assert.IsTrue(ok.yMax <= 890f && ok.xMax <= 1580f, "決定のボタンが画面の外 " + ok);
        }
    }
}
