using System.Collections.Generic;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 地区大会・神宮大会が開幕待ちで控えている間（issue #1847）、トップバーの「次の公式戦まで」が
    /// 開幕週までの残り週を正しく数えること。センバツの選考発表待ち
    /// （<see cref="SenbatsuAnnounceCountdownTests"/>）と同じ作法で、<see cref="GameClock"/> の
    /// 週は <see cref="GameClock.Restore"/>（副作用の無い直接据え置き）で動かす。
    /// </summary>
    public class RegionalJinguOpeningCountdownTests
    {
        private const int OtherSchoolId = 5;
        private static readonly SeasonCalendar Calendar = new SeasonCalendar();

        [SetUp]
        public void NewGame() => SaveGameIO.ResetForNewGame();

        [TearDown]
        public void Cleanup() => SaveGameIO.ResetForNewGame();

        private static void SetWeek(int week)
            => GameClock.Restore(new SaveState { Week = week, YearIndex = 1 });

        [Test]
        public void PendingRegionalOpening_WithManager_CountsDownToOpeningWeek()
        {
            SetWeek(24);
            GameSession.Current.SetPendingRegionalOpening(
                new List<int> { NationService.ManagerSchoolId, OtherSchoolId }, "2027年 秋季関東大会", 1);

            var openWeek = TournamentDate.OpeningWeek(TournamentEntry.Schedule, Calendar, TournamentKind.Regional);
            var (kind, left) = GameClock.NextTournament;

            Assert.AreEqual(TournamentKind.Regional, kind);
            Assert.AreEqual(openWeek - 24, left);
            Assert.Greater(left, 0, "既定日程なら開幕週より手前のはず（間隔が無い想定と混ざっていないか）");
        }

        [Test]
        public void PendingJinguOpening_WithManager_CountsDownToOpeningWeek()
        {
            SetWeek(28);
            GameSession.Current.SetPendingJinguOpening(
                new List<int> { NationService.ManagerSchoolId, OtherSchoolId }, "2027年 明治神宮野球大会", 1,
                new List<int> { NationService.ManagerSchoolId });

            var openWeek = TournamentDate.OpeningWeek(TournamentEntry.Schedule, Calendar, TournamentKind.Jingu);
            var (kind, left) = GameClock.NextTournament;

            Assert.AreEqual(TournamentKind.Jingu, kind);
            Assert.AreEqual(openWeek - 28, left);
        }

        [Test]
        public void PendingRegionalOpening_WithoutManager_FallsBackToTheOrdinaryCountdown()
        {
            SetWeek(24);
            // 自校が出場しない年（観ずに同期解決を待つだけ）＝従来どおり夏/秋の県大会で数える。
            GameSession.Current.SetPendingRegionalOpening(
                new List<int> { OtherSchoolId, OtherSchoolId + 1 }, "2027年 秋季関東大会", 1);

            Assert.AreEqual(Calendar.NextTournament(24), GameClock.NextTournament);
        }

        [Test]
        public void NoPendingOpening_FallsBackToTheOrdinaryCountdown()
        {
            SetWeek(30);
            Assert.AreEqual(Calendar.NextTournament(30, GameSession.Current.EnteredUpcomingKinds), GameClock.NextTournament);
        }
    }
}
