using System.Linq;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>取材の「次の公式戦だけプレッシャー+1」は練習試合（context なし）に掛からない（issue #3067）。</summary>
    public class MatchPressureOnlyOfficialTests
    {
        [SetUp]
        public void NewGame() => SaveGameIO.ResetForNewGame();

        [Test]
        public void ExtraPressure_IsZeroWithoutContext_AndPendingWithContext()
        {
            GameSession.Current.AddPendingMatchPressure(1);
            var ctx = new TournamentMatchContext(3, 10, new TournamentPitchLedger());

            Assert.AreEqual(0, PlayerMatchResolver.ExtraPressureFor(null), "練習試合に掛かっている");
            Assert.AreEqual(1, PlayerMatchResolver.ExtraPressureFor(ctx), "公式戦に載っていない");
            Assert.AreEqual(1, GameSession.Current.PendingMatchPressure, "練習試合で保留が消えた（公式戦まで残る）");
        }

        /// <summary>練習試合を終えても取材の保留は消えない（公式戦の後にだけ消える）。</summary>
        [Test]
        public void PracticeMatch_DoesNotConsumePendingPressure()
        {
            var opponent = NationService.PrefectureSchools
                .First(x => x.Id != NationService.ManagerSchool().Id);
            GameSession.Current.AddPendingMatchPressure(1);
            GameSession.Current.EnterPracticeMatchFlow(opponent, 10);
            GameSession.Current.CompletePracticeMatch(new KokoSim.Engine.Match.Game.GameResult
            {
                AwayName = opponent.Name, HomeName = "自校", AwayRuns = 0, HomeRuns = 1, InningsPlayed = 9, TotalPitches = 0, PitcherChanges = 0,
                HomeBatting = new KokoSim.Engine.Match.Game.BattingLine[0], AwayBatting = new KokoSim.Engine.Match.Game.BattingLine[0],
                HomePitching = new KokoSim.Engine.Match.Game.PitchingLine[0], AwayPitching = new KokoSim.Engine.Match.Game.PitchingLine[0],
            });
            Assert.AreEqual(1, GameSession.Current.PendingMatchPressure);
        }
    }
}
