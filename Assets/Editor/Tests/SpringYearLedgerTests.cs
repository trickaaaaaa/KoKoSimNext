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
    /// <summary>
    /// 春季大会（県・地区）の試合結果は AI校の年次進化の材料（<see cref="NationService.YearLedger"/>）へ
    /// 積まれないこと（issue #1815・計画書 design-05-spring-tournament-plan §3.2）。自校の県だけが春を戦うため、
    /// 積むと自県のAI校だけが毎年余分な勝利を受け取り、年次進化で他県より系統的に伸びてしまう
    /// （県IDは強さの式に入らない・設計書05 §2.2a）。ガード自体は <see cref="GameSession"/> の
    /// <c>FoldTournamentRecords</c>（<c>TournamentKindNames.IsSpring</c>）に既にあるが、単独の固定テストが無かった。
    /// </summary>
    public class SpringYearLedgerTests
    {
        [SetUp]
        public void NewGame() => SaveGameIO.ResetForNewGame();

        [TearDown]
        public void Cleanup() => SaveGameIO.ResetForNewGame();

        /// <summary>自校＋他県の実在校1つだけの2校トーナメント（issue #IDも球場も要らない最小構成）。
        /// 2校なら1試合で優勝校が決まり、裏カード（背景消化）が残らない＝<see cref="GameSession.PlayMatch"/> の
        /// 1回でブラケットが同期に畳み込まれる（<see cref="TournamentRunner.BracketResolutionPending"/> が常に false）。</summary>
        private static List<School> TwoSchoolField()
        {
            var opponent = NationService.Nation.Schools.First(s => s.Id != NationService.ManagerSchoolId);
            return new List<School> { NationService.ManagerSchool(), opponent };
        }

        private static TournamentRunner NewRunner(List<School> field)
            => new TournamentRunner(field, field[0], new NationCoefficients(), new Xoshiro256Random(42),
                new TournamentSchedule(), "テスト大会");

        private static void PlayToFinish()
        {
            var guard = 0;
            while (GameSession.Current.Runner != null)
            {
                GameSession.Current.PlayMatch();
                Assert.Less(++guard, 10, "2校の1回戦が終わらない");
            }
        }

        [TestCase(TournamentKind.Spring)]
        [TestCase(TournamentKind.SpringRegional)]
        public void SpringKinds_DoNotFeedYearLedger(TournamentKind kind)
        {
            var field = TwoSchoolField();
            GameSession.Current.EnterTournament(kind, "テスト大会", NewRunner(field), field);

            PlayToFinish();

            Assert.AreEqual(0, NationService.YearLedger.Count,
                kind + "の勝敗は年次進化の台帳へ積まれないはず（§3.2）");
        }

        [Test]
        public void SummerTournament_StillFeedsYearLedger_AsControl()
        {
            var field = TwoSchoolField();
            GameSession.Current.EnterTournament(TournamentKind.Summer, "テスト大会", NewRunner(field), field);

            PlayToFinish();

            Assert.Greater(NationService.YearLedger.Count, 0,
                "比較対象（夏）は台帳へ積まれるはず＝このテストが本当にガードを見ていることの確認");
        }
    }
}
