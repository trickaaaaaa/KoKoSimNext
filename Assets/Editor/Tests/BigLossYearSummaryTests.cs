using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Career;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season.Events;
using KokoSim.Unity.Home;
using KokoSim.Unity.Shell;
using NUnit.Framework;
using UnityEditor;
using UnityEngine.UIElements;

namespace KokoSim.EditorTests
{
    /// <summary>大敗からの学び（大敗した次の週に、その試合の話をする）と、年度のまとめの画面（設計書04 §1.1b・issue #3571）。</summary>
    public class BigLossYearSummaryTests
    {
        private const string Uxml = "Assets/UI/Components/YearSummary.uxml";
        private UiPanelForTest _panel;

        [TearDown]
        public void TearDown()
        {
            _panel?.Dispose();
            _panel = null;
            SaveGameIO.ResetForNewGame();
        }

        /// <summary>その年の抽選に当たる（外れる）母種。</summary>
        private static ulong Seed(bool lucky)
        {
            for (ulong seed = 1; ; seed++)
                if (MathUtil.Chance(new ManagerGrowthCoefficients().BigLossProb, new Xoshiro256Random(seed ^ (YearStreams.ManagerBigLoss ^ 1UL))) == lucky) return seed;
        }

        private static void Start(bool lucky, int week = 10)
        {
            SaveGameIO.StartNewSchool("舞鶴", NationService.DefaultPrefectureId, null, Seed(lucky));
            GameClock.Restore(new SaveState { YearIndex = 1, Week = week });
            EventService.Clear();
            ManagerService.EnsureYearStart();
        }

        private static BigLossStory Story(string game = "練習試合、湘南高校に1−12", CoachingArea area = CoachingArea.Pitching, string fact2 = "四死球が6つです。", string voice = "次は抑えます。")
            => new BigLossStory { Area = area, Game = game, Fact1 = "被安打が14本でした。", Fact2 = fact2, Voice = voice };

        private static BigLossStory Waiting => SaveGameIO.Capture().ManagerYear.PendingBigLoss;

        private static PresentedEvent Told => EventService.Pending.SingleOrDefault(e => e.Id.StartsWith("mgr_big_loss_"));

        private static double[] Skills => ManagerYearLog.Snapshot(ManagerService.Manager).Take(5).ToArray();

        /// <summary>本物の練習試合で大敗する→次の週の会話が、その試合の記録どおり。上がるのはその分野だけで、部費の話は混ざらない。</summary>
        [Test]
        public void ARealBlowout_IsTalkedAboutTheNextWeek_WithItsOwnFacts()
        {
            Start(lucky: true);
            foreach (var p in RosterService.Roster)
                foreach (var k in KokoSim.Engine.Season.AbilityKinds.All) p.SetLevel(k, 1);
            var g = GameSession.Current;
            GameResult played = null;
            School opponent = null;
            var away = false;
            foreach (var s in NationService.PrefectureSchools.Where(s => s.Id != NationService.ManagerSchoolId).ToList())
            {
                ManagerService.Practice.Restore(null);
                g.EnterPracticeMatchFlow(s, ManagerService.AbsoluteWeek);
                var o = g.BeginPracticeMatch();
                if (o?.Live == null) { g.ClearPracticeMatchFlow(); continue; }
                away = o.Live.ManagerIsAway;
                played = o.Live.Progression.FinishRemaining();
                opponent = s;
                g.CompletePracticeMatch(played);
                g.ClearPracticeMatchFlow();
                break;
            }
            Assert.IsNotNull(played, "前提: 練習試合ができた");
            var own = away ? played.AwayRuns : played.HomeRuns;
            var theirs = away ? played.HomeRuns : played.AwayRuns;
            Assert.GreaterOrEqual(theirs - own, 7, "前提: 大敗した");
            var story = Waiting;
            Assert.IsNotNull(story, "大敗の話が控えられていない");
            Assert.AreEqual($"練習試合、{SchoolNames.Full(opponent.Name)}に{own}−{theirs}", story.Game);
            Assert.IsNull(Told, "その週のうちには出さない");

            EventService.Clear();
            var before = Skills;
            HomeState.Current.AdvanceWeek();

            var told = Told;
            Assert.IsNotNull(told, "次の週に会話が出ない");
            Assert.AreEqual(ManagerGrowthText.BigLossEventId(story.Area), told.Id);
            Assert.IsTrue(told.Lines.Any(l => l.Say.Contains(story.Game)), "どの試合かを言っていない");
            Assert.IsTrue(told.Lines.Any(l => l.Say == story.Fact1), "試合の記録を言っていない");
            Assert.IsTrue(told.Lines.All(l => l.Say.Length > 0 && !l.Say.Contains("{")), "空の行・差し込みの残りがある");
            var label = new[] { "打撃指導", "投手指導", "守備指導" }[(int)story.Area];
            Assert.AreEqual(label + "が ＋3 上がった！", told.Lines.Last().Say, "結果の行は、上がった指導力だけ");
            var moved = Skills.Zip(before, (a, b) => a - b).ToArray();
            for (var i = 0; i < 5; i++) Assert.AreEqual(i == (int)story.Area ? 3.0 : 0.0, moved[i], 1e-9, "動いた分野 " + i);
            Assert.IsNull(Waiting, "一度話したら終わり");
        }

