using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using KokoSim.Engine.Season.Events;
using KokoSim.Unity.Home;
using KokoSim.Unity.Shell;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>会話イベントの文字（設計書06 §3.10・issue #3573・2026-12-31 オーナー決定「B 32px 太字」＋話者名に下線）。</summary>
    public class EventNovelTextTests
    {
        private UiPanelForTest _panel;
        private EventNovelView _view;
        private Label _say, _speaker;
        private VisualElement _box, _foot, _row;

        [SetUp]
        public void SetUp()
        {
            SaveGameIO.StartNewSchool("桜丘", NationService.DefaultPrefectureId, null, 1UL);
            EventService.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            _view?.Dispose();
            _view = null;
            _panel?.Dispose();
            _panel = null;
            EventService.Clear();
            SaveGameIO.ResetForNewGame();
        }

        private static PresentedLine Line(string who, string name, string say) => new PresentedLine { Who = who, Name = name, Say = say };

        /// <summary>ホームの画面をそのまま組み、会話を開く（コントローラと同じに、ほかの本文は隠す）。</summary>
        private void Open(int w, int h, PresentedEvent e)
        {
            EventService.PushPresented(e);
            _panel = new UiPanelForTest("Assets/UI/HomeDashboard.uxml", w, h);
            var novel = _panel.Content.Q("ev-novel");
            foreach (var name in new[] { "home-hero", "home-dash" })
            {
                var body = _panel.Content.Q(name);
                body.style.display = DisplayStyle.None;
            }
            _view = new EventNovelView(novel, null);
            Assert.IsTrue(_view.OpenNext());
            _say = novel.Q<Label>("ev-say");
            _speaker = novel.Q<Label>("ev-speaker");
            _row = novel.Q("ev-speaker-row");
            _box = novel.Q(className: "ev__box");
            _foot = novel.Q(className: "ev__foot");
            _panel.Layout();
        }

        private static readonly Dictionary<string, string> Long = new Dictionary<string, string>
        {
            ["loss_game"] = "春季関東地区大会準々決勝、横浜明星産大付属高校に10−17",
            ["loss_fact1"] = "失策が3つ出ました。13失点のうち、4点は守りのミスから取られています。",
            ["loss_fact2"] = "ランナーが二塁まで進んだのは、2イニングだけです。",
            ["loss_voice"] = "10回は、タイムで集まったんですけど、止められませんでした。",
            ["mvp_deed"] = "9回1失点、10奪三振の完投",
        };

        /// <summary>差し込み語まで入れた、events.yaml の全部のせりふ。</summary>
        private static List<(string Id, string Say)> AllLines()
        {
            var values = EventService.BuildValues();
            foreach (var pair in Long) values[pair.Key] = pair.Value;
            var list = new List<(string, string)>();
            foreach (var e in EventTableParser.Parse(System.IO.File.ReadAllText("data/events.yaml")))
                foreach (var s in e.Variants.Concat(e.Outcomes.Select(o => o.Script)))
                    foreach (var l in s.Lines)
                        list.Add((e.Id, Regex.Replace(EventTextFormat.Apply(l.Say, values), @"\{\w+\}", "佐々木　健太郎")));
            return list;
        }

        [TestCase(1600, 900)]
        [TestCase(1518, 949)]
        public void EveryLine_FitsInTwoRows(int w, int h)
        {
            Open(w, h, new PresentedEvent { Id = "x", Lines = new[] { Line("team_manager", "マネージャー", "一") } });
            var box = _box.worldBound.height;
            _say.style.flexGrow = 0;   // 余りを埋めずに、文字の高さそのものにする（折り返す文字は MeasureTextSize が0を返すので、組んで測る）
            float Height(string s) { _say.text = s; _panel.Layout(); return _say.worldBound.height; }
            var one = Height("一");
            var two = Height(new string('あ', 60));
            Assert.Greater(two, one * 1.5f, "前提: 60字は2行");
            Assert.Greater(Height(new string('あ', 110)), two * 1.3f, "前提: 110字は3行");
            Assert.Greater(_box.worldBound.height, box + 5f, "前提: 3行なら箱が伸びて気づける");

            var all = AllLines();
            Assert.Greater(all.Count, 1000, "前提: 会話の表を読めている");
            // 組むのは長い順に40行（半角は半分と数える）。いちばん長い行が収まれば、短い行も収まる
            foreach (var (id, say) in all.OrderByDescending(l => l.Say.Sum(c => c < 0x80 ? 1 : 2)).Take(40))
            {
                Assert.LessOrEqual(Height(say), two + 0.5f, id + "「" + say + "」が3行以上になる");
                Assert.AreEqual(box, _box.worldBound.height, 0.5f, id + "「" + say + "」で箱が伸びる");
            }
        }

        /// <summary>1行でも2行でも、地の文でも結果の行でも、箱の高さが同じ＝せりふを送っても立ち絵が動かない。</summary>
        [Test]
        public void TheBoxNeverChangesHeight()
        {
            var longest = AllLines().OrderByDescending(l => l.Say.Length).First().Say;
            Open(1600, 900, new PresentedEvent
            {
                Id = "x",
                Effect = PresentedEffect.Good("投手指導が ＋3 上がった！"),
                Lines = new[]
                {
                    Line("team_manager", "マネージャー", "はい。"), Line("team_manager", "マネージャー", longest), Line(EventRoles.Narration, "", longest),
                    Line(EventRoles.Result, "", "投手指導が ＋3 上がった！"),
                },
            });
            var height = _box.worldBound.height;
            for (var i = 0; i < 4; i++)
            {
                if (i > 0) { _view.Advance(); _panel.Layout(); }
                Assert.AreEqual(height, _box.worldBound.height, 0.5f, (i + 1) + "行目で箱の高さが変わる");
                Assert.LessOrEqual(_box.worldBound.yMax, _panel.Content.worldBound.yMax, "箱が画面の外");
                Assert.LessOrEqual(_say.worldBound.yMax, _foot.worldBound.yMin + 0.5f, "せりふが下の段に重なる");
                Assert.AreEqual(i < 2 ? DisplayStyle.Flex : DisplayStyle.None, _row.resolvedStyle.display, "話者のいない行に下線が残る");
                Assert.AreEqual(i == 3 ? 36f : 32f, _say.resolvedStyle.fontSize, 0.01f);
                Assert.AreEqual("ZenMaruGothic-Black", _say.resolvedStyle.unityFontDefinition.fontAsset.name, "せりふの書体が違う");
            }
        }

        /// <summary>名前の下に線があり、せりふはその下から始まる。頭の位置はそろう。</summary>
        [Test]
        public void TheSpeaker_IsUnderlined_AndSeparatedFromTheWords()
        {
            Open(1600, 900, new PresentedEvent { Id = "x", Lines = new[] { Line("captain", "主将", "監督、今年の一年、声だけは立派です。") } });
            var s = _speaker.resolvedStyle;
            Assert.GreaterOrEqual(s.borderBottomWidth, 3f);
            Assert.AreEqual(s.color, s.borderBottomColor, "名前と下線は同じ色");
            Assert.Less(_speaker.worldBound.width, _row.worldBound.width / 2, "太い線は名前の下だけ");
            Assert.GreaterOrEqual(_say.worldBound.yMin, _row.worldBound.yMax, "せりふが線に重なる");
            Assert.AreEqual(_speaker.worldBound.xMin + s.paddingLeft, _say.worldBound.xMin + _say.resolvedStyle.paddingLeft, 1.5f, "名前とせりふの頭がずれる");
        }

        private static float Contrast(UnityEngine.Color c)
        {
            float L(float v) => v <= 0.03928f ? v / 12.92f : UnityEngine.Mathf.Pow((v + 0.055f) / 1.055f, 2.4f);
            return 1.05f / (0.2126f * L(c.r) + 0.7152f * L(c.g) + 0.0722f * L(c.b) + 0.05f);
        }

        /// <summary>会話の表に出てくる話す人は、みな名前に色が付く。白い箱の上で読める濃さで、よく話す6人は互いに違う色。</summary>
        [Test]
        public void EveryoneWhoSpeaks_HasTheirOwnColor()
        {
            var who = EventTableParser.Parse(System.IO.File.ReadAllText("data/events.yaml"))
                .SelectMany(e => e.Variants.Concat(e.Outcomes.Select(o => o.Script))).SelectMany(s => s.Lines).Select(l => l.Who).Distinct()
                .Where(w => w != EventRoles.Narration && w != EventRoles.Result).ToList();
            Assert.GreaterOrEqual(who.Count, 7, "前提: 話す人を集められている");
            CollectionAssert.IsSubsetOf(who, EventNovelView.WhoColors);
            Open(1600, 900, new PresentedEvent { Id = "x", Lines = who.Select(w => Line(w, "名前", "はい。")).ToList() });
            var colors = new Dictionary<string, UnityEngine.Color>();
            foreach (var w in who)
            {
                var c = _speaker.resolvedStyle.color;
                Assert.GreaterOrEqual(Contrast(c), 4.5f, w + " の色が薄い");
                Assert.Greater(UnityEngine.Mathf.Max(c.r, c.g, c.b) - UnityEngine.Mathf.Min(c.r, c.g, c.b), 0.2f, w + " に色が付いていない");
                colors[w] = c;
                _view.Advance();
                _panel.Layout();
            }
            var six = new[] { EventRoles.TeamManager, EventRoles.Captain, EventRoles.Manager, EventRoles.Player, EventRoles.Scout, EventRoles.Principal };
            Assert.AreEqual(6, six.Select(w => colors[w]).Distinct().Count(), "同じ色の人がいる");
            foreach (var hex in new[] { TalkColors.Person, TalkColors.Number, TalkColors.Place })
            {
                Assert.IsTrue(UnityEngine.ColorUtility.TryParseHtmlString(hex, out var c));
                Assert.GreaterOrEqual(Contrast(c), 4.5f, hex + " が薄い");
            }
        }

        /// <summary>大事な言葉に色の印が入り、色の無い文はそのまま。印は文字として出ない（幅が増えない）。</summary>
        [Test]
        public void ImportantWords_ArePainted()
        {
            var values = new Dictionary<string, string> { ["player"] = "大川　迅", ["count"] = "12" };
            var painted = TalkColors.Paint(EventTalkWords.Split("{player}くん、{count}名です。", values));
            Assert.AreEqual("<color=#1F6FC4>大川　迅</color>くん、<color=#D1410C>12名</color>です。", painted);
            Assert.IsNull(TalkColors.Paint(EventTalkWords.Split("はい。", values)), "色の無い文は印を入れない");
            StringAssert.Contains("<noparse>", TalkColors.Paint(EventTalkWords.Split("{player}です。", new Dictionary<string, string> { ["player"] = "<b>太郎" })));

            const string plain = "大川　迅くん、12名です。";
            Open(1600, 900, new PresentedEvent { Id = "x", Lines = new[] { new PresentedLine { Who = "captain", Name = "主将", Say = plain, Painted = painted } } });
            Assert.AreEqual(painted, _say.text);
            _say.style.alignSelf = Align.FlexStart;   // 横いっぱいに広げず、文字の幅そのものにする
            _panel.Layout();
            var width = _say.worldBound.width;
            Assert.Greater(width, 100f);
            _say.text = plain;
            _panel.Layout();
            Assert.AreEqual(_say.worldBound.width, width, 1f, "色の印が文字として出ている");
        }

        /// <summary>本物の会話の表から作った行には、色の印が付いている。印を外すと元の文と同じ。</summary>
        [Test]
        public void RealTalk_ComesPainted()
        {
            Assert.IsTrue(EventService.PushChoiceEvent("skipping_practice", 0.0));
            var lines = EventService.Peek().Lines;
            Assert.IsTrue(lines.Any(l => l.Painted != null && l.Painted.Contains("<color=" + TalkColors.Person + ">")), "選手の名前に色が付いていない");
            foreach (var l in lines.Where(l => l.Painted != null)) Assert.AreEqual(l.Say, Regex.Replace(l.Painted, "</?color[^>]*>", ""));
        }

        /// <summary>選択肢がいちばん多い会話（スカウトの分野）でも、低くなった舞台に全部収まる。</summary>
        [TestCase(1600, 900)]
        [TestCase(1518, 949)]
        public void TheMostChoices_FitOnTheStage(int w, int h)
        {
            var labels = KokoSim.Engine.Season.ScoutPitch.FieldChoices.Select(f => f.Label).ToList();
            Assert.GreaterOrEqual(labels.Count, 4, "前提: 選択肢が多い");
            Open(w, h, new PresentedEvent
            {
                Id = "x",
                Lines = new[] { Line("team_manager", "マネージャー", "どの分野を重点的に見ますか？") },
                Menu = labels.Select((l, i) => new PresentedMenuItem { Value = i, Label = l }).ToList(),
            });
            var stage = _panel.Content.Q(className: "ev__stage").worldBound;
            var buttons = _panel.Content.Q("ev-choices").Query(className: "choice-btn").ToList();
            Assert.AreEqual(labels.Count, buttons.Count);
            foreach (var b in buttons)
                Assert.IsTrue(b.worldBound.yMin >= stage.yMin && b.worldBound.yMax <= stage.yMax, "選択肢が舞台からはみ出す " + b.worldBound + " / " + stage);
        }
    }
}
