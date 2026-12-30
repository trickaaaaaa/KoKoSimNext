using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Career;
using KokoSim.Engine.Nation;
using KokoSim.Unity.Home;
using KokoSim.Unity.Shell;
using NUnit.Framework;
using UnityEditor;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>監督オファーの画面（設計書04 §1.3・2026-12-30 オーナー決定「A 今の学校と並べる」）。</summary>
    public class TransferOfferPageTests
    {
        private const string Uxml = "Assets/UI/Components/TransferOffer.uxml";
        private readonly List<int?> _decided = new List<int?>();
        private VisualElement _root;
        private UiPanelForTest _panel;

        [SetUp]
        public void SetUp()
        {
            SaveGameIO.StartNewSchool("舞鶴", NationService.DefaultPrefectureId, null, 42UL);
            _decided.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            _panel?.Dispose();
            _panel = null;
            SaveGameIO.ResetForNewGame();
        }

        private static List<School> Offer(int count, TransferEventKind kind = TransferEventKind.FreeAgentOffer)
        {
            var schools = NationService.Nation.Schools.OrderByDescending(s => s.Strength).Take(count).ToList();
            ManagerTransferService.Open(new TransferResult(kind,
                schools.Select(s => new TransferCandidate(s.Id, s.Name, s.PrefectureId, s.DistrictId, s.Strength, s.Fame)).ToList(),
                CanStay: kind != TransferEventKind.ForcedTransfer));
            return schools;
        }

        private TransferOfferPage Open()
        {
            _root = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(Uxml).Instantiate();
            var page = new TransferOfferPage(_root, _decided.Add);
            Assert.IsTrue(page.Open(ManagerTransferService.BuildView()));
            return page;
        }

        private static void Press(Button b)
        {
            var m = typeof(Clickable).GetMethod("Invoke", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            m.Invoke(b.clickable, new object[] { null });
        }

        [Test]
        public void UpToThreeOffers_StandNextToTheCurrentSchool()
        {
            var schools = Offer(3);
            Open();
            Assert.AreEqual(4, _root.Query(className: "xo-column").ToList().Count);
            Assert.IsNull(_root.Q(className: "xo-list"));
            Press(_root.Q<Button>("xo-go-" + schools[1].Id));
            Press(_root.Q<Button>("xo-stay"));
            CollectionAssert.AreEqual(new int?[] { schools[1].Id, null }, _decided);
        }

        [Test]
        public void ManyOffers_ShowAList_AndOnlyThePickedSchool()
        {
            var schools = Offer(10);
            var page = Open();
            Assert.AreEqual(11, _root.Query(className: "xo-row").ToList().Count, "見出し＋10校");
            Assert.IsNotNull(_root.Q<Button>("xo-go-" + schools[0].Id));
            page.Pick(7);
            Assert.IsNull(_root.Q<Button>("xo-go-" + schools[0].Id));
            Press(_root.Q<Button>("xo-go-" + schools[7].Id));
            CollectionAssert.AreEqual(new int?[] { schools[7].Id }, _decided);
        }

        [Test]
        public void ForcedTransfer_CannotStay()
        {
            Offer(1, TransferEventKind.ForcedTransfer);
            Open();
            Assert.IsNull(_root.Q<Button>("xo-stay"));
            Assert.AreEqual(1, _root.Query<Button>().ToList().Count);
        }

        /// <summary>見せた部員の数と総合は、転任して引き継ぐ部員そのもの。</summary>
        [Test]
        public void ShownNumbers_AreTheOnesYouInherit()
        {
            Offer(3);
            var row = ManagerTransferService.BuildView().Offers[1];
            Assert.IsTrue(ManagerTransferService.Confirm(row.SchoolId));
            Assert.AreEqual(row.Players, RosterService.Active.Count);
            Assert.AreEqual(row.Profile.Overall, TeamOverall.Of(RosterService.Active), 1e-6, "上の帯のチーム総合と同じ");
        }

        [Test]
        public void KoshienTexts()
        {
            Assert.AreEqual("なし", ManagerTransferService.KoshienText(0, 0));
            Assert.AreEqual("春2回", ManagerTransferService.KoshienText(2, 0));
            Assert.AreEqual("春2回・夏1回", ManagerTransferService.KoshienText(2, 1));
            Assert.AreEqual("なし", ManagerTransferService.LastKoshienText(null, null));
            Assert.AreEqual("2027年の夏", ManagerTransferService.LastKoshienText(null, 2027));
            Assert.AreEqual("2028年の春", ManagerTransferService.LastKoshienText(2028, 2027));
            Assert.AreEqual("2028年の夏", ManagerTransferService.LastKoshienText(2028, 2028));
        }

        [TestCase(3)]
        [TestCase(10)]
        public void LongTextsFit(int count)
        {
            Offer(count);
            var view = ManagerTransferService.BuildView();
            foreach (var o in view.Offers)
            {
                o.SchoolName = "東海大付属相模原高校";
                o.PrefectureName = "神奈川県";
                o.Koshien = "春12回・夏14回";
                o.LastKoshien = "2028年の夏";
            }
            _panel = new UiPanelForTest(Uxml, 1600, 900);
            var page = new TransferOfferPage(_panel.Content, null);
            _panel.Content.style.display = DisplayStyle.Flex;
            Assert.IsTrue(page.Open(view));
            _panel.Layout();
            foreach (var l in _panel.Content.Query<Label>().ToList())
                Assert.GreaterOrEqual(l.worldBound.width + 0.6f, UiPanelForTest.NeededWidth(l), l.text + " が欠ける");
            foreach (var e in _panel.Content.Query(className: "xo-column").ToList().Concat(_panel.Content.Query(className: "xo-row").ToList()))
                Assert.IsTrue(e.worldBound.yMax <= 890f && e.worldBound.xMax <= 1590f, e.name + " が画面の外 " + e.worldBound);
        }
    }
}