        /// <summary>年に1回だけ・最初の大敗で1回だけ引く（外れた年は、そのあと何度大敗しても出ない）。</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void OnlyTheFirstBlowoutOfTheYearIsDrawn(bool lucky)
        {
            Start(lucky);
            ManagerService.RecordMatchForGrowth(null, null);
            Assert.IsNull(Waiting, "大敗でなければ控えない");
            ManagerService.RecordMatchForGrowth(null, Story("1試合目"));
            ManagerService.RecordMatchForGrowth(null, Story("2試合目"));
            Assert.AreEqual(lucky ? "1試合目" : null, Waiting?.Game);
            HomeState.Current.AdvanceWeek();
            Assert.AreEqual(lucky, Told != null);
            EventService.Clear();
            ManagerService.RecordMatchForGrowth(null, Story("3試合目"));
            Assert.IsNull(Waiting, "同じ年に2回目は無い");
        }

        /// <summary>言えることが無い行（2つ目の報告・選手の一言）は、空の吹き出しにせず出さない。</summary>
        [Test]
        public void LinesWithNothingToSay_AreLeftOut()
        {
            Start(lucky: true);
            ManagerService.RecordMatchForGrowth(null, Story());
            HomeState.Current.AdvanceWeek();
            var full = Told.Lines.Count;
            Start(lucky: true);
            ManagerService.RecordMatchForGrowth(null, Story(fact2: "", voice: ""));
            HomeState.Current.AdvanceWeek();
            Assert.AreEqual(full - 2, Told.Lines.Count);
            Assert.IsTrue(Told.Lines.All(l => l.Say.Length > 0));
        }

        /// <summary>控えてある話は、セーブして読み直しても次の週に出る。</summary>
        [Test]
        public void TheStorySurvivesASave()
        {
            Start(lucky: true);
            ManagerService.RecordMatchForGrowth(null, Story());
            Assert.IsTrue(SaveCodec.TryDeserialize(SaveCodec.Serialize(SaveGameIO.Capture()), out var back, out var err), err);
            SaveGameIO.Restore(back);
            EventService.Clear();
            HomeState.Current.AdvanceWeek();
            Assert.IsTrue(Told.Lines.Any(l => l.Say.Contains("湘南高校に1−12")));
        }

        // ===== 年度のまとめ =====

