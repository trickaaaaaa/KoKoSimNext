using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 春季県大会で地区大会の出場枠に入ったら、即座に春季地区大会へ入らず通常モードへ戻し、開幕日（既定5月17日）が
    /// 入る暦週まで控える（issue #2300・秋の地区大会 #1847 と同じ形）。以前は県大会の直後に日付が5月17日へ飛んでいた。
    /// 週は <see cref="GameClock.Restore"/>（副作用の無い直接据え置き）で動かす。
    /// </summary>
    public class SpringRegionalOpeningTests
    {
        private static readonly SeasonCalendar Calendar = new SeasonCalendar();

        [SetUp]
        public void NewGame() => SaveGameIO.ResetForNewGame();

        [TearDown]
        public void Cleanup() => SaveGameIO.ResetForNewGame();

        private static void SetWeek(int week)
            => GameClock.Restore(new SaveState { Week = week, YearIndex = 1 });

        private static int OpeningWeek
            => TournamentDate.OpeningWeek(TournamentEntry.Schedule, Calendar, TournamentKind.SpringRegional);

        /// <summary>自校が春季県大会で優勝した順位（自校→同じ県の他校）。</summary>
        private static List<int> ManagerWonSpring()
        {
            var placement = new List<int> { NationService.ManagerSchoolId };
            placement.AddRange(NationService.Nation.Schools
                .Where(x => x.PrefectureId == NationService.PrefectureId && x.Id != NationService.ManagerSchoolId)
                .Take(7).Select(x => x.Id));
            GameSession.Current.SetLastSpringPlacementIdsForTest(placement);
            return placement;
        }

        [Test]
        public void WinningSpringPrefecture_DefersTheRegionalToItsOpeningWeek()
        {
            SetWeek(4);   // 春季県大会（第2週開幕）が終わった週
            Assume.That(OpeningWeek - 4, Is.GreaterThanOrEqualTo(1), "前提: 既定の日程では県大会の後に間が空く");
            ManagerWonSpring();

            var entered = SpringRegionalEntry.EnterAfterPrefectureTournament(TournamentKind.Spring);

            Assert.IsFalse(entered, "開幕日まで間が空くのに、その場で地区大会へ入った");
            Assert.AreEqual(GameMode.Normal, GameSession.Current.Mode);
            Assert.IsTrue(GameSession.Current.PendingSpringRegionalOpeningHasManager, "出場校が控えに積まれていない");
            Assert.Greater(GameSession.Current.PendingSpringRegionalOpeningFieldIds.Count, 1);
            StringAssert.Contains("春季", GameSession.Current.PendingSpringRegionalOpeningTitle);
        }

        [Test]
        public void PendingSpringRegional_CountsDownToItsOpeningWeek()
        {
            SetWeek(4);
            ManagerWonSpring();
            SpringRegionalEntry.EnterAfterPrefectureTournament(TournamentKind.Spring);

            var (kind, left) = GameClock.NextTournament;

            Assert.AreEqual(TournamentKind.SpringRegional, kind);
            Assert.AreEqual(OpeningWeek - 4, left);
        }

        [Test]
        public void OpeningWeek_EntersTheDeferredRegional_WithTheSameField()
        {
            SetWeek(4);
            ManagerWonSpring();
            SpringRegionalEntry.EnterAfterPrefectureTournament(TournamentKind.Spring);
            var deferred = GameSession.Current.PendingSpringRegionalOpeningFieldIds.ToArray();

            SetWeek(OpeningWeek);
            var entered = SpringRegionalEntry.OpenIfPending();

            Assert.IsTrue(entered, "開幕週に地区大会へ入らない");
            Assert.AreEqual(GameMode.Tournament, GameSession.Current.Mode);
            Assert.AreEqual(TournamentKind.SpringRegional, GameSession.Current.Kind);
            CollectionAssert.AreEquivalent(deferred, GameSession.Current.Field.Select(s => s.Id).ToArray(),
                "控えた出場校と、開幕した大会の出場校が違う");
            Assert.IsEmpty(GameSession.Current.PendingSpringRegionalOpeningFieldIds, "控えを消費していない");
        }

        [Test]
        public void DeferredRegional_SurvivesSaveAndLoad()
        {
            SetWeek(4);
            ManagerWonSpring();
            SpringRegionalEntry.EnterAfterPrefectureTournament(TournamentKind.Spring);
            var deferred = GameSession.Current.PendingSpringRegionalOpeningFieldIds.ToArray();
            var title = GameSession.Current.PendingSpringRegionalOpeningTitle;

            var state = new SaveState();
            GameSession.Current.Capture(state);
            var json = SaveCodec.Serialize(state);
            SaveGameIO.ResetForNewGame();
            Assert.IsTrue(SaveCodec.TryDeserialize(json, out var loaded, out var err), err);
            GameSession.Current.Restore(loaded);

            CollectionAssert.AreEqual(deferred, GameSession.Current.PendingSpringRegionalOpeningFieldIds.ToArray());
            Assert.AreEqual(title, GameSession.Current.PendingSpringRegionalOpeningTitle);
            Assert.AreEqual(1, GameSession.Current.PendingSpringRegionalOpeningYearIndex);
        }

        [Test]
        public void StaleSpringRegional_FromAnotherYear_IsDiscarded()
        {
            SetWeek(OpeningWeek);
            GameSession.Current.SetPendingSpringRegionalOpening(
                new List<int> { NationService.ManagerSchoolId, 5 }, "去年", 99);

            Assert.IsFalse(SpringRegionalEntry.OpenIfPending());
            Assert.IsEmpty(GameSession.Current.PendingSpringRegionalOpeningFieldIds);
            Assert.AreEqual(GameMode.Normal, GameSession.Current.Mode);
        }

        [Test]
        public void NewGame_ClearsADeferredSpringRegional()
        {
            GameSession.Current.SetPendingSpringRegionalOpening(
                new List<int> { NationService.ManagerSchoolId, 5 }, "前のゲーム", 1);

            SaveGameIO.ResetForNewGame();

            Assert.IsEmpty(GameSession.Current.PendingSpringRegionalOpeningFieldIds, "前のゲームの控えが新規ゲームに残った");
        }

        [Test]
        public void NotQualified_DoesNotDefer()
        {
            SetWeek(4);
            var placement = NationService.Nation.Schools
                .Where(x => x.PrefectureId == NationService.PrefectureId && x.Id != NationService.ManagerSchoolId)
                .Take(7).Select(x => x.Id).ToList();
            placement.Add(NationService.ManagerSchoolId);   // 自校は8位＝出場枠外
            GameSession.Current.SetLastSpringPlacementIdsForTest(placement);

            Assert.IsFalse(SpringRegionalEntry.EnterAfterPrefectureTournament(TournamentKind.Spring));
            Assert.IsEmpty(GameSession.Current.PendingSpringRegionalOpeningFieldIds);
        }
    }
}
