using System.Linq;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using KokoSim.Unity.Home;
using KokoSim.Unity.Shell;
using KokoSim.Unity.Training;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 期間つきの練習効率の補正が、言われた週数ぶんちょうど効く（issue #2494）。本物の週送り
    /// （<see cref="HomeState.AdvanceWeek"/>）を通し、イベントの発火で足した補正と、週送りの後に選択肢で足した補正の両方を見る。
    /// </summary>
    public class TrainingBoostTickOrderTests
    {
        private const string Source = "test-2494";

        [SetUp]
        public void NewGame()
        {
            SaveGameIO.StartNewSchool("舞鶴", NationService.DefaultPrefectureId, null, 42UL);
            EventService.Clear();
            TrainingBoostService.Clear();
        }

        [TearDown]
        public void Cleanup() { EventService.Clear(); TrainingBoostService.Clear(); SaveGameIO.ResetForNewGame(); }

        private static int WeeksLeft() => TrainingBoostService.Active.Where(b => b.Source == Source).Sum(b => b.WeeksLeft);

        /// <summary>週送りの後に足した補正（選択肢つきイベントの経路）は、N回の練習に効いて消える。</summary>
        [TestCase(1)]
        [TestCase(4)]
        public void BoostAddedAfterTheWeek_CountsDownOncePerPractice(int weeks)
        {
            HomeState.Current.AdvanceWeek();
            TrainingBoostService.Add(Source, 0.85, weeks, 0);
            for (var i = 0; i < weeks; i++)
            {
                Assert.AreEqual(weeks - i, WeeksLeft(), $"{i + 1}回目の練習の前");
                HomeState.Current.AdvanceWeek();
            }
            Assert.AreEqual(0, WeeksLeft(), "効き終わった補正が残っている");
        }

        /// <summary>週送りの中（イベントの発火）で足された補正は、その週送りでは減らない＝次の練習からN回効く。</summary>
        [Test]
        public void BoostAddedByAnEventDuringTheWeek_IsNotShortened()
        {
            var fired = false;
            // 発火で補正が付くまで週を送る（events.yaml の本物の補正つきイベント）。付いた週の残りが、言われた週数のまま
            for (var i = 0; i < 40 && !fired && !GameSession.Current.InTournament; i++)
            {
                var before = TrainingBoostService.Active.Count;
                HomeState.Current.AdvanceWeek();
                EventService.Clear();
                if (TrainingBoostService.Active.Count <= before) continue;
                var added = TrainingBoostService.Active[TrainingBoostService.Active.Count - 1];
                var ev = EventService.Scheduler.Find(added.Source);
                Assert.IsNotNull(ev, "前提: 由来のイベントが表にある（" + added.Source + "）");
                Assert.AreEqual(ExpectedWeeks(ev), added.WeeksLeft, added.Source + ": 発火した週送りで1週短くなった");
                fired = true;
            }
            Assume.That(fired, "前提: 40週のうちに補正つきのイベントが発火する");
        }

        private static int ExpectedWeeks(KokoSim.Engine.Season.Events.GameEvent ev)
            => ev.EffectGiven(ManagerService.Facilities.LevelOf).TrainingWeeks;

        // ---- 練習画面の伸びの見込み（issue #2533） ----

        private static double Progress(DevelopingPlayer p, AbilityKind k)
        {
            var req = new TrainingCoefficients().RequiredExp(AbilityScale.Phys(p.Level(k)));
            return p.Level(k) + (req > 0 ? p.Exp(k) / req : 0.0);
        }

        /// <summary>見込みは、補正が効いている週の実際の伸びと一致する。全体向け（PlayerId=0）と本人向けの両方。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void Preview_MatchesTheActualGain_WhileABoostIsActive(bool onlyThisPlayer)
        {
            var state = new TrainingPlanState();
            state.SelectPlayer(0);
            var p = RosterService.Active[0];
            TrainingBoostService.Add(Source, 1.5, 3, onlyThisPlayer ? p.Id : 0);

            // キレは球種ごとの分も合わせた値＝ここでは比べない（見込みの式は別のテストが見る）
            var bars = state.BuildView().SelectedGrowth.Where(g => g.Kind != AbilityKind.PitchRank).ToList();
            Assert.IsTrue(bars.Any(b => b.Amount > 0), "前提: 伸びる能力がある");
            var before = bars.ToDictionary(b => b.Kind, b => Progress(p, b.Kind));

            TrainingWeek.Apply(p, GameClock.Week, TrainingBoostService.MultiplierFor(p.Id), RosterService.Active,
                ChemistryDisplay.CurrentTrainingMultiplier());
            foreach (var b in bars)
                Assert.AreEqual(Progress(p, b.Kind) - before[b.Kind], b.Amount, 1e-9, b.AbilityJp + " の見込みが実際とずれる");
        }

        /// <summary>補正が後から付いたら、棒の満タン（取りうる最大の伸び）も引き直す＝棒が満タンに張り付かない。</summary>
        [Test]
        public void Preview_FullBarIsRecomputed_WhenABoostIsAddedLater()
        {
            var state = new TrainingPlanState();
            state.SelectPlayer(0);
            var before = state.BuildView().SelectedGrowth.ToDictionary(g => g.Kind, g => g.Fraction);
            TrainingBoostService.Add(Source, 1.5, 3, 0);
            foreach (var g in state.BuildView().SelectedGrowth)
                Assert.AreEqual(before[g.Kind], g.Fraction, 0.05, g.AbilityJp + " の棒の割合が、満タンの引き直し漏れで変わった");
        }

        /// <summary>レベルが上がる週でも、伸びの見込みは0に潰れず実際の伸びと一致する（issue #2935）。</summary>
        [Test]
        public void Preview_StaysPositive_InTheWeekALevelIsGained()
        {
            var state = new TrainingPlanState();
            state.SelectPlayer(0);
            var p = RosterService.Active[0];
            var kinds = state.BuildView().SelectedGrowth
                .Where(g => g.Kind != AbilityKind.PitchRank && g.Amount > 0 && p.Level(g.Kind) < p.Cap(g.Kind) - 1)
                .Select(g => g.Kind).ToList();
            Assume.That(kinds.Count > 0, "前提: 伸びる能力がある");
            var k = kinds[0];
            // 次のレベルの直前まで経験値を貯める（必要expは engine と同じ Phys 物差し）
            var required = new TrainingCoefficients().RequiredExp(AbilityScale.Phys(p.Level(k)));
            p.AddExp(k, required - 1 - p.Exp(k));
            var lvBefore = p.Level(k);
            var progBefore = Progress(p, k);

            var bar = new TrainingPlanState();
            bar.SelectPlayer(0);
            var amount = bar.BuildView().SelectedGrowth.First(g => g.Kind == k).Amount;

            TrainingWeek.Apply(p, GameClock.Week, TrainingBoostService.MultiplierFor(p.Id), RosterService.Active,
                ChemistryDisplay.CurrentTrainingMultiplier());
            Assert.AreEqual(lvBefore + 1, p.Level(k), "前提: この週にレベルが1上がる");
            Assert.Greater(amount, 0.0, "レベルが上がる週でも見込みは0より大きい");
            Assert.AreEqual(Progress(p, k) - progBefore, amount, 1e-9);
        }
    }
}
