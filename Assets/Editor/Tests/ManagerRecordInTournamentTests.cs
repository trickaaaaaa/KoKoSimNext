using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;
using KokoSim.Unity.Home;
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

        /// <summary>
        /// 残りブラケットの消化中に（裏スレッドの）DismissResult とメインの畳み込みが重なっても、
        /// 歴代大会結果は1行・通算は1回ぶんだけで、DismissResult が戻った時点で畳み込みは済んでいる（issue #2562）。
        /// </summary>
        [Test]
        public void DismissResult_DuringBracketFinish_FoldsExactlyOnceBeforeReturning()
        {
            var field = new List<School> { NationService.ManagerSchool() };
            field.AddRange(NationService.Nation.Schools.Where(sc => sc.Id != NationService.ManagerSchoolId).Take(7));
            var s = GameSession.Current;
            s.EnterTournament(TournamentKind.Summer, "テスト大会",
                new TournamentRunner(field, field[0], new NationCoefficients(), new Xoshiro256Random(7),
                    new TournamentSchedule(), "テスト大会"), field);
            var guard = 0;
            while (s.Runner != null && guard++ < 20) s.PlayMatch();
            var historyBefore = s.History.Count;

            // 消化中（またはキューに積まれたまま）の状態で、裏スレッドの DismissResult とメインの畳み込みを重ねる。
            var dismiss = System.Threading.Tasks.Task.Run(() => HomeState.Current.DismissResult());
            for (var i = 0; i < 50 && !dismiss.IsCompleted; i++) s.FlushPendingBracketFold();
            Assert.IsTrue(dismiss.Wait(60000), "DismissResult が終わらない");
            Assert.IsFalse(s.BracketFoldPending, "DismissResult の後に畳み込みが残っている");

            Assert.AreEqual(historyBefore + 1, s.History.Count, "歴代大会結果が1行ではない");
            var once = s.Records.For(NationService.ManagerSchoolId);
            var (w, l) = (once.OfficialWins, once.OfficialLosses);
            s.FlushPendingBracketFold();
            var again = s.Records.For(NationService.ManagerSchoolId);
            Assert.AreEqual((w, l), (again.OfficialWins, again.OfficialLosses), "畳み込みは1回だけ");
            Assert.AreEqual(historyBefore + 1, s.History.Count);
        }

        private static (int, int) Shown()
        {
            var r = GameSession.Current.ManagerRecordToShow();
            return (r.OfficialWins, r.OfficialLosses);
        }
    }
}
