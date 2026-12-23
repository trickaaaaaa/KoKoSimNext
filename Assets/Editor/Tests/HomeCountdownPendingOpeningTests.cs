using System.Collections.Generic;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Unity.Home;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 地区大会・神宮大会・春季地区大会の開幕待ちの間、ホームの主役のカード（大会カウントダウン）がトップバーと同じ
    /// 「次の大会」を数えること（issue #2331）。ホームだけが開幕待ちの控えを見ずに翌春の大会を数えていた。
    /// </summary>
    public class HomeCountdownPendingOpeningTests
    {
        private const int OtherSchoolId = 5;

        [SetUp]
        public void NewGame() => SaveGameIO.ResetForNewGame();

        [TearDown]
        public void Cleanup() => SaveGameIO.ResetForNewGame();

        private static void SetWeek(int week)
            => GameClock.Restore(new SaveState { Week = week, YearIndex = 1 });

        private static void AssertHomeMatchesTopBar(TournamentKind expected)
        {
            var (kind, left) = GameClock.NextTournament;
            Assert.AreEqual(expected, kind, "トップバーの次の大会");
            var view = HomeState.Current.BuildView();
            Assert.IsFalse(view.TournamentMode);
            Assert.AreEqual(SeasonClock.SeasonCountdownLabel(kind, GameClock.SenbatsuOpeningPending), view.HeroCountdownLabel, "ホームの見出しがトップバーと同じ大会");
            Assert.AreEqual(SeasonClock.UpcomingTournamentName(kind, NationService.PrefectureId, GameClock.SenbatsuOpeningPending), view.NextTournamentName);
            Assert.AreEqual(left.ToString(), view.HeroBigValue, "ホームの残り週がトップバーと同じ");
        }

        [Test]
        public void PendingRegionalOpening_HomeCountsTheRegionalNotNextSpring()
        {
            SetWeek(24);
            GameSession.Current.SetPendingRegionalOpening(
                new List<int> { NationService.ManagerSchoolId, OtherSchoolId }, "2026年 秋季近畿大会", 1);
            AssertHomeMatchesTopBar(TournamentKind.Regional);
        }

        [Test]
        public void PendingJinguOpening_HomeCountsJingu()
        {
            SetWeek(28);
            GameSession.Current.SetPendingJinguOpening(
                new List<int> { NationService.ManagerSchoolId, OtherSchoolId }, "2026年 明治神宮野球大会", 1,
                new List<int> { NationService.ManagerSchoolId });
            AssertHomeMatchesTopBar(TournamentKind.Jingu);
        }

        [Test]
        public void PendingSpringRegionalOpening_HomeCountsTheSpringRegional()
        {
            SetWeek(3);
            GameSession.Current.SetPendingSpringRegionalOpening(
                new List<int> { NationService.ManagerSchoolId, OtherSchoolId }, "2026年 春季近畿大会", 1);
            AssertHomeMatchesTopBar(TournamentKind.SpringRegional);
        }

        [Test]
        public void PendingSenbatsuOpening_HomeCountsTheSenbatsuOpening()
        {
            SetWeek(43);
            GameSession.Current.SetPendingSenbatsuOpening(
                new List<int> { NationService.ManagerSchoolId, OtherSchoolId }, "センバツ", 1);
            AssertHomeMatchesTopBar(TournamentKind.SenbatsuKoshien);
            var view = HomeState.Current.BuildView();
            var open = TournamentDate.OpeningWeek(TournamentEntry.Schedule, new SeasonCalendar(), TournamentKind.SenbatsuKoshien);
            Assert.AreEqual(open - 43, GameClock.NextTournament.WeeksLeft);
            StringAssert.EndsWith("まで", view.HeroCountdownLabel);
            StringAssert.DoesNotContain("選考発表", view.HeroCountdownLabel);
            StringAssert.EndsWith("週 開幕", view.OpeningLabel);
        }

        [Test]
        public void PendingSenbatsuOpening_WithoutManager_StillCountsNextSpring()
        {
            SetWeek(43);
            GameSession.Current.SetPendingSenbatsuOpening(new List<int> { OtherSchoolId }, "センバツ", 1);
            Assert.IsFalse(GameClock.SenbatsuOpeningPending);
            Assert.AreNotEqual(TournamentKind.SenbatsuKoshien, GameClock.NextTournament.Kind);
        }
    }
}
