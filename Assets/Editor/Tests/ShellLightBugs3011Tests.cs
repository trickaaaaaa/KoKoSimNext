using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Season;
using KokoSim.Engine.Season.Events;
using KokoSim.Unity.Shell;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace KokoSim.EditorTests
{
    /// <summary>Shell の軽いバグ7件のまとめ（#3011）。</summary>
    public class ShellLightBugs3011Tests
    {
        private const ulong SeedA = 0x3011UL;

        [SetUp]
        public void NewGame()
        {
            BackgroundWork.ResetForTests();
            BackgroundWork.SimulateBrowser = true;
            SaveGameIO.ResetForNewGame();
            GameSeed.Reset(SeedA);
            NationService.Reset();
            NationService.SetSchoolIdentity("検証", NationService.DefaultPrefectureId, null);
            EventService.Clear();
        }

        [TearDown]
        public void Cleanup()
        {
            BackgroundWork.SimulateBrowser = false;
            BackgroundWork.ResetForTests();
            EventService.Clear();
            SaveGameIO.ResetForNewGame();
        }

        // ---- 1. 本拠県が違えば手元の結果は使い回さない ----
        [Test]
        public void AutumnResults_AreKeyedByExcludedPrefecture()
        {
            var pref = NationService.PrefectureId;
            AutumnBackgroundSim.Start(NationService.Nation, NationService.Rosters, NationService.TournamentStats,
                new NationCoefficients(), TournamentEntry.Schedule, 1, SeasonClock.SeasonBaseYear,
                pref, SeedA, new EnemyAiBrainFactory(), collectGarbage: false);
            AutumnBackgroundSim.EnsureCompleted();
            Assert.IsTrue(AutumnBackgroundSim.HasResultsFor(SeedA, pref));
            Assert.IsFalse(AutumnBackgroundSim.HasResultsFor(SeedA, pref + 1), "本拠県が違えば同じシードでも別物");
        }

        [Test]
        public void SummerResults_AreKeyedByExcludedPrefecture()
        {
            var pref = NationService.PrefectureId;
            NationBackgroundSim.Start(NationService.Nation, NationService.Rosters, NationService.TournamentStats,
                new NationCoefficients(), TournamentEntry.Schedule, 1, SeasonClock.SeasonBaseYear,
                pref, null, SeedA, new EnemyAiBrainFactory(), foldLedger: false, collectGarbage: false);
            NationBackgroundSim.EnsureCompleted();
            Assert.IsTrue(NationBackgroundSim.HasResultsFor(SeedA, pref, null));
            Assert.IsFalse(NationBackgroundSim.HasResultsFor(SeedA, pref + 1, null));
            Assert.IsFalse(NationBackgroundSim.HasResultsFor(SeedA, pref, 0), "除いた区画が違えば別物");
        }

        // ---- 2. 例外はログに出し、決着していなければ解き直してから畳む ----
        [Test]
        public void BracketFinish_LogsExceptionAndDrainsBeforeComplete()
        {
            LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("boom3011"));
            var pending = true;
            var drained = false;
            var completedAfterDrain = false;
            BracketFinishSim.StartCore(
                () => throw new InvalidOperationException("boom3011"),
                () => pending,
                () => { drained = true; pending = false; },
                () => completedAfterDrain = drained && !pending);
            BackgroundWork.Pump(1000);
            MainThreadDispatcher.Drain();
            Assert.IsTrue(drained, "未決着なら解き直す");
            Assert.IsTrue(completedAfterDrain, "解き直してから完了を通す");
        }

        // ---- 3・4. 部費の結果行・講習会 ----
        private static readonly MethodInfo EnqueueMethod = typeof(EventService).GetMethod(
            "Enqueue", BindingFlags.NonPublic | BindingFlags.Static);

        private static FiredEvent Fire(string id)
        {
            var e = EventService.Scheduler.Find(id);
            Assert.IsNotNull(e, id);
            var script = EventScheduler.PickScript(e, 1, 0, EventService.Rng(), false);
            return new FiredEvent(e, 1, script);
        }

        private static void Enqueue(params string[] ids)
            => EnqueueMethod.Invoke(null, new object[] { ids.Select(Fire).ToList(), EventService.Rng() });

        [TestCase(0.0)]
        [TestCase(0.3)]
        public void GearBroken_WithNoFunds_ShowsNoFundsLine(double funds)
        {
            ManagerService.Manager.Funds = funds;
            Enqueue("gear_broken");
            var e = EventService.Peek();
            Assert.IsNotNull(e);
            Assert.IsFalse(e.Lines.Any(l => l.Who == EventRoles.Result), "動かなかった部費は結果行に出さない");
        }

        [Test]
        public void GearBroken_WithFunds_ShowsFundsLine()
        {
            ManagerService.Manager.Funds = 60;
            Enqueue("gear_broken");
            Assert.IsTrue(EventService.Peek().Lines.Any(l => l.Who == EventRoles.Result && l.Say.Contains("部費 −18 万")));
        }

        [Test]
        public void Seminar_NotOffered_WhenSameWeekExpenseMakesItUnaffordable()
        {
            ManagerService.Manager.Funds = 30;
            Enqueue("coaching_seminar", "gear_broken");
            Assert.IsFalse(EventService.Pending.Any(p => p.Id == "coaching_seminar"));
        }

        [Test]
        public void Seminar_Offered_WhenAffordable()
        {
            ManagerService.Manager.Funds = 60;
            Enqueue("coaching_seminar");
            Assert.IsTrue(EventService.Pending.Any(p => p.Id == "coaching_seminar"));
        }

        // ---- 5. ロードで会話の件数を数え直す ----
        [Test]
        public void Restore_ResetsQueuedCount()
        {
            for (var i = 0; i < 4; i++) EventService.Push("spring_entry", null, null);
            var before = EventService.Pending.Count;
            Assert.AreEqual(3, before, "3件で止まる");
            EventService.Restore(new KokoSim.Engine.Saves.SaveState());
            EventService.Push("spring_entry", null, null);
            Assert.AreEqual(1, EventService.Pending.Count);
        }

        // ---- 6. 母種の固定はロードの塩を落とす ----
        [Test]
        public void Reset_ClearsLoadSaltAndLegacyMark()
        {
            GameSeed.Restore(new KokoSim.Engine.Saves.SaveState { MasterSeed = 5UL, LegacyFixedSeeds = true });
            Assert.AreNotEqual(0UL, GameSeed.LoadSalt);
            GameSeed.Reset(0xABCUL);
            Assert.AreEqual(0UL, GameSeed.LoadSalt);
            Assert.AreEqual(0xABCUL, GameSeed.SeedMix);
        }

        // ---- 7. 改名しても「高校」付きで揃う ----
        private static void SetField(string prop, IReadOnlyList<School> v)
            => typeof(GameSession).GetProperty(prop).GetSetMethod(true).Invoke(GameSession.Current, new object[] { v });

        [Test]
        public void Rename_KeepsKoukouSuffixInFields()
        {
            var original = NationService.ManagerSchoolGeneratedName;
            foreach (var p in new[] { "Field", "KoshienField", "SenbatsuField" })
                SetField(p, new[] { NationService.ManagerSchool() });

            Assert.IsTrue(NationService.RenameSchool(NationService.ManagerSchoolId, "港北"));
            foreach (var f in new[] { GameSession.Current.Field, GameSession.Current.KoshienField, GameSession.Current.SenbatsuField })
                Assert.AreEqual("港北高校", f[0].Name);

            Assert.IsTrue(NationService.RenameSchool(NationService.ManagerSchoolId, ""));
            Assert.AreEqual(SchoolNames.Full(original), GameSession.Current.Field[0].Name);
        }

        // ---- 1'. 本拠県を変えて読み直すと、結果が今の県を除いて積み直される ----
        [Test]
        public void EnsureResults_RebuildForNewHomePrefecture()
        {
            var seedM = typeof(TournamentEntry).GetMethod("AutumnBackgroundSeed", BindingFlags.NonPublic | BindingFlags.Static);
            var seed = (ulong)seedM.Invoke(null, new object[] { 1 });
            var first = NationService.PrefectureId;
            TournamentEntry.EnsureAutumnBackgroundResults(1);
            Assert.IsTrue(AutumnBackgroundSim.HasResultsFor(seed, first));

            var other = first == 0 ? 1 : 0;
            NationService.SetSchoolIdentity("検証", other, null);
            TournamentEntry.EnsureAutumnBackgroundResults(1);
            Assert.IsTrue(AutumnBackgroundSim.HasResultsFor(seed, other), "今の県を除いて積み直す");
            Assert.IsFalse(AutumnBackgroundSim.HasResultsFor(seed, first));
        }

        // ---- 4'. 講習会: 参加で指導力が上がり費用が引かれる／払えなければ会話を足さない ----
        [Test]
        public void Seminar_Join_RaisesCoachingAndPaysCost()
        {
            ManagerService.Manager.Funds = 60;
            Enqueue("coaching_seminar");
            var e = EventService.Pending.First(p => p.Id == "coaching_seminar");
            var m = ManagerService.Manager;
            var area = ManagerService.SeminarThemeThisYear();
            var coachBefore = ManagerGrowthText.CoachingOf(m, area);
            EventService.Choose(e, EventStance.SeminarJoin);
            Assert.Greater(ManagerGrowthText.CoachingOf(m, area), coachBefore);
            Assert.Less(m.Funds, 60);
        }

        [Test]
        public void Seminar_Join_WhenUnaffordable_AddsNoJoinedDialogue()
        {
            ManagerService.Manager.Funds = 60;
            Enqueue("coaching_seminar");
            var e = EventService.Pending.First(p => p.Id == "coaching_seminar");
            var m = ManagerService.Manager;
            var area = ManagerService.SeminarThemeThisYear();
            var coachBefore = ManagerGrowthText.CoachingOf(m, area);
            m.Funds = 0;
            var linesBefore = e.Lines.Count;
            EventService.Choose(e, EventStance.SeminarJoin);
            Assert.AreEqual(coachBefore, ManagerGrowthText.CoachingOf(m, area));
            Assert.AreEqual(0, m.Funds);
            Assert.AreEqual(linesBefore, e.Lines.Count, "参加した前提の会話・結果行を足さない");
        }
    }
}