        /// <summary>本物の年度替わり: まとめが1回立ち、数字は実際の部費・能力と同じ。見終えるまでセーブできない。</summary>
        [Test]
        public void TheYearEnd_RaisesTheSummary_WithTheRealNumbers()
        {
            Start(lucky: true, week: 44);
            var start = ManagerYearLog.Snapshot(ManagerService.Manager);
            var funds = 0.0;
            ManagerService.RecordMatchForGrowth(null, Story());
            for (var i = 0; i < 10 && !YearSummaryService.Pending; i++)
            {
                EventService.Clear();
                ContractRenewalService.Clear();
                funds = ManagerService.Manager.Funds;   // 年度の途中のイベントでも動くので、総括の週の直前の額と比べる
                HomeState.Current.AdvanceWeek();
            }
            Assert.IsTrue(YearSummaryService.Pending, "年度末にまとめが立たない");
            var v = YearSummaryService.View;
            var now = ManagerYearLog.Snapshot(ManagerService.Manager);
            for (var i = 0; i < 6; i++)
            {
                Assert.AreEqual(start[i], v.Skills[i].Before, 0.51, v.Skills[i].Name + "の始め");
                Assert.AreEqual(now[i], v.Skills[i].After, 0.51, v.Skills[i].Name + "の終わり");
            }
            CollectionAssert.Contains(v.Skills[1].Marks, "大敗からの学び +3");
            Assert.IsTrue(v.Skills.Where((_, i) => i != 1).All(s => !s.Marks.Any(m => m.StartsWith("大敗"))));
            Assert.AreEqual(funds, v.FundsBefore, 1.0);
            Assert.AreEqual(ManagerService.Manager.Funds, v.FundsAfter, 1.0);
            Assert.AreEqual(v.FundsAfter - v.FundsBefore, v.Money.Sum(m => m.Amount), "内訳を足すと、動いた部費になる");

            EventService.Clear();
            ManagerTransferService.Clear();
            Assert.IsNotNull(SaveGameIO.SaveDisabledReason());
            YearSummaryService.Clear();
            Assert.IsEmpty(SaveGameIO.Capture().ManagerYear.Marks, "次の年度へ持ち越さない");
        }

        private static YearSummaryView Build(double[] start, YearSettlement s, params ManagerYearMark[] marks)
            => YearSummaryService.Build(2028, new ManagerYearLog { Start = start, Marks = marks.ToList() }, new Manager
            {
                CoachingBatting = 52, CoachingPitching = 61, CoachingDefense = 47, TacticalSense = 58, TalentEye = 44, Fame = 63,
            }, s);

        private static readonly double[] YearStart = { 45, 50, 44, 40, 38, 66 };

        /// <summary>払いきれずに0で止まった年も、内訳は実際に払えた額で合う。</summary>
        [Test]
        public void AYearThatRanOutOfMoney_StillAddsUp()
        {
            var v = Build(YearStart, new YearSettlement { Before = 10, After = 0, SchoolBudget = 120, Investment = 40, Boosters = 30.4, Camps = 260, Contracts = 100 });
            Assert.AreEqual(-10, v.Money.Sum(m => m.Amount));
            Assert.IsTrue(v.Money.Where(m => m.Name == "合宿" || m.Name == "年契約").All(m => m.Amount < 0), "出るお金が増えたように見せない");
            Assert.AreEqual(120, v.Money.Single(m => m.Name == "学校予算").Amount, "入ったお金は変えない");
        }

        private static YearSettlement Rich => new YearSettlement
        {
            Before = 1234, After = 2071, SchoolBudget = 320, Investment = 100, Boosters = 252, KoshienBonus = 300, TitleBonus = 500, Prize = 185,
            Camps = 420, Contracts = 400,
        };

        private static readonly ManagerYearMark[] AllMarks =
        {
            new ManagerYearMark(ManagerGrowthEventType.LessonFromBigLoss, new ManagerSkillChange(0, 3, 0, 0, 0)),
            new ManagerYearMark(ManagerGrowthEventType.CoachingSeminar, new ManagerSkillChange(0, 4, 0, 0, 0)),
            new ManagerYearMark(ManagerGrowthEventType.MentorCoach, new ManagerSkillChange(1, 1, 1, 1, 1)),
            new ManagerYearMark(ManagerGrowthEventType.KoshienExperience, new ManagerSkillChange(0, 0, 0, 6, 0)),
            new ManagerYearMark(ManagerGrowthEventType.FamousRivalLesson, new ManagerSkillChange(0, 0, 0, 3, 0)),
            new ManagerYearMark(ManagerGrowthEventType.ProObVisit, new ManagerSkillChange(0, 0, 0, 1, 2)),
        };

