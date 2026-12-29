using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using KokoSim.Engine.Season;
using KokoSim.Unity.Components;
using KokoSim.Unity.Management;
using KokoSim.Unity.Shell;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>作り直した経営画面（設計書06 §3.7・2026-12-30 オーナー決定「カードの棚」）の中身と配置。</summary>
    public class ManagementBoardTests
    {
        private static readonly string[] Sheets =
        {
            "Assets/UI/tokens.uss", "Assets/UI/KokoSimTheme.uss", "Assets/UI/Components/components.uss",
            "Assets/UI/Components/scorebook.uss", "Assets/UI/ManagementScreen.uss", "Assets/Editor/Tests/ManagementBoardTests.uss",
        };

        private readonly List<string> _pressed = new List<string>();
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

        private static ManagementView View() => new ManagementState().BuildView();
        private static IEnumerable<FacilityLedgerRow> Rows(ManagementView v) => v.Groups.SelectMany(g => g.Rows);
        private static FacilityLedgerRow Row(string id) => Rows(View()).Single(r => r.Id == id);
        private static string Effects(string id)
            => string.Join(" / ", Row(id).Effects.Select(e => (e.Label + " " + e.Now + (e.Next == "" ? "" : ">" + e.Next)).Trim()));

        // ── 中身 ──

        [Test]
        public void Shelves_HoldEverythingInTheCatalogs_FiveEach()
        {
            var v = View();
            CollectionAssert.AreEqual(new[] { "施設", "道具", "年契約" }, v.Groups.Select(g => g.Label));
            Assert.IsTrue(v.Groups.All(g => g.Rows.Count == 5), "1段5枚で1画面に収まる");
            CollectionAssert.AreEquivalent(
                ManagerService.Catalog.Facilities.Select(f => f.Id).Concat(ManagerService.ContractList.Contracts.Select(c => c.Id)),
                Rows(v).Select(r => r.Id));
        }

        [Test]
        public void Effects_ShowTheTotalNow_AndTheTotalAfterTheNextLevel()
        {
            Assert.AreEqual("1日の練習 >+30分", Effects("lighting"));
            Assert.AreEqual("練習の伸び >+5% / 1日の練習 >+10分", Effects("indoor"));
            Assert.AreEqual("打撃の指導力 >+50", Effects("coach_batting"));
            Assert.AreEqual("県外と練習試合", Effects("expedition"));
            Assert.AreEqual("", Effects("scouting"), "未契約のスカウト網は、会話で決めるまで何も無い");

            ManagerService.Facilities.SetLevel("lighting", 1);
            ManagerService.Facilities.SetLevel("indoor", 1);
            ManagerService.Facilities.SetLevel("weight", 2);
            ManagerService.Facilities.SetLevel("clinic", 3);
            ManagerService.Facilities.SetLevel("gear_batting", 1);
            ManagerService.Facilities.SetLevel("video", 1);
            ManagerService.Contracts.SetLevel("scouting", 1);
            Assert.AreEqual("1日の練習 +30分>+60分", Effects("lighting"));
            Assert.AreEqual("練習の伸び +5%>+10% / 1日の練習 +10分>+30分", Effects("indoor"));
            Assert.AreEqual("練習の伸び +10%>+19%", Effects("weight"));
            Assert.AreEqual("怪我 -39% / 治るまで -27%", Effects("clinic"));
            Assert.AreEqual("打撃の練習 +12%>+25%", Effects("gear_batting"));
            Assert.AreEqual("気づき +50% / 読み違いが減る", Effects("video"));
            Assert.AreEqual("口説ける枠 2人", Effects("scouting"));
        }

        /// <summary>カードの合計を足すと、エンジンが実際に使う値と、上の帯の値になる。</summary>
        [Test]
        public void EffectsOnTheCards_AddUpToWhatTheEngineUses()
        {
            foreach (var f in ManagerService.Catalog.Facilities) ManagerService.Facilities.SetLevel(f.Id, f.Kind == PurchaseKind.Facility ? 2 : 1);
            var v = View();
            var (coef, minutes) = ManagerService.Catalog.Aggregate(ManagerService.Facilities);
            int Sum(string label, char unit) => Rows(v).SelectMany(r => r.Effects).Where(e => e.Label == label && e.Now != "")
                .Sum(e => int.Parse(e.Now.TrimStart('+').TrimEnd(unit)));
            Assert.AreEqual(minutes, Sum("1日の練習", '分'));
            Assert.AreEqual((int)System.Math.Round(coef * 100), Sum("練習の伸び", '%'));
            Assert.AreEqual(v.GrowthNow, Sum("練習の伸び", '%'));
            Assert.AreEqual(300 + minutes, v.MinutesNow);
            Assert.AreEqual((49, 440), (v.GrowthMax, v.MinutesMax));
        }

        // 部費の見える額（切り捨て）と「あと○万」を足すと、ちょうど費用になる
        [TestCase(0.0)]
        [TestCase(60.0)]
        [TestCase(149.6)]
        public void Short_PlusTheVisibleFunds_IsThePrice(double funds)
        {
            ManagerService.Manager.Funds = funds;
            foreach (var r in Rows(View()).Where(r => !r.IsContract))
            {
                Assert.AreEqual(funds >= r.NextCost.Value, r.Affordable);
                Assert.AreEqual(r.Affordable ? 0 : r.NextCost.Value, r.Affordable ? r.Short : r.Short + double.Parse(FundsText.Floor(funds)), 1e-9, r.Name);
                Assert.That(r.Saved01, Is.InRange(0.0, 1.0));
            }
        }

        [Test]
        public void Contract_CanBeCancelledAndKept_AndTheScoutIsOnlyShown()
        {
            ManagerService.Manager.Funds = 1000;
            var state = new ManagementState();
            state.Sign("coach_pitching");
            Assert.AreEqual((1, true, false, 160.0), Snapshot("coach_pitching"));
            state.Cancel("coach_pitching");
            Assert.AreEqual((1, true, true, 160.0), Snapshot("coach_pitching"), "年度末までは契約したまま");
            state.CancelCancel("coach_pitching");
            Assert.AreEqual((1, true, false, 160.0), Snapshot("coach_pitching"));

            state.Sign("scouting");
            state.Cancel("scouting");
            Assert.AreEqual((0, false, false, 0.0), Snapshot("scouting"));
            Assert.IsTrue(Row("scouting").Locked);
            Assert.IsNull(Row("scouting").NextCost);
        }

        private static (int, bool, bool, double) Snapshot(string id)
        {
            var r = Row(id);
            return (r.Level, r.CanCancel, r.CancelScheduled, r.CurrentCost);
        }

        // ── 見え方 ──

        /// <summary>途中まで買った状態（全部のボタンと状態が出る）。</summary>
        private static ManagementView Mixed()
        {
            var f = ManagerService.Facilities;
            f.SetLevel("weight", 2);
            f.SetLevel("clinic", 3);
            f.SetLevel("indoor", 2);
            f.SetLevel("gear_batting", 2);
            f.SetLevel("gear_pitching", 1);
            f.SetLevel("video", 1);
            var c = ManagerService.Contracts;
            c.SetLevel("scouting", 3);
            c.SetLevel("coach_batting", 1);
            c.SetLevel("coach_defense", 1);
            c.ScheduleCancel("coach_defense");
            ManagerService.Manager.Funds = 640;
            ManagerService.Manager.Fame = 45;
            return View();
        }

        [TestCase(1600, 900)]
        [TestCase(1518, 949)]
        public void EverythingFits(int width, int height)
        {
            AssertFits(View(), width, height);        // 始めた直後
            AssertFits(Mixed(), width, height);
            ManagerService.Manager.Funds = 12345;     // 桁の多い部費・名門の収支
            ManagerService.Manager.Fame = 100;
            ManagerService.Manager.Trust = 100;
            foreach (var c in ManagerService.ContractList.Contracts) ManagerService.Contracts.SetLevel(c.Id, c.MaxLevel);
            AssertFits(View(), width, height);
            ManagerService.Manager.Funds = 9;         // ほとんど買えない
            AssertFits(View(), width, height);
        }

        /// <summary>絵のファイルが見つからないと、警告の印が出るだけでほかのテストは通ってしまう。</summary>
        [Test]
        public void EveryCard_HasItsOwnPicture_AndOnlyTheOnesWeOwnAreInColour()
        {
            var v = Mixed();
            var main = BuildScreen(v, 1600, 900);
            foreach (var icon in main.Query(className: "mn-ic").ToList())
            {
                var name = icon.GetClasses().Single(c => c.StartsWith("mn-ic--") && !c.StartsWith("mn-ic--at-") && c != "mn-ic--none").Substring("mn-ic--".Length);
                var image = icon.resolvedStyle.backgroundImage;
                var picture = image.sprite != null ? image.sprite.texture : image.texture;
                Assert.IsNotNull(picture, name);
                Assert.AreEqual("Assets/UI/Images/" + (name.StartsWith("net-") ? "scout/" : "manage/") + name + ".png", AssetDatabase.GetAssetPath(picture));
            }
            foreach (var r in Rows(v))
            {
                var card = main.Q("mn-card-" + r.Id);
                var picture = card.Q(className: "mn-ic--at-card");
                Assert.IsTrue(picture.ClassListContains("mn-ic--" + (r.Id == "scouting" ? "net-3" : r.Id)), r.Name);
                Assert.AreEqual(r.Level == 0, picture.ClassListContains("mn-ic--none"), r.Name);
                Assert.AreEqual(r.Level == 0, picture.resolvedStyle.unityBackgroundImageTintColor.a < 0.9f, r.Name + ": 影の色");
                Assert.AreEqual((r.Level, r.MaxLevel - r.Level),
                    (card.Query(className: "mn-ic--base-on").ToList().Count, card.Query(className: "mn-ic--base-off").ToList().Count), r.Name);
                Assert.AreEqual(r.NextCost.HasValue && r.Affordable, card.Q(className: "mn-card__can") != null, r.Name + ": 買える枠");
            }
        }

        [Test]
        public void Buttons_DoWhatTheySay()
        {
            var v = Mixed();
            var main = BuildScreen(v, 1600, 900);
            string Label(string name) => main.Q<Button>(name)?.text ?? "（無い）";
            Assert.AreEqual("買う", Label("mn-buy-gear_pitching"));
            Assert.AreEqual("あと1,360万", Label("mn-buy-lighting"));
            Assert.AreEqual("契約する", Label("mn-buy-coach_pitching"));
            Assert.AreEqual("やめる", Label("mn-cancel-coach_batting"));
            Assert.AreEqual("続ける", Label("mn-cancel-coach_defense"));
            foreach (var none in new[] { "mn-buy-clinic", "mn-buy-gear_batting", "mn-buy-scouting", "mn-cancel-scouting", "mn-cancel-clinic" })
                Assert.AreEqual("（無い）", Label(none), none);

            foreach (var name in new[] { "mn-buy-gear_pitching", "mn-buy-lighting", "mn-buy-coach_pitching", "mn-cancel-coach_batting", "mn-cancel-coach_defense" })
                using (var e = NavigationSubmitEvent.GetPooled())
                {
                    var b = main.Q<Button>(name);
                    e.target = b;
                    b.SendEvent(e);
                }
            CollectionAssert.AreEqual(new[] { "buy gear_pitching", "sign coach_pitching", "cancel coach_batting", "keep coach_defense" }, _pressed,
                "買えないものは押しても何も起きない");
        }

        [Test]
        public void Band_KeepsTheBreakdownInTheHover_AndWarnsOnlyWhenTheYearLosesMoney()
        {
            var v = Mixed();
            var main = BuildScreen(v, 1600, 900);
            StringAssert.StartsWith("学校予算 ", HoverTip.TextOf(main.Q("mn-income")));
            StringAssert.Contains("年契約 740万", HoverTip.TextOf(main.Q("mn-expense")));
            Assert.AreEqual("最大 440分", HoverTip.TextOf(main.Q("mn-minutes")));
            Assert.AreEqual("最大 +49%", HoverTip.TextOf(main.Q("mn-growth")));
            Assert.IsTrue(main.Q("mn-year-end").Query<Label>().ToList().Any(l => l.text == "年度末の予測"), "決まった額ではないと分かる");
            Assert.AreEqual(v.Net < 0, main.Q("mn-year-end").ClassListContains("mn-band__item--warn"));
            v.Net = -1;
            Assert.IsTrue(BuildScreen(v, 1600, 900).Q("mn-year-end").ClassListContains("mn-band__item--warn"));
            v.Net = 1;
            Assert.IsFalse(BuildScreen(v, 1600, 900).Q("mn-year-end").ClassListContains("mn-band__item--warn"));
        }

        // 端数のある年でも、見えている数字どうしの足し算が合う（部費＋年間収入−年間支出＝年度末、内訳の合計＝収入・支出）
        [TestCase(640.0, 45.0, 62.0)]
        [TestCase(59.7, 0.37, 30.4)]
        [TestCase(1234.56, 77.77, 88.88)]
        [TestCase(100.0, 5.04, 30.5)]   // 学校予算 104.4＋後援会 50.4 ＝ 別々に丸めると1万合わない年
        public void VisibleNumbers_AddUp(double funds, double fame, double trust)
        {
            ManagerService.Manager.Funds = funds;
            ManagerService.Manager.Fame = fame;
            ManagerService.Manager.Trust = trust;
            ManagerService.Contracts.SetLevel("expedition", 1);
            var main = BuildScreen(View(), 1600, 900);
            int Shown(string host, string cls) => int.Parse(main.Q(host).Q<Label>(className: cls).text.Replace(",", ""));
            int NoteSum(string host) => HoverTip.TextOf(main.Q(host)).Split('\n').Sum(l => int.Parse(l.Split(' ')[1].TrimEnd('万')));
            Assert.AreEqual((int)System.Math.Floor(funds), Shown("mn-band", "mn-band__funds"));
            Assert.AreEqual(Shown("mn-band", "mn-band__funds") + Shown("mn-income", "mn-band__num") + Shown("mn-expense", "mn-band__num"),
                Shown("mn-year-end", "mn-band__num"));
            Assert.AreEqual(Shown("mn-income", "mn-band__num"), NoteSum("mn-income"));
            Assert.AreEqual(-Shown("mn-expense", "mn-band__num"), NoteSum("mn-expense"));
        }

        /// <summary>画面の本体を、ゲームと同じ見た目の指定で組む。</summary>
        private VisualElement BuildScreen(ManagementView v, int width, int height)
        {
            LogAssert.ignoreFailingMessages = true;   // 窓を出すときのエディタ側の警告は対象外
            if (_window != null) _window.Close();
            _window = ScriptableObject.CreateInstance<EditorWindow>();
            _window.position = new Rect(20, 20, 800, 400);
            _window.ShowPopup();

            // 上の124は共通トップバー
            var root = new VisualElement { style = { position = Position.Absolute, width = width, height = height - 124 } };
            foreach (var c in new[] { "ui-root", "sbk", "mn-root" }) root.AddToClassList(c);
            foreach (var s in Sheets) root.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(s));
            var main = Child(root, "mn-main");
            var band = Child(main, "mn-band");
            band.name = "mn-band";
            var body = Child(main, "mn-body");
            _window.rootVisualElement.Add(root);
            _pressed.Clear();
            ManagementBoard.FillBand(band, v);
            ManagementBoard.FillShelves(body, v, new ManagementActions
            {
                Buy = r => _pressed.Add("buy " + r.Id), Sign = r => _pressed.Add("sign " + r.Id),
                Cancel = r => _pressed.Add("cancel " + r.Id), Keep = r => _pressed.Add("keep " + r.Id),
            });
            for (var i = 0; i < 4; i++) Layout();

            Assert.That(body.worldBound.height, Is.GreaterThan(500f), "前提: 本体の高さが決まっている");
            return main;
        }

        /// <summary>文字が自分の欄に収まり、どの部品も親の外へ出ないことを確かめる。</summary>
        private void AssertFits(ManagementView v, int width, int height)
        {
            var main = BuildScreen(v, width, height);
            var bad = new List<string>();
            foreach (var l in main.Query<TextElement>().ToList())
            {
                if (l.text == "") continue;
                var need = l.MeasureTextSize(l.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined).x;
                Assert.That(need, Is.GreaterThan(0f), "前提: 文字の幅が測れている " + l.text);
                var room = l.parent.ClassListContains("mn-fit") ? l.parent.contentRect.width : l.contentRect.width;
                if (need > room + 1f) bad.Add("「" + l.text + "」 必要 " + need.ToString("F0") + " > 欄 " + room.ToString("F0"));
            }
            foreach (var e in main.Query<VisualElement>().ToList())
            {
                if (e == main) continue;
                var p = e.parent.worldBound;
                var r = e.worldBound;
                if (r.xMax > p.xMax + 1f || r.yMax > p.yMax + 1f || r.xMin < p.xMin - 1f || r.yMin < p.yMin - 1f)
                    bad.Add(string.Join(".", e.GetClasses()) + " が親からはみ出す " + r + " / " + p);
            }
            foreach (var card in main.Query(className: "mn-card").ToList())
            {
                // 効果の行と下の段が重ならない（中身が多いと、はみ出さずに詰まって重なる）
                var foot = card.Q(className: "mn-foot");
                foreach (var e in card.Query(className: "mn-effect").ToList())
                    if (e.worldBound.yMax > foot.worldBound.yMin + 1f) bad.Add(card.name + " の効果と値段が重なる");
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
