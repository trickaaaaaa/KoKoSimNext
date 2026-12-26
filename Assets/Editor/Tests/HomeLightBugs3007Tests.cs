using System.Linq;
using System.Reflection;
using KokoSim.Engine.Core;
using KokoSim.Engine.Players;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Unity.Home;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>ホームの軽いバグ5件のまとめ（#3007）。大会明けの調子の波は EarlyLossPracticeWeekTests と同じ作り。</summary>
    public class HomeLightBugs3007Tests
    {
        [SetUp]
        public void NewGame()
        {
            SaveGameIO.ResetForNewGame();
            EventService.Clear();
            HomeState.Reset();
        }

        [TearDown]
        public void Cleanup() { EventService.Clear(); HomeState.Reset(); SaveGameIO.ResetForNewGame(); }

        // ---- 1. 体験版 ----
        [TestCase(TournamentKind.Summer, true, true)]
        [TestCase(TournamentKind.SummerKoshien, true, true)]
        [TestCase(TournamentKind.Autumn, true, false)]
        [TestCase(TournamentKind.Regional, true, false)]
        [TestCase(TournamentKind.Summer, false, false)]
        public void SummerOngoing_CountsOnlySummerTournaments(TournamentKind kind, bool inTournament, bool expected)
            => Assert.AreEqual(expected, DemoGate.SummerOngoingFor(inTournament, kind, false));

        [Test]
        public void SummerOngoing_CountsSpectatedKoshien()
            => Assert.IsTrue(DemoGate.SummerOngoingFor(false, TournamentKind.Autumn, true));

        [Test]
        public void HaltRepeat_StopsOnlyFromTheSecondWeekStepAndNotInTournament()
        {
            Assert.IsFalse(DemoGate.HaltRepeat(0, false, true), "1歩目は入口の判定が見る");
            Assert.IsTrue(DemoGate.HaltRepeat(1, false, true));
            Assert.IsFalse(DemoGate.HaltRepeat(1, true, true), "大会中の日送りは週を進めない");
            Assert.IsFalse(DemoGate.HaltRepeat(3, false, false), "区切りの前なら止めない");
        }

        // ---- 2. 試合日 ----
        [Test]
        public void MatchDay_ReadsPendingEventsFirst()
        {
            Assert.AreEqual(MatchDayFollowUpStep.Event, MatchDayFollowUp.Decide(true, true));
            Assert.AreEqual(MatchDayFollowUpStep.MatchDialog, MatchDayFollowUp.Decide(true, false));
            Assert.AreEqual(MatchDayFollowUpStep.None, MatchDayFollowUp.Decide(false, true));
        }

        // ---- 3. ロード後の通知欄 ----
        [Test]
        public void FreshHomeState_HasEmptyFeed_AndNewGameAddsTheStartLine()
        {
            Assert.AreEqual(0, HomeState.Current.BuildView().Feed.Count, "ロード直後に起きていない出来事が出ている");
            HomeState.Current.PushNewTeamStartedFeed();
            Assert.AreEqual(1, HomeState.Current.BuildView().Feed.Count);
        }

        // ---- 4. 調子の波 ----
        [Test]
        public void WrapUpWeekForm_DiffersFromOpeningWeekForm()
        {
            var week = TournamentDate.OpeningWeek(TournamentEntry.Schedule, new SeasonCalendar(), TournamentKind.SpringRegional);
            GameClock.Restore(new SaveState { Week = week, YearIndex = 1 });
            var roster = RosterService.Active.ToList();
            var run = typeof(HomeState).GetMethod("RunFormWeek", BindingFlags.Instance | BindingFlags.NonPublic);
            foreach (var p in roster) p.ConditionValue = 0.5;
            run.Invoke(HomeState.Current, null);   // 開幕週（日=0）の波
            var opening = roster.Select(p => p.ConditionValue).ToList();

            foreach (var p in roster) p.ConditionValue = 0.5;
            // 大会明けの1週ぶんの後始末と同じ並び: 時計を進めてから波を引く＝開幕週とは別の種。
            GameClock.Advance();
            run.Invoke(HomeState.Current, null);
            var next = roster.Select(p => p.ConditionValue).ToList();

            CollectionAssert.AreNotEqual(opening, next, "週が違うのに調子の揺れが同じ");
        }

        // ---- 5. 見えない能力の伸び ----
        private static void FillWeek()
        {
            EventService.BeginWeek();
            var p = RosterService.Active.First();
            for (var i = 0; i < 3; i++) EventService.Push("injury_occurred", p.Name, null, p.Id + i);
        }

        private static GrowthNotice Awakening(params AbilityGain[] gains)
            => new GrowthNotice(RosterService.Active.First(), GrowthEventType.Awakening, gains[0].Ability)
            { Domain = GrowthDomain.Batting, Gains = gains };

        private static void Push(GrowthNotice n)
            => typeof(HomeState).GetMethod("PushGrowthEvent", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, new object[] { n, new GrowthEventCoefficients() });

        [Test]
        public void AwakeningWithHiddenGain_IsNotDroppedByTheWeeklyCap()
        {
            FillWeek();
            var before = EventService.Pending.Count;
            Assume.That(before, Is.EqualTo(3));
            Push(Awakening(new AbilityGain(AbilityKind.Discipline, 5)));
            Assert.AreEqual(before + 1, EventService.Pending.Count, "見えない能力の言葉つきの会話が上限で落ちた");
        }

        [Test]
        public void AwakeningWithoutHiddenGain_StillObeysTheCap()
        {
            FillWeek();
            Assume.That(EventService.Pending.Count, Is.EqualTo(3));
            Push(Awakening(new AbilityGain(AbilityKind.Contact, 4)));
            Assert.AreEqual(3, EventService.Pending.Count);
        }
    }
}
