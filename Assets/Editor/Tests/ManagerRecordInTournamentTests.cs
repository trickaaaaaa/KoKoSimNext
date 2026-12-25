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
            // 自校が優勝すると残り試合が無く、同期の畳み込みになる＝この経路を通らないので、負ける種を探す。
            GameSession s = null;
            int wins = 0, losses = 0;
            for (ulong seed = 1; seed <= 20; seed++)
            {
                SaveGameIO.ResetForNewGame();
                s = GameSession.Current;
                var field = new List<School> { NationService.ManagerSchool() };
                field.AddRange(NationService.Nation.Schools.Where(sc => sc.Id != NationService.ManagerSchoolId).Take(7));
                s.EnterTournament(TournamentKind.Summer, "テスト大会",
                    new TournamentRunner(field, field[0], new NationCoefficients(), new Xoshiro256Random(seed),
                        new TournamentSchedule(), "テスト大会"), field);
                wins = losses = 0;
                while (s.Runner != null && wins + losses < 10)
                {
                    s.PlayMatch();
                    if (s.LastOutcome.ManagerWon) wins++; else losses++;
                }
                if (s.BracketFoldPending) break;
            }
            Assert.IsTrue(s.BracketFoldPending, "残りブラケットの畳み込み待ちになる種が無い");
            var historyBefore = s.History.Count;

            // 製品と同じ順にする: 消化が終わってから、裏スレッドの DismissResult と完了通知（メイン）の畳み込みが重なる。
            BracketFinishSim.EnsureCompleted();
            Assert.IsTrue(s.BracketFoldPending, "完了通知の前に畳み込まれている");
            var dismiss = System.Threading.Tasks.Task.Run(() => HomeState.Current.DismissResult());
            while (!dismiss.IsCompleted && s.BracketFoldPending) s.FlushPendingBracketFold();
            Assert.IsTrue(dismiss.Wait(60000), "DismissResult が終わらない");
            Assert.IsFalse(s.BracketFoldPending, "DismissResult の後に畳み込みが残っている");

            Assert.AreEqual(historyBefore + 1, s.History.Count, "歴代大会結果が1行ではない");
            var once = s.Records.For(NationService.ManagerSchoolId);
            Assert.AreEqual((wins, losses), (once.OfficialWins, once.OfficialLosses), "通算が、済ませた試合の数と違う");
            s.FlushPendingBracketFold();
            var again = s.Records.For(NationService.ManagerSchoolId);
            Assert.AreEqual((wins, losses), (again.OfficialWins, again.OfficialLosses), "畳み込みは1回だけ");
            Assert.AreEqual(historyBefore + 1, s.History.Count);
        }

        private static (int, int) Shown()
        {
            var r = GameSession.Current.ManagerRecordToShow();
            return (r.OfficialWins, r.OfficialLosses);
        }
    }
}
