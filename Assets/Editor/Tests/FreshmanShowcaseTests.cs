using System.Linq;
using KokoSim.Engine.Saves;
using KokoSim.Unity.Home;
using KokoSim.Unity.Players;
using KokoSim.Unity.Shell;
using NUnit.Framework;
using UnityEditor;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>新入部員のお披露目（2026-12-30 オーナー決定）: 入学式の会話 → 監督のひとこと → 演出 の順と、全員を見るまで閉じないこと。</summary>
    public class FreshmanShowcaseTests
    {
        private int _closed;

        [SetUp]
        public void SetUp()
        {
            SaveGameIO.ResetForNewGame();
            EventService.Clear();
            _closed = 0;
        }

        [TearDown]
        public void TearDown() => EventService.Clear();

        private FreshmanShowcaseView NewView()
        {
            var tree = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/Components/FreshmanShowcase.uxml");
            Assert.IsNotNull(tree, "FreshmanShowcase.uxml が読めない");
            return new FreshmanShowcaseView(tree.Instantiate(), () => _closed++);
        }

        private static void Run(FreshmanShowcaseView v, float seconds)
        {
            for (var t = 0f; t < seconds; t += 1f / 60f) v.Tick(1f / 60f);
        }

        // ===== 順番 =====

        [Test]
        public void EntranceWeek_QueuesShowcaseRightAfterTheCeremony()
        {
            GameClock.Restore(new SaveState { YearIndex = 2, Week = 0 });
            EventService.RunFixedWeek(skipSummerCamp: false);
            var ids = EventService.Pending.Select(e => e.Id).ToList();
            var at = ids.IndexOf(EventService.EntranceCeremonyEventId);
            Assert.GreaterOrEqual(at, 0, "前提: 入学式の会話が積まれている");
            Assert.AreEqual(EventService.FreshmanShowcaseEventId, ids[at + 1], "入学式のすぐ次がお披露目ではない");
            var line = EventService.Pending[at + 1].Lines.Single();
            Assert.AreEqual(KokoSim.Engine.Season.Events.EventRoles.Manager, line.Who, "お披露目の前は監督のひとこと");
        }

        /// <summary>本物の週送りで4月を迎える＝去年の1年生でなく、入ってきたばかりの部員が並ぶ。</summary>
        [Test]
        public void RealApril_ShowsOnlyTheNewcomers()
        {
            GameClock.Restore(new SaveState { YearIndex = 1, Week = 45 });
            var before = RosterService.Active.Select(p => p.Id).ToList();
            for (var i = 0; i < 10 && GameClock.Week != 0; i++) { EventService.Clear(); HomeState.Current.AdvanceWeek(); }
            Assert.AreEqual(0, GameClock.Week, "前提: 4月1週に着いた");
            var ids = EventService.Pending.Select(e => e.Id).ToList();
            CollectionAssert.Contains(ids, EventService.FreshmanShowcaseEventId);
            Assert.AreEqual(ids.IndexOf(EventService.EntranceCeremonyEventId) + 1, ids.IndexOf(EventService.FreshmanShowcaseEventId));
            var shown = FreshmanShowcasePlan.Freshmen().Select(r => RosterService.Active[r.Index]).ToList();
            Assert.IsNotEmpty(shown);
            Assert.IsTrue(shown.All(p => p.Grade == 1 && !before.Contains(p.Id)), "去年から居る部員が混じっている");
        }

        [Test]
        public void OtherWeeks_QueueNoShowcase()
        {
            for (var week = 1; week < 50; week++)
            {
                GameClock.Restore(new SaveState { YearIndex = 2, Week = week });
                EventService.RunFixedWeek(skipSummerCamp: false);
            }
            Assert.IsFalse(EventService.HasPendingWhere(EventService.IsFreshmanShowcase));
        }

        /// <summary>「はじめから」の日は今まで通り（出迎え → 進め方の説明）。お披露目は翌年の4月から。</summary>
        [Test]
        public void NewSchool_HasNoShowcase()
        {
            TutorialService.OnNewSchoolStarted();
            CollectionAssert.AreEqual(new[] { "arrival_new_school", "tutorial_basics" },
                EventService.Pending.Select(e => e.Id).ToArray());
        }

        [Test]
        public void Novel_AfterTheManagersLine_HandsOverAndKeepsTheQueue()
        {
            EventService.PushFreshmanShowcase();
            var root = new VisualElement();
            root.Add(new Label { name = "ev-say" });
            var novel = new EventNovelView(root, () => _closed++);
            Assert.IsTrue(novel.OpenNext());
            Assert.IsFalse(EventService.ShowcaseWaiting, "読み終える前に演出を待っている");
            novel.Advance();
            Assert.AreEqual(1, _closed);
            Assert.IsTrue(EventService.ShowcaseWaiting);
            Assert.IsTrue(EventService.HasPending, "見終わる前にキューから外れた（途中でセーブできてしまう）");
            Assert.IsFalse(novel.OpenNext(), "読み終えたひとことがもう一度開いた");
        }

        // ===== 演出 =====

        [Test]
        public void Open_ShowsEveryFreshman_AndNobodyElse()
        {
            var view = NewView();
            Assert.IsTrue(view.Open());
            Assert.AreEqual(RosterService.Active.Count(p => p.Grade == 1), view.CountForTest);
        }

        [Test]
        public void Close_NeedsEveryoneSeen()
        {
            var view = NewView();
            view.Open();
            view.SkipDrop();
            for (var j = 0; j < view.CountForTest; j++)
            {
                Assert.IsFalse(view.CanCloseForTest);
                view.CloseForTest();
                Assert.AreEqual(0, _closed, "全員を見る前に閉じた");
                view.Show(j);
                Run(view, FreshmanShowcasePlan.SheetAt + 0.1f);
                Assert.AreEqual(j + 1, view.SeenForTest);
            }
            view.CloseForTest();
            Assert.AreEqual(1, _closed);
            Assert.IsFalse(view.IsOpen);
        }

        /// <summary>リールの途中で次の部員へ移っても、見た人数が抜けたり二重に数えたりしない。</summary>
        [Test]
        public void SwitchingMidReel_CountsEachOnce()
        {
            var view = NewView();
            view.Open();
            view.SkipDrop();
            for (var j = 0; j < view.CountForTest; j++) { view.Show(j); Run(view, 0.2f); }
            Assert.AreEqual(view.CountForTest - 1, view.SeenForTest);
            view.Show(0);   // 見た部員へ戻る＝リールは回らない
            Assert.AreEqual("Main", view.PhaseForTest);
            Assert.AreEqual(view.CountForTest, view.SeenForTest);
        }

        /// <summary>通り過ぎただけの部員は開かない。止まったら開く。降っている間に触れた分は持ち越さない。</summary>
        [Test]
        public void Pointer_OpensOnlyWhereItRests()
        {
            var view = NewView();
            view.Open();
            view.Point(1);
            view.SkipDrop();
            Run(view, 1f);
            Assert.AreEqual("Main", view.PhaseForTest, "降っている間に触れた部員が勝手に開いた");

            for (var j = 0; j < view.CountForTest; j++) { view.Point(j); Run(view, 0.05f); }
            Assert.AreEqual("Main", view.PhaseForTest, "通り過ぎただけで開いた");
            Run(view, FreshmanShowcasePlan.DwellSec);
            Assert.AreEqual("Main/Roll", view.PhaseForTest, "止まっても開かない");
        }

        // ===== 時間割 =====

        [TestCase(1)]
        [TestCase(8)]
        [TestCase(13)]
        public void Plates_LandFromTheBottomUp_AndTheLastOneWaits(int count)
        {
            for (var i = 1; i < count; i++)
                Assert.Greater(FreshmanShowcasePlan.LandTime(i, count), FreshmanShowcasePlan.LandTime(i - 1, count));
            if (count > 2)
                Assert.Greater(FreshmanShowcasePlan.DropStart(count - 1, count) - FreshmanShowcasePlan.DropStart(count - 2, count),
                    2f * (FreshmanShowcasePlan.DropStart(1, count) - FreshmanShowcasePlan.DropStart(0, count)), "最後の1枚に溜めが無い");
            Assert.Less(FreshmanShowcasePlan.MainTime(count), 4.5f, "降ってくる場面が長すぎる");
        }

        [Test]
        public void Plate_StartsAboveAndStopsInPlace()
        {
            Assert.AreEqual(-300f, FreshmanShowcasePlan.FallY(0f, 300f, 10f));
            Assert.AreEqual(0f, FreshmanShowcasePlan.FallY(FreshmanShowcasePlan.LandAt01, 300f, 10f), 0.01f);
            Assert.AreEqual(0f, FreshmanShowcasePlan.FallY(1f, 300f, 10f));
            for (var t = 0f; t <= 1f; t += 0.02f)
                Assert.LessOrEqual(FreshmanShowcasePlan.FallY(t, 300f, 10f), 0.01f, "置き場所より下へめり込んだ");
        }

        [Test]
        public void Gem_IsTheHighestShownAbility()
        {
            var state = new PlayerDetailState();
            foreach (var r in FreshmanShowcasePlan.Freshmen())
            {
                var v = state.BuildView(r.Index);
                Assert.AreEqual(v.FielderAbilities.Concat(v.PitcherAbilities).Max(a => a.Value), FreshmanShowcasePlan.Gem(v).Value);
            }
        }
    }
}
