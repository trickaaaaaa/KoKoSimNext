using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 地区大会のあと、選考発表までのホーム・トップバーの「次の公式戦」は、選ばれたかどうかで変わらない（issue #1863）。
    /// 控えの32校に自校が入っているかを見て表示を変えると、発表前に当落が読めてしまう。
    /// </summary>
    public class SenbatsuAnnounceCountdownTests
    {
        private const int TokyoPrefectureId = 12;   // 県大会が地区大会を兼ねる地区（県大会の順位で候補を見る）
        private const int OtherSchoolId = 5;
        private static readonly SeasonCalendar Calendar = new SeasonCalendar();

        [SetUp]
        public void NewGame()
        {
            SaveGameIO.ResetForNewGame();
            NationService.SetSchoolIdentity("検証", TokyoPrefectureId, null);
        }

        [TearDown]
        public void Cleanup()
        {
            SaveGameIO.ResetForNewGame();
            NationService.SetSchoolIdentity("検証", NationService.DefaultPrefectureId, null);
        }

        private static readonly int[] Field32WithManager = { NationService.ManagerSchoolId, OtherSchoolId };
        private static readonly int[] Field32WithoutManager = { OtherSchoolId, OtherSchoolId + 1 };

        private static void ReachAutumnPrefecturalFinal(bool managerPlayed)
            => GameSession.Current.SetSpectatedAutumnPlacement(managerPlayed
                ? new[] { OtherSchoolId, NationService.ManagerSchoolId }
                : new[] { OtherSchoolId, OtherSchoolId + 1 });

        private static (TournamentKind Kind, int WeeksLeft) NextAt(int week)
            => Calendar.NextTournament(week, GameSession.Current.EnteredUpcomingKinds);

        [Test]
        public void Candidate_ShowsTheSameCountdown_WhetherSelectedOrNot()
        {
            ReachAutumnPrefecturalFinal(managerPlayed: true);

            GameSession.Current.SetPendingSenbatsuField(Field32WithManager, "");
            var selected = new[] { NextAt(24), NextAt(30), NextAt(41) };

            GameSession.Current.SetPendingSenbatsuField(Field32WithoutManager, "");
            var notSelected = new[] { NextAt(24), NextAt(30), NextAt(41) };

            Assert.AreEqual(selected, notSelected);
            Assert.AreEqual(TournamentKind.SenbatsuKoshien, selected[0].Kind);
            Assert.AreEqual(Calendar.SenbatsuAnnounceWeek - 24, selected[0].WeeksLeft);
            Assert.AreEqual(1, selected[2].WeeksLeft);
        }

        [Test]
        public void NotACandidate_ShowsTheOrdinaryNextTournament_EvenIfTheFieldHoldsTheManager()
        {
            ReachAutumnPrefecturalFinal(managerPlayed: false);
            GameSession.Current.SetPendingSenbatsuField(Field32WithManager, "");

            Assert.AreEqual(Calendar.NextTournament(30), NextAt(30));
            Assert.AreEqual(TournamentKind.Spring, NextAt(30).Kind);   // 秋の後は翌年の春季大会（issue #1813）
        }

        [Test]
        public void AfterAnnounce_TheCountdownGoesBackToTheOrdinaryNextTournament()
        {
            ReachAutumnPrefecturalFinal(managerPlayed: true);
            GameSession.Current.SetPendingSenbatsuField(new System.Collections.Generic.List<int>(), "");   // 発表で消費

            Assert.AreEqual(Calendar.NextTournament(42), NextAt(42));
        }

        [Test]
        public void SenbatsuCountdownWording_SaysAnnouncement_NotOpening()
        {
            var kind = TournamentKind.SenbatsuKoshien;
            StringAssert.Contains("選考発表", SeasonClock.CountdownLabel(kind));
            StringAssert.Contains("選考発表", SeasonClock.SeasonCountdownLabel(kind));
            StringAssert.Contains("選考発表", SeasonClock.UpcomingTournamentName(kind, TokyoPrefectureId));
        }
    }
}
