using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Unity.Scout;
using KokoSim.Unity.Shell;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>作り直したスカウト画面（設計書06 §3.6・2026-12-29 オーナー決定）の中身と配置。</summary>
    public class ScoutBoardTests
    {
        private static readonly string[] Sheets =
        {
            "Assets/UI/tokens.uss", "Assets/UI/KokoSimTheme.uss", "Assets/UI/Components/components.uss",
            "Assets/UI/Components/scorebook.uss", "Assets/UI/ScoutScreen.uss", "Assets/Editor/Tests/ScoutBoardTests.uss",
        };

        private EditorWindow _window;

        [SetUp]
        public void NewGame() => SaveGameIO.ResetForNewGame();

        [TearDown]
        public void Cleanup()
        {
            if (_window != null) _window.Close();
            _window = null;
            LogAssert.ignoreFailingMessages = false;
            SaveGameIO.ResetForNewGame();
        }

        private static void GoToWeek(int week) => GameClock.Restore(new SaveState { Week = week, YearIndex = 1 });

        private static ScoutView View() => new ScoutState { Tab = ScoutTab.Candidates }.BuildView();

        private static ScoutView ViewWithList(int level, int week = 28)
        {
            GoToWeek(week);
            ManagerService.Contracts.SetLevel("scouting", level);
            Assert.IsTrue(ScoutService.BuildList(GameClock.YearIndex + 1), "前提: 候補リストが出る");
            return View();
        }

        // ── 時期ごとの中身 ──

        [Test]
        public void WithoutContract_ShowsTheThreePlans_FromTheCatalog()
        {
            GoToWeek(3);
            var v = View();
            Assert.AreEqual(ScoutMode.Contract, v.Mode);
            Assert.IsTrue(v.CanContract);
            var expected = ScoutPitch.ContractChoices(ManagerService.ContractList).Where(c => c.Level > 0).ToList();
            CollectionAssert.AreEqual(expected.Select(c => (c.Level, c.AnnualCost, c.Slots)),
                v.ContractTiers.Select(t => (t.Level, t.AnnualCost, t.Slots)));

            // 書いてある候補の数は、契約したら本当に届く数
            foreach (var t in v.ContractTiers)
            {
                SaveGameIO.ResetForNewGame();
                Assert.AreEqual(t.Candidates, ViewWithList(t.Level).Rows.Count);
            }
        }

        [Test]
        public void AfterTheListWeek_TheContractButtonIsGone()
        {
            GoToWeek(30);
            var v = new ScoutState().BuildView();
            Assert.AreEqual(ScoutMode.Contract, v.Mode);
            Assert.IsFalse(v.CanContract);
        }

        [Test]
        public void BeforeTheList_FieldPicksShowTheRemainingMembers_StrongestFirst()
        {
            GoToWeek(10);
            ManagerService.Contracts.SetLevel("scouting", 1);
            var v = View();
            Assert.AreEqual(ScoutMode.Waiting, v.Mode);
            CollectionAssert.AreEqual(ScoutPitch.FieldChoices.Select(c => c.Label), v.FieldPicks.Select(p => p.Label));

            var staying = RosterService.Active.Where(p => p.Grade <= 2).Select(p => p.Name).ToList();
            foreach (var pick in v.FieldPicks.Where(p => p.RowsArePlayers))
            {
                Assert.AreEqual(Mathf.Min(staying.Count, ScoutState.FieldPickRows), pick.Rows.Count, pick.Label);
                Assert.IsTrue(pick.Rows.All(r => staying.Contains(r.Name)), pick.Label + " に3年生がいる");
                CollectionAssert.AreEqual(pick.Rows.Select(r => r.Value).OrderByDescending(x => x), pick.Rows.Select(r => r.Value));
            }
        }

        [Test]
        public void Prospects_OpenFirst_OnceTheyAreDecided()
        {
            Assert.AreEqual(ScoutTab.Candidates, ScoutState.DefaultTab());
            Assert.IsTrue(ProspectService.Confirm(GameClock.YearIndex + 1));
            Assert.AreEqual(ScoutTab.Incoming, ScoutState.DefaultTab());
            Assert.AreEqual(ScoutMode.Incoming, new ScoutState { Tab = ScoutTab.Incoming }.BuildView().Mode);
        }

        [TestCase(0, "候補が届くまで", 24, 24)]
        [TestCase(23, "候補が届くまで", 1, 24)]
        [TestCase(24, "入部確定まで", 22, 22)]
        [TestCase(45, "入部確定まで", 1, 22)]
        [TestCase(46, "入部が確定", 0, 0)]
        [TestCase(49, "入部が確定", 0, 0)]
        public void Countdown_PointsToTheNextMilestone(int week, string label, int left, int total)
        {
            GoToWeek(week);
            var v = new ScoutState().BuildView();
            Assert.AreEqual((label, left, total), (v.CountdownLabel, v.WeeksLeft, v.WeeksTotal));
        }

        // ── 枠のカード ──

        [Test]
        public void SlotCards_KeepTheirPlaces_WhenSomeoneNewIsVisited()
        {
            ViewWithList(3);
            var order = new List<int>();
            ScoutService.Current.Candidates[7].Targeted = true;
            CollectionAssert.AreEqual(new[] { 7, -1, -1, -1 }, ScoutState.SlotCards(View(), order, -1));

            // 番号の若い子を選んでも、先に口説いている子の後ろに入る。訪問しても同じ場所に残る
            CollectionAssert.AreEqual(new[] { 7, 2, -1, -1 }, ScoutState.SlotCards(View(), order, 2));
            ScoutService.Current.Candidates[2].Targeted = true;
            CollectionAssert.AreEqual(new[] { 7, 2, -1, -1 }, ScoutState.SlotCards(View(), order, 2));
            CollectionAssert.AreEqual(new[] { 7, 2, 0, -1 }, ScoutState.SlotCards(View(), order, 0));
        }

        [Test]
        public void SlotCards_IgnoreThePick_WhenFullOrOutOfSeason()
        {
            ViewWithList(1);
            ScoutService.Current.Candidates[0].Targeted = true;
            ScoutService.Current.Candidates[1].Targeted = true;
            CollectionAssert.AreEqual(new[] { 0, 1 }, ScoutState.SlotCards(View(), new List<int>(), 3));

            ScoutService.Current.Candidates[1].Targeted = false;
            CollectionAssert.AreEqual(new[] { 0, 3 }, ScoutState.SlotCards(View(), new List<int>(), 3));
            ScoutService.Current.Resolved = true;   // 決着した後は、もう選べない
            CollectionAssert.AreEqual(new[] { 0, -1 }, ScoutState.SlotCards(View(), new List<int>(), 3));
        }

        [Test]
        public void SlotCount_StaysWithTheList_WhenTheContractIsRenewedLower()
        {
            ViewWithList(3);
            for (var i = 0; i < 4; i++) ScoutService.Current.Candidates[i].Targeted = true;
            ManagerService.Contracts.SetLevel("scouting", 1);
            var v = View();
            Assert.AreEqual((4, 4), (v.SlotsUsed, v.Slots));
        }

        [Test]
        public void PressingARow_PicksIt_OnlyWhileItCanGoIntoASlot()
        {
            ViewWithList(1);
            ScoutService.Current.Candidates[1].Targeted = true;
            CollectionAssert.AreEqual(new[] { 0, 1, 2, 3, 4, 5 }, PressEveryRow(), "枠が空いている間は、どの子も押せる");
            ScoutService.Current.Candidates[4].Targeted = true;
            CollectionAssert.AreEqual(new[] { 1, 4 }, PressEveryRow(), "枠が埋まったら、口説いている子だけ");
        }

        /// <summary>候補の表の行を上から順に押し、選べた添字を返す。</summary>
        private List<int> PressEveryRow()
        {
            LogAssert.ignoreFailingMessages = true;   // 窓を出すときのエディタ側の警告は対象外
            if (_window != null) _window.Close();
            _window = ScriptableObject.CreateInstance<EditorWindow>();
            _window.ShowPopup();
            var picked = new List<int>();
            var v = View();
            var body = new VisualElement();
            _window.rootVisualElement.Add(body);
            ScoutBoard.FillBody(body, v, ScoutState.SlotCards(v, new List<int>(), -1), -1, "", new ScoutBoardActions { Pick = picked.Add });
            for (var i = 0; i < v.Rows.Count; i++)
            {
                var row = body.Q("sc-row-" + i);
                Send<PointerDownEvent>(row);
            }
            return picked;
        }

        [Test]
        public void Icons_CountTheVisitsAndTheSlots()
        {
            ViewWithList(2);
            var candidates = ScoutService.Current.Candidates;
            candidates[0].Targeted = candidates[1].Targeted = true;
            candidates[0].Visits = 2;
            candidates[1].Visits = 5;
            var v = View();
            var band = new VisualElement();
            var body = new VisualElement();
            ScoutBoard.FillBand(band, v, new ScoutBoardActions());
            ScoutBoard.FillBody(body, v, ScoutState.SlotCards(v, new List<int>(), -1), -1, "", new ScoutBoardActions());
            int Count(VisualElement host, string icon) => host.Query(className: "sc-ic--" + icon).ToList().Count;

            Assert.AreEqual((2, 1), (Count(band, "slot-on"), Count(band, "slot-off")));
            Assert.AreEqual(1, Count(band, "net-2"));
            var cards = body.Query(className: "sc-card").ToList();
            Assert.AreEqual((2, 1), (Count(cards[0], "visit-on"), Count(cards[0], "visit-off")));
            Assert.AreEqual((3, 0), (Count(cards[1], "visit-on"), Count(cards[1], "visit-off")), "4回目からは回数を添える");
            Assert.AreEqual("5回", cards[1].Q<Label>(className: "sc-card__visits").text);
            Assert.AreEqual(1, Count(cards[2], "slot-off"), "空いた枠");
        }

        /// <summary>絵のファイルが見つからないと、警告の印が出るだけでほかのテストは通ってしまう。</summary>
        [Test]
        public void Icons_ShowTheirOwnPictures()
        {
            var v = ViewWithList(3);
            v.Rows[0].Targeted = true;
            v.Rows[0].Visits = 1;
            v.SlotsUsed = 1;
            var main = BuildScreen(v, new[] { 0, -1, -1, -1 }, 1600, 900).parent;
            var seen = new HashSet<string>();
            foreach (var icon in main.Query(className: "sc-ic").ToList())
            {
                var name = icon.GetClasses().Single(c => c.StartsWith("sc-ic--") && !c.StartsWith("sc-ic--at-") && c != "sc-ic--left").Substring("sc-ic--".Length);
                var image = icon.resolvedStyle.backgroundImage;
                var picture = image.sprite != null ? image.sprite.texture : image.texture;
                Assert.IsNotNull(picture, name);
                Assert.AreEqual("Assets/UI/Images/scout/" + name + ".png", AssetDatabase.GetAssetPath(picture));
                seen.Add(name);
            }
            CollectionAssert.AreEquivalent(new[] { "slot-on", "slot-off", "visit-on", "visit-off", "net-3" }, seen);
            foreach (var level in new[] { 1, 2 })
                Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/UI/Images/scout/net-" + level + ".png"));
        }

        // ── 個別能力（段3） ──

        [Test]
        public void Best_IsTheTwoHighestReportedAbilities()
        {
            var v = ViewWithList(3);
            for (var i = 0; i < v.Rows.Count; i++)
            {
                var r = ScoutService.Current.Candidates[i].Report;
                var expected = new[]
                {
                    ("ミート", r.Contact), ("パワー", r.Power), ("走力", r.Speed), ("走塁", r.Baserunning), ("守備", r.Fielding), ("捕球", r.Catching),
                    ("送球", r.ThrowAccuracy), ("球速", r.Velocity), ("制球", r.Control), ("キレ", r.PitchRank), ("スタミナ", r.Stamina),
                }.OrderByDescending(x => x.Item2).Take(2).Select(x => x.Item1);
                CollectionAssert.AreEqual(expected, v.Rows[i].Best.Select(a => a.Label), v.Rows[i].Name);
            }
        }

        [TestCase(1600, 900)]
        [TestCase(1518, 949)]
        public void Peek_ShowsAllAbilities_WithoutCoveringTheFourTotals(int width, int height)
        {
            var v = ViewWithList(3);
            var body = BuildScreen(v, new[] { -1, -1, -1, -1 }, width, height);
            for (var i = 0; i < v.Rows.Count; i++)
            {
                var row = body.Q("sc-row-" + i);
                Send<PointerEnterEvent>(row);
                Layout();
                var peek = body.Q("sc-peek");
                Assert.IsNotNull(peek, "行に乗せたら出る");
                Assert.AreEqual(v.Rows[i].Abilities.Count, peek.Query(className: "sc-peek__row").ToList().Count);
                var box = peek.worldBound;
                Assert.That(box.yMin, Is.GreaterThanOrEqualTo(body.worldBound.yMin - 1f));
                Assert.That(box.yMax, Is.LessThanOrEqualTo(body.worldBound.yMax + 1f));
                Assert.IsFalse(box.Overlaps(row.Q(className: "sc-axes").worldBound), "4つの力を隠さない");
                Assert.That(box.yMin >= row.worldBound.yMax - 1f || box.yMax <= row.worldBound.yMin + 1f, "乗せている行を隠さない");
                var cols = peek.Q(className: "sc-peek__cols").worldBound;
                Assert.That(cols.yMax, Is.LessThanOrEqualTo(box.yMax + 1f), "中身が枠に収まる");
                Send<PointerLeaveEvent>(row);
                Assert.IsNull(body.Q("sc-peek"), "外したら消える");
            }
        }

        private static void Send<T>(VisualElement target) where T : PointerEventBase<T>, new()
        {
            using (var e = PointerEventBase<T>.GetPooled())
            {
                e.target = target;
                target.SendEvent(e);
            }
        }

        // ── 配置（1600×900 と、16:10 の画面で狭くなる幅） ──

        [TestCase(1, 1600, 900)]
        [TestCase(2, 1600, 900)]
        [TestCase(3, 1600, 900)]
        [TestCase(1, 1518, 949)]
        [TestCase(2, 1518, 949)]
        [TestCase(3, 1518, 949)]
        public void Candidates_FitWithoutScrolling_EvenWithTheLongestContents(int level, int width, int height)
        {
            var v = ViewWithList(level);
            for (var i = 0; i < v.Slots; i++)
            {
                v.Rows[i].Targeted = true;
                v.Rows[i].Visits = 4;
                v.Rows[i].ResponseSentence = "目を輝かせて聞いていた";
                v.Rows[i].PromiseLabel = "1年から試合に出す";
                v.Rows[i].VisitCost = 30;
            }
            v.SlotsUsed = v.Slots;
            foreach (var r in v.Rows)
            {
                r.Name = "勅使河原　龍之介";
                r.Hometown = "神奈川県";
                r.DistanceWord = "隣接地方";
                r.CareerPathWord = "出場機会";
                r.Blurb = LongestBlurb();
                r.Best = r.Abilities.Where(a => a.Label == "スタミナ" || a.Label == "ミート").ToList();
            }
            AssertFits(v, ScoutState.SlotCards(v, new List<int>(), -1), width, height);
        }

        [TestCase(1600, 900)]
        [TestCase(1518, 949)]
        public void Incoming_FitsThirteenPeople(int width, int height)
        {
            ManagerService.Contracts.SetLevel("scouting", 3);
            Assert.IsTrue(ProspectService.Confirm(GameClock.YearIndex + 1));
            var v = new ScoutState { Tab = ScoutTab.Incoming }.BuildView();
            while (v.Rows.Count < 13) v.Rows.Add(v.Rows[0]);   // 受動枠の上限（設計書04 §2.1）
            foreach (var r in v.Rows)
            {
                r.Name = "勅使河原　龍之介";
                r.Potential = "世代を代表する選手";
                r.Personality = "ムードメーカー";
                r.Comment = "守備は県内でも指折り。ただ、見えているものはまだ少ない。";
            }
            AssertFits(v, new int[0], width, height);
        }

        [TestCase(1600, 900)]
        [TestCase(1518, 949)]
        public void WaitingAndPlans_Fit(int width, int height)
        {
            AssertFits(new ScoutState().BuildView(), new int[0], width, height);
            ManagerService.Contracts.SetLevel("scouting", 3);
            var v = View();
            foreach (var p in v.FieldPicks.Where(p => p.RowsArePlayers))
                p.Rows = Enumerable.Repeat((Name: "勅使河原　龍之介", Value: 100.0), ScoutState.FieldPickRows).ToList();
            AssertFits(v, new int[0], width, height);
        }

        private static string LongestBlurb()
        {
            var phrases = ScoutBlurbPhrasesProvider.Default;
            return phrases.Keys.SelectMany(k => phrases.Pool(k)).OrderByDescending(s => s.Length).First();
        }

        /// <summary>画面の本体を、ゲームと同じ見た目の指定で組む。</summary>
        private VisualElement BuildScreen(ScoutView v, IReadOnlyList<int> cards, int width, int height)
        {
            LogAssert.ignoreFailingMessages = true;   // 窓を出すときのエディタ側の警告は対象外
            if (_window != null) _window.Close();
            _window = ScriptableObject.CreateInstance<EditorWindow>();
            _window.position = new Rect(20, 20, 800, 400);
            _window.ShowPopup();

            // 上の124は共通トップバー
            var root = new VisualElement { style = { position = Position.Absolute, width = width, height = height - 124 } };
            foreach (var c in new[] { "ui-root", "sbk", "sc-root" }) root.AddToClassList(c);
            foreach (var s in Sheets) root.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(s));
            var main = Child(root, "sc-main");
            var band = Child(main, "sc-band");
            var body = Child(main, "sc-body");
            _window.rootVisualElement.Add(root);
            var on = new ScoutBoardActions();
            ScoutBoard.FillBand(band, v, on);
            ScoutBoard.FillBody(body, v, cards, cards.Count > 0 ? cards[0] : -1, "競合校も動いた", on);
            for (var i = 0; i < 4; i++) Layout();

            Assert.That(body.worldBound.height, Is.GreaterThan(500f), "前提: 本体の高さが決まっている");
            return body;
        }

        /// <summary>文字が自分の欄に収まり、どの部品も親の外へ出ないことを確かめる。</summary>
        private void AssertFits(ScoutView v, IReadOnlyList<int> cards, int width, int height)
        {
            var main = BuildScreen(v, cards, width, height).parent;
            var bad = new List<string>();
            foreach (var l in main.Query<TextElement>().ToList())
            {
                if (l.text == "" || l.ClassListContains("grade")) continue;
                var need = l.MeasureTextSize(l.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined).x;
                Assert.That(need, Is.GreaterThan(0f), "前提: 文字の幅が測れている " + l.text);
                var room = l.parent.ClassListContains("sc-fit") ? l.parent.contentRect.width : l.contentRect.width;
                if (need > room + 1f) bad.Add("「" + l.text + "」 必要 " + need.ToString("F0") + " > 欄 " + room.ToString("F0"));
            }
            foreach (var e in main.Query<VisualElement>().ToList())
            {
                if (e == main || e.ClassListContains("sc-frame")) continue;
                var p = e.parent.worldBound;
                var r = e.worldBound;
                if (r.xMax > p.xMax + 1f || r.yMax > p.yMax + 1f || r.xMin < p.xMin - 1f || r.yMin < p.yMin - 1f)
                    bad.Add(string.Join(".", e.GetClasses()) + " が親からはみ出す " + r + " / " + p);
            }
            Assert.IsEmpty(bad, string.Join("\n", bad.Distinct().Take(12)));
        }

        private static VisualElement Child(VisualElement parent, string cls)
        {
            var e = new VisualElement();
            e.AddToClassList(cls);
            parent.Add(e);
            return e;
        }

        /// <summary>予約された処理と配置計算を1回ぶん進める（窓の描画を待たない）。</summary>
        private void Layout()
        {
            const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var panel = _window.rootVisualElement.panel;
            var type = panel.GetType();
            var scheduler = type.GetProperty("scheduler", any)?.GetValue(panel);
            scheduler?.GetType().GetMethod("UpdateScheduledEvents", any)?.Invoke(scheduler, null);
            type.GetMethod("ValidateLayout", any).Invoke(panel, null);
        }
    }
}
