using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using KokoSim.Engine.Practice;
using KokoSim.Unity.Components;
using KokoSim.Unity.MatchResult;
using KokoSim.Unity.Practice;
using KokoSim.Unity.Shell;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>作り直した練習試合画面（設計書06 §3.3c・2026-12-30 オーナー決定）の見え方と配置。</summary>
    public class PracticeBoardTests
    {
        private static readonly string[] Sheets =
        {
            "Assets/UI/tokens.uss", "Assets/UI/KokoSimTheme.uss", "Assets/UI/Components/components.uss",
            "Assets/UI/Components/scorebook.uss", "Assets/UI/PracticeMatch.uss", "Assets/Editor/Tests/PracticeBoardTests.uss",
        };

        private readonly List<int> _asked = new List<int>();
        private readonly List<PracticeAim> _aims = new List<PracticeAim>();
        private EditorWindow _window;

        [SetUp]
        public void NewGame()
        {
            SaveGameIO.ResetForNewGame();
            GameSeed.Reset(20261228UL);
            NationService.Reset();
        }

        [TearDown]
        public void Cleanup()
        {
            if (_window != null) _window.Close();
            _window = null;
            LogAssert.ignoreFailingMessages = false;
            SaveGameIO.ResetForNewGame();
        }

        /// <summary>起こりうるいちばん長い中身を全部のカードに入れる。</summary>
        private static PracticeMatchView Longest()
        {
            ManagerService.Contracts.SetLevel("expedition", 1);
            var state = new PracticeMatchState();
            state.SelectAim(PracticeAim.Away);
            var v = state.BuildView();
            v.Season = Enumerable.Range(0, 40).Select(i => (GameOutcome)(i % 3)).ToList();
            v.FundsShort = true;
            for (var i = 0; i < v.Cards.Count; i++)
            {
                var c = v.Cards[i];
                c.Name = "いちき串木野中央高校";
                c.PrefectureName = "神奈川県";
                c.Overall = 102;
                c.CupRank = i % 4;
                c.CupText = c.CupRank == 2 ? "夏の準優勝" : c.CupRank == 3 ? "夏のベスト4" : "夏のベスト64";
                c.LastOutcome = GameOutcome.Loss;
                c.LastScore = "10-24";
                c.Refused = i % 2 == 0;
                c.KeyPlayers[0].Name = c.KeyPlayers[1].Name = "勅使河原　龍之介";
                c.KeyPlayers[1].Key = "通算";
                c.KeyPlayers[1].Number = "1.000";
                c.KeyPlayers[1].Unit = "12本";
                c.KeyPlayers[1].RankLetter = "";
            }
            return v;
        }

        // 1600×900 と、16:10 の画面で狭くなる幅
        [TestCase(1600, 900)]
        [TestCase(1518, 949)]
        public void EverythingFits_EvenWithTheLongestContents(int width, int height)
        {
            AssertFits(Longest(), width, height);
            AssertFits(new PracticeMatchState().BuildView(), width, height);
        }

        [TestCase(1600, 900)]
        [TestCase(1518, 949)]
        public void RadarLabels_StayInsideTheCard_AndOffTheChart(int width, int height)
        {
            var main = BuildScreen(Longest(), width, height);
            var bad = new List<string>();
            var radars = main.Query(className: "pm-radar").ToList();
            Assert.AreEqual(8, radars.Count);
            foreach (var host in radars)
            {
                var frame = host.worldBound;
                var chart = Outline(frame.center);
                var labels = host.Query<Label>(className: "pm-radar__label").ToList();
                CollectionAssert.AreEqual(new[] { "打撃力", "投手力", "守備力", "機動力", "選手層", "精神力" }, labels.Select(l => l.text));
                foreach (var l in labels)
                {
                    var r = l.worldBound;
                    Assert.That(r.width, Is.GreaterThan(30f), "前提: 名前の幅が測れている");
                    if (r.xMin < frame.xMin || r.xMax > frame.xMax || r.yMin < frame.yMin - 1f || r.yMax > frame.yMax + 1f)
                        bad.Add(l.text + " が枠からはみ出す " + r + " / " + frame);
                    // 行の高さには字の無い余白があるので、上下3pxは重なりとみなさない
                    var ink = new Rect(r.x, r.y + 3f, r.width, r.height - 6f);
                    if (chart.Any(ink.Contains)) bad.Add(l.text + " が図に重なる " + r);
                }
            }
            Assert.IsEmpty(bad, string.Join(" / ", bad.Distinct().Take(8)));
        }

        /// <summary>図のいちばん外の線を細かく刻んだ点。</summary>
        private static List<Vector2> Outline(Vector2 center)
        {
            var points = new List<Vector2>();
            for (var i = 0; i < 6; i++)
            {
                var a = RadarChart.AxisPoint(center.x, center.y, PracticeBoard.RadarRadius, i, 6);
                var b = RadarChart.AxisPoint(center.x, center.y, PracticeBoard.RadarRadius, (i + 1) % 6, 6);
                for (var t = 0; t < 40; t++) points.Add(Vector2.Lerp(a, b, t / 40f));
            }
            return points;
        }

        /// <summary>絵のファイルが見つからないと、警告の印が出るだけでほかのテストは通ってしまう。</summary>
        [Test]
        public void Icons_ShowTheirOwnPictures()
        {
            var seen = new HashSet<string>();
            foreach (var open in new[] { true, false })
            {
                var v = Longest();
                v.WeekOpen = open;
                v.WeekRemaining = open ? 1 : 0;
                foreach (var icon in BuildScreen(v, 1600, 900).Query(className: "pm-ic").ToList())
                {
                    var name = icon.GetClasses().Single(c => c.StartsWith("pm-ic--") && !c.StartsWith("pm-ic--at-")).Substring("pm-ic--".Length);
                    var image = icon.resolvedStyle.backgroundImage;
                    var picture = image.sprite != null ? image.sprite.texture : image.texture;
                    Assert.IsNotNull(picture, name);
                    Assert.AreEqual("Assets/UI/Images/practice/" + name + ".png", AssetDatabase.GetAssetPath(picture));
                    seen.Add(name);
                }
            }
            CollectionAssert.AreEquivalent(new[] { "ball-on", "ball-off", "cup-1", "cup-2", "cup-3" }, seen);
        }

        [Test]
        public void Buttons_AskOnlyTheSchoolsThatCanBeAsked()
        {
            var v = new PracticeMatchState().BuildView();
            v.Cards[1].Refused = true;
            v.Cards[1].CanRequest = false;
            var main = BuildScreen(v, 1600, 900);
            for (var i = 0; i < v.Cards.Count; i++)
            {
                var b = main.Q<Button>("pm-request-" + i);
                Assert.AreEqual(i != 1, b.enabledSelf);
                Assert.AreEqual(i == 1 ? "断られた" : "申し込む", b.text);
                Press(b);
            }
            CollectionAssert.AreEqual(v.Cards.Where((_, i) => i != 1).Select(c => c.SchoolId), _asked);

            foreach (var t in v.Tabs) Press(main.Q<Button>("pm-aim-" + t.Aim.ToString().ToLowerInvariant()));
            CollectionAssert.AreEqual(v.Tabs.Select(t => t.Aim), _aims);
        }

        [Test]
        public void FewerSchools_KeepTheCardSize_AndNoneShowsTheReason()
        {
            var v = new PracticeMatchState().BuildView();
            var full = BuildScreen(v, 1600, 900).Q("pm-card-0").worldBound.size;
            v.Cards.RemoveRange(1, 7);
            var one = BuildScreen(v, 1600, 900).Q("pm-card-0").worldBound.size;
            Assert.That(Vector2.Distance(full, one), Is.LessThan(1f));
            v.Cards.Clear();
            v.EmptyText = "負けた相手はいない";
            Assert.IsTrue(BuildScreen(v, 1600, 900).Query<Label>().ToList().Any(l => l.text == "負けた相手はいない"));
        }

        private static void Press(Button b)
        {
            using (var e = NavigationSubmitEvent.GetPooled())
            {
                e.target = b;
                b.SendEvent(e);
            }
        }

        /// <summary>画面の本体を、ゲームと同じ見た目の指定で組む。</summary>
        private VisualElement BuildScreen(PracticeMatchView v, int width, int height)
        {
            LogAssert.ignoreFailingMessages = true;   // 窓を出すときのエディタ側の警告は対象外
            if (_window != null) _window.Close();
            _window = ScriptableObject.CreateInstance<EditorWindow>();
            _window.position = new Rect(20, 20, 800, 400);
            _window.ShowPopup();

            // 上の124は共通トップバー
            var root = new VisualElement { style = { position = Position.Absolute, width = width, height = height - 124 } };
            foreach (var c in new[] { "ui-root", "sbk", "pm-root" }) root.AddToClassList(c);
            foreach (var s in Sheets) root.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(s));
            var main = Child(root, "pm-main");
            var band = Child(main, "pm-band");
            var tabs = Child(main, "pm-tabs");
            var body = Child(main, "pm-body");
            _window.rootVisualElement.Add(root);
            _asked.Clear();
            _aims.Clear();
            PracticeBoard.FillBand(band, v);
            PracticeBoard.FillTabs(tabs, v, _aims.Add);
            PracticeBoard.FillCards(body, v, _asked.Add);
            for (var i = 0; i < 4; i++) Layout();

            Assert.That(body.worldBound.height, Is.GreaterThan(500f), "前提: 本体の高さが決まっている");
            return main;
        }

        /// <summary>文字が自分の欄に収まり、どの部品も親の外へ出ないことを確かめる。</summary>
        private void AssertFits(PracticeMatchView v, int width, int height)
        {
            var main = BuildScreen(v, width, height);
            var bad = new List<string>();
            foreach (var l in main.Query<TextElement>().ToList())
            {
                if (l.text == "" || l.ClassListContains("grade")) continue;
                var need = l.MeasureTextSize(l.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined).x;
                Assert.That(need, Is.GreaterThan(0f), "前提: 文字の幅が測れている " + l.text);
                var room = l.parent.ClassListContains("pm-fit") ? l.parent.contentRect.width : l.contentRect.width;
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
