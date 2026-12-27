using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Players;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Unity.Home;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 大会を7日未満で負けても、暦が進んだ週数だけ練習・怪我の回復が回る（issue #2504）。直す前は1〜6日で負けると
    /// 暦だけ1週進み、故障者の残り週が減らなかった。続く大会が無い春季地区大会で確かめる（後始末が次の大会へ連鎖しない）。
    /// </summary>
    public class EarlyLossPracticeWeekTests
    {
        private const int InjuryWeeks = 20;   // 3週ぶん減っても段階が変わらない長さ

        [SetUp]
        public void NewGame()
        {
            SaveGameIO.ResetForNewGame();
            // 母種は新規ゲームのたびに時計から引かれる。固定しないと、明けの週に成長イベントの覚醒（調子 +0.15）が
            // 当たった回だけ、調子の波の比較が偶然赤くなる。
            GameSeed.Reset(3007UL);
            EventService.Clear();
            GameClock.Restore(new SaveState
            {
                Week = TournamentDate.OpeningWeek(TournamentEntry.Schedule, new SeasonCalendar(), TournamentKind.SpringRegional),
                YearIndex = 1,
            });
        }

        [TearDown]
        public void Cleanup() { EventService.Clear(); SaveGameIO.ResetForNewGame(); }

        private static void EnterTournament()
        {
            var manager = NationService.ManagerSchool();
            var field = new List<School> { manager };
            field.AddRange(NationService.PrefectureSchools.Where(s => s.Id != manager.Id).Take(7));
            var runner = new TournamentRunner(field, manager, new NationCoefficients(), new Xoshiro256Random(42),
                TournamentEntry.Schedule, "春季地区大会");
            GameSession.Current.EnterTournament(TournamentKind.SpringRegional, "春季地区大会", runner, field);
        }

        /// <summary>この日に負けた状態にする（GameSession.ExitTournamentIfFinished が残すのと同じ控え）。</summary>
        private static void LoseToday()
        {
            var gs = GameSession.Current;
            Set(gs, "PendingTournamentWrapUp",
                new TournamentWrapUp(gs.Title, gs.TournamentDay, false, gs.Kind) { LastDay = gs.TournamentDay });
            Set(gs, "Mode", GameMode.Normal);
            Set(gs, "Runner", null);
        }

        private static void Set(GameSession gs, string property, object value)
            => typeof(GameSession).GetProperty(property).GetSetMethod(true).Invoke(gs, new[] { value });

        [TestCase(1)]
        [TestCase(3)]
        [TestCase(6)]
        [TestCase(7)]
        [TestCase(10)]
        [TestCase(14)]
        public void InjuredPlayer_RecoversOneWeek_PerAdvancedWeek(int lostOnDay)
        {
            var injured = RosterService.Active.First(p => p.Grade <= 2);
            injured.Injury = InjurySeverity.Severe;
            injured.InjuryWeeksRemaining = InjuryWeeks;
            var startWeek = GameClock.Week;
            EnterTournament();

            for (var d = 0; d < lostOnDay; d++) HomeState.Current.AdvanceDay();
            Assert.AreEqual(lostOnDay, GameSession.Current.TournamentDay);
            Assert.AreEqual(startWeek, GameClock.Week, "大会中は週が進まない");
            LoseToday();
            HomeState.Current.DismissResult();

            var advanced = GameClock.Week - startWeek;
            Assert.GreaterOrEqual(advanced, 1, "大会明けに暦が進んでいない");
            Assert.AreEqual(advanced, InjuryWeeks - injured.InjuryWeeksRemaining, "暦が進んだ週数と、怪我が回復した週数がずれている");
        }

        /// <summary>報告の症状そのもの: 3日目に負けると暦は1週進み、故障者の残り週も1減る。</summary>
        [Test]
        public void LosingOnDayThree_TakesExactlyOneWeekOffTheInjury()
        {
            var injured = RosterService.Active.First(p => p.Grade <= 2);
            injured.Injury = InjurySeverity.Severe;
            injured.InjuryWeeksRemaining = InjuryWeeks;
            var startWeek = GameClock.Week;
            EnterTournament();

            for (var d = 0; d < 3; d++) HomeState.Current.AdvanceDay();
            Assert.AreEqual(InjuryWeeks, injured.InjuryWeeksRemaining, "大会中の3日間では練習週は回らない");
            LoseToday();
            HomeState.Current.DismissResult();

            Assert.AreEqual(startWeek + 1, GameClock.Week);
            Assert.AreEqual(InjuryWeeks - 1, injured.InjuryWeeksRemaining);
        }

        private static List<double> FormAfterRunFormWeekAt(int week, int dayZeroSeed = 0)
        {
            var roster = RosterService.Active.ToList();
            foreach (var q in roster) q.ConditionValue = 0.5;
            GameClock.Restore(new SaveState { Week = week, YearIndex = 1 });
            typeof(HomeState).GetMethod("RunFormWeek", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Invoke(HomeState.Current, null);
            return roster.Select(q => q.ConditionValue).ToList();
        }

        /// <summary>
        /// 3日目に負けた明けの1週で足される調子の波は、開幕週のそれと別の種で、暦の1週につきちょうど1回（#3007）。
        /// 直す前は時計を進める前に引いたので開幕週と全員同じ値になり、最後の週の波は引かれなかった。
        /// </summary>
        [Test]
        public void LosingOnDayThree_FormWaveIsOnceAndDiffersFromOpeningWeek()
        {
            var openingWeek = GameClock.Week;
            var opening = FormAfterRunFormWeekAt(openingWeek);                 // 開幕週で足される波
            var expectedNext = FormAfterRunFormWeekAt(openingWeek + 1);        // 明けの週に1回だけ引いた波

            GameClock.Restore(new SaveState { Week = openingWeek, YearIndex = 1 });
            var roster = RosterService.Active.ToList();
            foreach (var q in roster) q.ConditionValue = 0.5;
            EnterTournament();
            for (var d = 0; d < 3; d++) HomeState.Current.AdvanceDay();
            foreach (var q in roster) q.ConditionValue = 0.5;   // 大会中は動かない前提を外し、明けの1週だけを測る
            LoseToday();
            HomeState.Current.DismissResult();
            Assert.AreEqual(openingWeek + 1, GameClock.Week);
            var actual = roster.Select(q => q.ConditionValue).ToList();

            CollectionAssert.AreNotEqual(opening, actual, "開幕週とまったく同じ揺れが足されている");
            CollectionAssert.AreEqual(expectedNext, actual, "明けの週の波が、その週に1回だけ引いた波と一致しない");
        }
    }
}
