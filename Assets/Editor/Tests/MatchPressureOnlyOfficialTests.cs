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
    }
}
