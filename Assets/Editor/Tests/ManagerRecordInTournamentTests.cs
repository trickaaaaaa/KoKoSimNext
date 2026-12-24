using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>大会の途中でも監督の通算に済ませた試合が出て、大会が終わっても二重に数えないこと（issue #2423）。</summary>
    public class ManagerRecordInTournamentTests
    {
        [SetUp]
        public void NewGame() => SaveGameIO.ResetForNewGame();

        [TearDown]
        public void Cleanup() => SaveGameIO.ResetForNewGame();

        [Test]
        public void ShownRecord_CountsEachMatchOnce_DuringAndAfterTheTournament()
        {
            var field = new List<School> { NationService.ManagerSchool() };
            field.AddRange(NationService.Nation.Schools.Where(s => s.Id != NationService.ManagerSchoolId).Take(3));
            var s = GameSession.Current;
            s.EnterTournament(TournamentKind.Summer, "テスト大会",
                new TournamentRunner(field, field[0], new NationCoefficients(), new Xoshiro256Random(42),
                    new TournamentSchedule(), "テスト大会"), field);
            Assert.AreEqual((0, 0), Shown());

            var wins = 0;
            var losses = 0;
            while (s.Runner != null)
            {
                s.PlayMatch();
                if (s.LastOutcome.ManagerWon) wins++; else losses++;
                Assert.AreEqual((wins, losses), Shown(), "済ませた試合がそのまま出る（畳み込み待ちの間も）");
                Assert.AreEqual((wins, losses), (SaveSummaries.Current().Wins, SaveSummaries.Current().Losses));
                Assert.Less(wins + losses, 10, "4校の大会が終わらない");
            }

            BracketFinishSim.EnsureCompleted();
            s.FlushPendingBracketFold();
            var settled = s.Records.For(NationService.ManagerSchoolId);
            Assert.AreEqual((wins, losses), (settled.OfficialWins, settled.OfficialLosses));
            Assert.AreEqual((wins, losses), Shown(), "大会の後に二重に数えない");
        }

        [Test]
        public void FlushPendingBracketFold_FoldsOnlyOnce_WhenCalledRepeatedlyOrConcurrently()
        {
            var field = new List<School> { NationService.ManagerSchool() };
            field.AddRange(NationService.Nation.Schools.Where(sc => sc.Id != NationService.ManagerSchoolId).Take(7));
            var s = GameSession.Current;
            s.EnterTournament(TournamentKind.Summer, "テスト大会",
                new TournamentRunner(field, field[0], new NationCoefficients(), new Xoshiro256Random(7),
                    new TournamentSchedule(), "テスト大会"), field);
            var guard = 0;
            while (s.Runner != null && guard++ < 20) s.PlayMatch();

            BracketFinishSim.EnsureCompleted();
            // 裏スレッド（DismissResult）とメインスレッド（完了通知）が同時に来ても1回だけ畳む（issue #2562）。
            System.Threading.Tasks.Parallel.For(0, 8, _ => s.FlushPendingBracketFold());
            s.FlushPendingBracketFold();
            Assert.IsFalse(s.BracketFoldPending);
            var once = s.Records.For(NationService.ManagerSchoolId);
            var (w, l) = (once.OfficialWins, once.OfficialLosses);
            s.FlushPendingBracketFold();
            var again = s.Records.For(NationService.ManagerSchoolId);
            Assert.AreEqual((w, l), (again.OfficialWins, again.OfficialLosses), "畳み込みは1回だけ");
        }

        private static (int, int) Shown()
        {
            var r = GameSession.Current.ManagerRecordToShow();
            return (r.OfficialWins, r.OfficialLosses);
        }
    }
}
