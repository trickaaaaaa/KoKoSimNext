using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Unity.Home;
using KokoSim.Unity.Players;
using KokoSim.Unity.Shell;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>新入部員のお披露目（2026-12-30 オーナー決定）: 入学式の会話 → 監督のひとこと → 演出 の順と、全員を見るまで閉じないこと。</summary>
    public class FreshmanShowcaseTests
    {
        /// <summary>口説いた4人のうち2人目だけが来ない種＝来た子と候補の並びがずれても取り違えないことを見る。</summary>
        private const ulong ScoutSeed = 2UL;

        private int _closed;
        private EditorWindow _window;

        [SetUp]
        public void SetUp()
        {
            SaveGameIO.ResetForNewGame();
            EventService.Clear();
            _closed = 0;
        }

        [TearDown]
        public void TearDown()
        {
            if (_window != null) _window.Close();
            _window = null;
            LogAssert.ignoreFailingMessages = false;
            SaveGameIO.ResetForNewGame();
            EventService.Clear();
        }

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

        // ===== スカウトで来た子 =====

        /// <summary>
        /// スカウトで4人を口説いて、本物の週送りで4月を迎える。4人は候補の並びで飛び飛び・来やすい条件に固定。
        /// 約束は 4番／無し／断った（主将）／寮（寮が無いので入部した日に破れる）。
        /// </summary>
        private static List<ScoutCandidate> AprilWithScouts(bool reloadBeforeApril = false)
        {
            GameSeed.Reset(ScoutSeed);
            RosterService.Reset();
            GameClock.Restore(new SaveState { YearIndex = 1, Week = 45 });
            ManagerService.Contracts.SetLevel("scouting", 3);
            ManagerService.Manager.Fame = 100;
            Assert.IsTrue(ScoutService.BuildList(2), "前提: 候補リストが出る");
            var promises = new[] { ScoutPromiseKind.Cleanup, ScoutPromiseKind.None, ScoutPromiseKind.Captain, ScoutPromiseKind.Dorm };
            for (var i = 0; i < 4; i++)
            {
                var c = ScoutService.Current.Candidates[i * 2 + 1];
                c.Targeted = true;
                c.Visits = 9 - i;
                c.Preference = CareerPathPreference.Prestige;
                c.RivalTier = Tier.G;
                c.Promise = promises[i];
                c.Promised = i != 2 && promises[i] != ScoutPromiseKind.None;
            }
            for (var i = 0; i < 10 && GameClock.Week != 0; i++)
            {
                EventService.Clear();
                HomeState.Current.AdvanceWeek();
                if (!reloadBeforeApril || !ProspectService.HasPending) continue;
                Assert.IsTrue(SaveCodec.TryDeserialize(SaveCodec.Serialize(SaveGameIO.Capture()), out var back, out var err), err);
                SaveGameIO.Restore(back);
            }
            Assert.AreEqual(0, GameClock.Week, "前提: 4月1週に着いた");
            CollectionAssert.AreEqual(new[] { true, false, true, true },
                ScoutService.Current.Candidates.Where(c => c.Targeted).Select(c => c.Succeeded), "前提: 2人目だけが来ない");
            return ScoutService.Current.Candidates.Where(c => c.Succeeded).ToList();
        }

        /// <summary>口説き落とした子だけに印と手がかりが付き、手がかりは本人の物。3月にセーブして読み直しても同じ。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void ScoutedFreshmen_AreMarkedWithTheirOwnClues(bool reloadBeforeApril)
        {
            var won = AprilWithScouts(reloadBeforeApril);
            var rows = FreshmanShowcasePlan.Freshmen();
            CollectionAssert.AreEquivalent(won.Select(c => c.Player.Name),
                rows.Where(r => FreshmanShowcasePlan.Scouted(r) != null).Select(r => r.Name));
            Assert.Less(won.Count, rows.Count, "前提: スカウトでない1年生も居る");
            foreach (var row in rows)
            {
                var recall = FreshmanShowcasePlan.Scouted(row);
                if (recall == null) continue;
                var c = won.Single(x => x.Player.Name == row.Name);
                Assert.AreEqual(c.Visits, recall.Visits, row.Name);
                Assert.AreEqual(PrefectureNames.JapaneseOf(c.PrefectureId), recall.Hometown);
                Assert.AreEqual(ScoutModel.BlurbText(c, ScoutBlurbPhrasesProvider.Default), recall.Blurb);
                Assert.IsNotEmpty(recall.Blurb);
                Assert.AreEqual(c.Promised ? ScoutPromises.Label(c.Promise) : "", recall.Promise, "断った条件まで約束になっている");
                Assert.AreEqual(c.Promise == ScoutPromiseKind.Dorm, recall.PromiseBroken);
                if (c.Promise == ScoutPromiseKind.Cleanup) Assert.AreEqual("1年秋の大会まで", recall.PromiseNote);
                if (c.Promise == ScoutPromiseKind.Dorm) Assert.AreEqual("破った", recall.PromiseNote);
            }
        }

        /// <summary>去年スカウトで来た子（いまの2年生）や、自動で入った子には付かない。</summary>
        [Test]
        public void OnlyThisYearsRecruits_HaveARecord()
        {
            var won = AprilWithScouts();
            Assert.IsNull(ScoutService.JoinedCandidateOf(null));
            foreach (var p in RosterService.Active)
                Assert.AreEqual(p.Grade == 1 && won.Any(c => c.Player.Name == p.Name), ScoutService.JoinedCandidateOf(p) != null, p.Name);
        }

        [Test]
        public void ScoutedFreshman_ShowsTheMarkOnThePlate_AndThePromiseOnTheSheet()
        {
            AprilWithScouts();
            var root = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/Components/FreshmanShowcase.uxml").Instantiate();
            var view = new FreshmanShowcaseView(root, () => _closed++);
            Assert.IsTrue(view.Open());
            var recalls = FreshmanShowcasePlan.Freshmen().Select(FreshmanShowcasePlan.Scouted).ToList();
            view.SkipDrop();
            for (var j = 0; j < recalls.Count; j++)
            {
                var r = recalls[j];
                Assert.AreEqual(r != null, root.Q("fs-row-" + j).Q(className: "fs-scouted") != null, "名札の印");
                view.Show(j);
                Assert.AreEqual(r != null, root.Q("fs-board").Q(className: "fs-scouted") != null, "開いた場面の印");
                Run(view, FreshmanShowcasePlan.SheetAt + 0.1f);
                var sheet = root.Q("fs-sheet");
                Assert.AreEqual(r != null, sheet.Q(className: "fs-scouted") != null, "能力の紙の印");
                Assert.AreEqual(r != null ? DisplayStyle.Flex : DisplayStyle.None, sheet.Q("fs-recall").style.display.value);
                Assert.AreEqual(r?.Blurb, sheet.Q<Label>(className: "fs-from__blurb")?.text);
                Assert.AreEqual(string.IsNullOrEmpty(r?.Promise) ? null : r.Promise, sheet.Q<Label>(className: "fs-promise__v")?.text);
            }
        }

        /// <summary>いちばん長い名前・出身・寸評・約束でも、名札の印が打撃力の欄に、手がかりと約束が紙の外に、はみ出さない。</summary>
        [TestCase(1600, 900)]
        [TestCase(1518, 949)]
        public void ScoutClues_FitWithTheLongestContents(int width, int height)
        {
            AprilWithScouts();
            LogAssert.ignoreFailingMessages = true;   // 窓を出すときのエディタ側の警告は対象外
            _window = ScriptableObject.CreateInstance<EditorWindow>();
            _window.position = new Rect(20, 20, 800, 400);
            _window.ShowPopup();
            var root = new VisualElement { style = { position = Position.Absolute, width = width, height = height } };
            root.AddToClassList("ui-root");
            root.AddToClassList("sbk");
            foreach (var s in new[]
                     {
                         "Assets/UI/tokens.uss", "Assets/UI/KokoSimTheme.uss", "Assets/UI/Components/components.uss",
                         "Assets/UI/Components/scorebook.uss", "Assets/Editor/Tests/ScoutBoardTests.uss",
                     })
                root.styleSheets.Add(AssetDatabase.LoadAssetAtPath<StyleSheet>(s));
            var tree = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/Components/FreshmanShowcase.uxml").Instantiate();
            tree.style.flexGrow = 1;
            root.Add(tree);
            _window.rootVisualElement.Add(root);

            var view = new FreshmanShowcaseView(tree, () => _closed++);
            Assert.IsTrue(view.Open());
            view.SkipDrop();
            var j = FreshmanShowcasePlan.Freshmen().FindIndex(r => FreshmanShowcasePlan.Scouted(r)?.Promise.Length > 0);
            view.Show(j);
            Layout();
            Run(view, FreshmanShowcasePlan.SheetAt + 3f);
            var sheet = tree.Q("fs-sheet");
            var row = tree.Q("fs-row-" + j);
            row.Q<Label>(className: "fs-row__name").text = "小笠原　健太郎";
            sheet.Q<Label>("fs-name").text = "小笠原　健太郎";
            sheet.Q<Label>(className: "fs-from__pref").text = "神奈川県";
            sheet.Q<Label>(className: "sc-card__visits").text = "10回";
            var phrases = ScoutBlurbPhrasesProvider.Default;
            sheet.Q<Label>(className: "fs-from__blurb").text =
                phrases.Keys.SelectMany(k => phrases.Pool(k)).OrderByDescending(s => s.Length).First();
            sheet.Q<Label>(className: "fs-promise__v").text = "1年から試合に出す";
            sheet.Q<Label>(className: "fs-promise__note").text = "1年秋の大会まで";
            Layout();

            var inside = sheet.Q("fs-recall").worldBound;
            Assert.Greater(inside.width, 500f, "前提: 配置が決まっている");
            var mark = row.Q(className: "fs-scouted").worldBound;
            Assert.Greater(mark.width, 50f, "前提: 文字の幅が測れている");
            Assert.LessOrEqual(mark.xMax, row.Q(className: "fs-row__power").worldBound.xMin + 0.5f, "名札の印が打撃力の欄に重なる");
            foreach (var l in sheet.Q("fs-recall").Query<Label>().ToList())
            {
                Assert.LessOrEqual(l.worldBound.xMax, inside.xMax + 0.5f, "「" + l.text + "」が紙の外へ出る");
                var need = l.MeasureTextSize(l.text, 0, VisualElement.MeasureMode.Undefined, 0, VisualElement.MeasureMode.Undefined).x;
                Assert.LessOrEqual(need, l.contentRect.width + 1f, "「" + l.text + "」が欄に収まらない");
            }
            Assert.LessOrEqual(sheet.Q(className: "fs-from__blurb").worldBound.yMax,
                sheet.Q(className: "fs-promise").worldBound.yMin + 0.5f, "寸評と約束が重なる");
            Assert.GreaterOrEqual(sheet.Q<ScrollView>("fs-skills").worldBound.height, 50f, "特殊能力が2行も見えない");
        }

        /// <summary>予約された処理と配置計算を進める（窓の描画を待たない）。</summary>
        private void Layout()
        {
            const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var panel = _window.rootVisualElement.panel;
            var type = panel.GetType();
            var scheduler = type.GetProperty("scheduler", any)?.GetValue(panel);
            for (var i = 0; i < 4; i++)
            {
                scheduler?.GetType().GetMethod("UpdateScheduledEvents", any)?.Invoke(scheduler, null);
                type.GetMethod("ValidateLayout", any).Invoke(panel, null);
            }
        }

        /// <summary>約束のある子は、約束が出る前に次へ移っても見たことにならない（ほかの子は今まで通り）。</summary>
        [Test]
        public void LeavingBeforeThePromise_DoesNotCountAsSeen()
        {
            AprilWithScouts();
            var view = NewView();
            view.Open();
            view.SkipDrop();
            var rows = FreshmanShowcasePlan.Freshmen();
            var promised = rows.FindIndex(r => FreshmanShowcasePlan.Scouted(r)?.Promise.Length > 0);
            var plain = rows.FindIndex(r => FreshmanShowcasePlan.Scouted(r) == null);
            Assert.GreaterOrEqual(promised, 0);
            view.Show(promised);
            Run(view, 0.2f);
            view.Show(plain);
            Assert.AreEqual(0, view.SeenForTest, "約束を見ないまま見たことになった");
            Run(view, 0.2f);
            view.Show(promised);
            Assert.AreEqual(1, view.SeenForTest);
            Assert.AreEqual("Main/Roll", view.PhaseForTest, "約束のある子がもう一度開かない");
            Run(view, FreshmanShowcasePlan.SheetAt + 0.1f);
            Assert.AreEqual(2, view.SeenForTest);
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