        private YearSummaryPage Open(YearSummaryView v, System.Action onClosed = null)
        {
            typeof(YearSummaryService).GetProperty(nameof(YearSummaryService.View)).GetSetMethod(true).Invoke(null, new object[] { v });
            _panel = new UiPanelForTest(Uxml, 1600, 900);
            var page = new YearSummaryPage(_panel.Content, onClosed);
            Assert.IsTrue(page.OpenIfPending());
            _panel.Layout();
            return page;
        }

        /// <summary>何もかも起きた年でも、1画面に収まって文字が欠けない。</summary>
        [Test]
        public void TheFullestYear_FitsOnOneScreen()
        {
            Open(Build(YearStart, Rich, AllMarks));
            Assert.AreEqual(6, _panel.Content.Query(className: "ys-skill").ToList().Count);
            Assert.AreEqual(8, _panel.Content.Query(className: "ys-money__row").ToList().Count);
            var ok = _panel.Content.Q<Button>("ys-ok").worldBound;
            Assert.IsTrue(ok.yMax <= 890f && ok.xMax <= 1580f, "ボタンが画面の外 " + ok);
            foreach (var l in _panel.Content.Query<Label>().ToList().Where(l => l.text.Length > 0 && !l.ClassListContains("grade")))
            {
                Assert.GreaterOrEqual(l.worldBound.width + 0.6f, UiPanelForTest.NeededWidth(l), l.text + " が欠ける");
                var card = l.parent;
                while (card != null && !card.ClassListContains("ys-card")) card = card.parent;
                if (card == null) continue;
                Assert.IsTrue(l.worldBound.xMax <= card.worldBound.xMax + 0.5f && l.worldBound.yMax <= card.worldBound.yMax + 0.5f, l.text + " が紙からはみ出す " + l.worldBound);
            }
            // 増えた分の棒と数字は、紙と見分けられる色で出る（.sbk は芝の緑を白に読み替える）
            var change = _panel.Content.Q<Label>(className: "ys-skill__change").resolvedStyle.color;
            var got = _panel.Content.Q(className: "ys-bar__got").resolvedStyle;
            Assert.IsTrue(change.g > change.r + 0.1f && change.grayscale < 0.6f, "増えた数字の色 " + change);
            Assert.AreEqual(change, got.backgroundColor, "棒と数字は同じ色");
            Assert.Greater(got.width, 5f);
            // 札が行の高さを越えて、上下の行へ重ならない
            foreach (var row in _panel.Content.Query(className: "ys-skill").ToList())
                foreach (var m in row.Query(className: "ys-mark").ToList())
                    Assert.IsTrue(m.worldBound.yMin >= row.worldBound.yMin - 0.5f && m.worldBound.yMax <= row.worldBound.yMax + 0.5f, "札が行からはみ出す");
        }

        /// <summary>イベントの無かった年も出る（札は無く、減った名声は減ったと出る）。「次へ」で1回だけ閉じる。</summary>
        [Test]
        public void AQuietYear_ShowsNoMarks_AndClosesOnce()
        {
            var closed = 0;
            Open(Build(YearStart, Rich), () => closed++);
            Assert.IsEmpty(_panel.Content.Query(className: "ys-mark").ToList());
            var fame = _panel.Content.Query(className: "ys-skill").ToList()[5].Q<Label>(className: "ys-skill__change");
            Assert.AreEqual("-3", fame.text);
            Assert.IsTrue(fame.ClassListContains("ys-skill__change--down"));
            var invoke = typeof(Clickable).GetMethod("Invoke", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var ok = _panel.Content.Q<Button>("ys-ok");
            invoke.Invoke(ok.clickable, new object[] { null });
            invoke.Invoke(ok.clickable, new object[] { null });
            Assert.AreEqual(1, closed);
            Assert.IsFalse(YearSummaryService.Pending);
        }
    }
}
