using System.Linq;
using System.Collections.Generic;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Unity.Home;
using KokoSim.Unity.Shell;
using NUnit.Framework;
using UnityEditor;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>主将を決める画面（設計書06 §3.10b・2026-12-30 オーナー決定「A 名簿と1人」）。</summary>
    public class CaptainPickTests
    {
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

        private CaptainPickView Open()
        {
            NewTeamService.OpenAtGameStart();
            _root = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/Components/CaptainPick.uxml").Instantiate();
            var view = new CaptainPickView(_root, NewTeamService.Confirm, () => _closed++);
            Assert.IsTrue(view.Open());
            return view;
        }

        private static void Run(CaptainPickView v, float seconds)
        {
            for (var t = 0f; t < seconds; t += 1f / 60f) v.Tick(1f / 60f);
        }

        private string Text(string name) => _root.Q<Label>(name).text;

        [Test]
        public void Open_ListsEveryCandidate_AndStartsFromTheInterimCaptain()
        {
            var view = Open();
            var candidates = NewTeamService.BuildView().Candidates;
            Assert.AreEqual(candidates.Count, _root.Query(className: "cp-row").ToList().Count);
            Assert.AreEqual(candidates.FindIndex(c => c.IsInterim), view.CurrentForTest);
            Assert.AreEqual(candidates[view.CurrentForTest].Name, Text("cp-name"));
            Assert.AreEqual("", Text("cp-retired"), "始めた日は誰も引退していない");
            Assert.AreEqual(DisplayStyle.None, _root.Q("cp-official-box").style.display.value, "誰も公式戦に出ていないのに欄が残った");
        }

        /// <summary>
        /// 選ぶだけでは決まらない。決めたら判子の場面の後に主将になり、1回だけ閉じる。
        /// 判子の途中で指名を済ませない＝済ませると、背番号決定への自動の画面送りに場面ごと飛ばされる。
        /// </summary>
        [Test]
        public void Decide_NamesTheChosenPlayer_ThenClosesOnce()
        {
            var view = Open();
            var candidates = NewTeamService.BuildView().Candidates;
            var pick = candidates.FindIndex(c => !c.IsInterim);
            view.Choose(pick);
            Assert.AreEqual(candidates[pick].Name, Text("cp-name"));
            var player = RosterService.Active[candidates[pick].ActiveIndex];
            Assert.IsFalse(player.IsCaptain, "選んだだけで主将になった");

            view.Decide();
            Assert.AreEqual(candidates[pick].Name, Text("cp-end-name"));
            view.Decide();
            view.Choose(candidates.FindIndex(c => c.IsInterim));
            Assert.AreEqual(pick, view.CurrentForTest, "判子の間に別の選手へ移れた");

            Run(view, CaptainPickView.StampAt);
            Assert.IsTrue(view.StampingForTest);
            Assert.AreEqual(0, _closed);
            Assert.IsTrue(NewTeamService.Pending, "判子の途中で指名が済んだ（次の画面へ飛ばされる）");
            Run(view, CaptainPickView.EndSec);
            Assert.AreEqual(1, _closed);
            Assert.IsTrue(player.IsCaptain);
            Assert.AreEqual(1, RosterService.Active.Count(p => p.IsCaptain));
            Assert.IsFalse(NewTeamService.Pending);
            Assert.IsFalse(view.IsOpen);
        }

        [Test]
        public void Rows_ShowTheSameWordsAsTheRight()
        {
            var view = Open();
            var candidates = NewTeamService.BuildView().Candidates;
            for (var i = 0; i < candidates.Count; i++)
            {
                view.Choose(i);
                var row = _root.Q("cp-row-" + i).Query<Label>(className: "cp-row__eff").ToList().Select(l => l.text);
                var right = _root.Query<Label>(className: "cp-effect__v").ToList().Select(l => l.text);
                CollectionAssert.AreEqual(candidates[i].Effects.Select(e => e.Word), row);
                CollectionAssert.AreEqual(row, right);
            }
        }

        [Test]
        public void RetiredLabel_CountsTheSeniors()
        {
            NewTeamService.Restore(new SaveState { NewTeamPending = true, NewTeamRetiredNames = new List<string> { "甲", "乙", "丙" }, NewTeamStartedYear = 1 });
            Assert.AreEqual("3年生 3人が引退", NewTeamService.BuildView().RetiredLabel);
        }

        /// <summary>1学年の上限13人・いちばん長い名前と言葉でも、名簿はスクロールなしで収まり、字も切れない。</summary>
        [TestCase(1600, 900)]
        [TestCase(1518, 949)]
        public void Fits_ThirteenCandidatesWithTheLongestContents(int width, int height)
        {
            NewTeamService.OpenAtGameStart();
            var people = NewTeamService.BuildView().Candidates;
            while (people.Count < 13) people.Add(people[people.Count % 5]);
            var longest = new[] { new CaptainEffect(0, "ほぼ\n変わらない"), new CaptainEffect(3, "すごく\n落ち着く"), new CaptainEffect(0, "ちょっと\nギクシャク") };
            foreach (var c in people) { c.Name = "小笠原　健太郎"; c.Effects = longest; }
            _panel = new UiPanelForTest("Assets/UI/Components/CaptainPick.uxml", width, height);
            var root = _panel.Content;
            var view = new CaptainPickView(root, _ => true, () => _closed++);
            Assert.IsTrue(view.OpenForTest(people));
            // 二刀流のいちばん長い成績（始めた日は誰も出ていないので、欄を出して同じ形の札を入れる）
            root.Q("cp-official-box").style.display = DisplayStyle.Flex;
            var official = root.Q("cp-official");
            official.Clear();
            foreach (var (k, value) in new[] { ("打率", "1.000"), ("本塁打", "30"), ("打点", "100"), ("防御率", "108.00"), ("奪三振", "300") })
            {
                var cell = new VisualElement();
                cell.AddToClassList("cp-stat");
                foreach (var (text, cls, font) in new[] { (k, "cp-stat__k", "f-body"), (value, "cp-stat__v", "f-num-bd") })
                {
                    var l = new Label(text);
                    l.AddToClassList(cls);
                    l.AddToClassList(font);
                    cell.Add(l);
                }
                official.Add(cell);
            }
            _panel.Layout();

            var rows = root.Q<ScrollView>("cp-rows");
            Assert.Greater(rows.worldBound.height, 400f, "前提: 配置が決まっている");
            Assert.AreEqual(13, rows.contentContainer.childCount);
            Assert.LessOrEqual(rows.contentContainer.worldBound.height, rows.contentViewport.worldBound.height + 0.5f, "名簿がスクロールになる");
            var paper = root.Q("cp-name").parent.parent.worldBound;
            foreach (var l in root.Q("cp-cam").Query<Label>().Where(l => l.text.Length > 0 && !l.ClassListContains("grade") && Shown(l)).ToList())
            {
                Assert.LessOrEqual(UiPanelForTest.NeededWidth(l), l.contentRect.width + 1f, "「" + l.text + "」が欄に収まらない");
                Assert.LessOrEqual(l.worldBound.xMax, paper.xMax + 0.5f, "「" + l.text + "」が画面の外へ出る");
            }
            var ok = root.Q("cp-ok").worldBound;
            Assert.LessOrEqual(ok.yMax, paper.yMax + 0.5f, "決めるボタンが切れる");
            Assert.GreaterOrEqual(root.Q("cp-skills").parent.worldBound.height, 100f, "特殊能力が2行も見えない");

            view.Decide();
            for (var i = 0; i < 60; i++) view.Tick(1f / 60f);
            _panel.Layout();
            var name = root.Q<Label>("cp-end-name");
            Assert.LessOrEqual(UiPanelForTest.NeededWidth(name), name.contentRect.width + 1f);
            Assert.GreaterOrEqual(name.worldBound.xMin, 0f, "決めた名前が画面からはみ出す");
            Assert.LessOrEqual(root.Q("cp-end-stamp").worldBound.xMax, width, "判子が画面からはみ出す");
        }

        private static bool Shown(VisualElement e)
        {
            for (; e != null; e = e.parent) if (e.resolvedStyle.display == DisplayStyle.None) return false;
            return true;
        }

        /// <summary>言葉は engine の段階から引き、強いほど段が上がる。ランクの文字は出さない。</summary>
        [Test]
        public void EffectWords_FollowTheEngineTiers()
        {
            var levels = new[] { Tier.G, Tier.F, Tier.E, Tier.D, Tier.C, Tier.B, Tier.A, Tier.S }.Select(CaptainEffectDisplay.LevelOf);
            CollectionAssert.AreEqual(new[] { 0, 1, 1, 2, 2, 3, 3, 3 }, levels);

            var strong = CaptainEffectDisplay.Of(new DevelopingPlayer { Name = "強", Grade = 2, Leadership = 95, Mental = 95 });
            Assert.AreEqual("しっかり上がる", strong[0].OneLine);
            Assert.AreEqual("すごく落ち着く", strong[1].OneLine);
            var weak = CaptainEffectDisplay.Of(new DevelopingPlayer { Name = "弱", Grade = 2, Leadership = 5, Mental = 5 });
            Assert.AreEqual("ほぼ変わらない", weak[0].OneLine);
            Assert.AreEqual("少し落ち着く", weak[1].OneLine);
            Assert.AreEqual(CaptainEffectDisplay.Heads.Length, weak.Length);
        }

        [Test]
        public void TeamStateWords_AreTheSameAsTheTopBar()
        {
            foreach (TeamStateLevel s in System.Enum.GetValues(typeof(TeamStateLevel)))
                Assert.AreEqual(ChemistryDisplay.TeamStateWord(s), CaptainEffectDisplay.TeamState(s).OneLine);
        }
    }
}
