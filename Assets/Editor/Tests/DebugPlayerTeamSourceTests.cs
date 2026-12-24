using KokoSim.Unity.Debugging;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>デバッグの "player" 場面の自校の出どころ（issue #2633）。未生成なら生成校＝呼んでも部員を作らない。</summary>
    public class DebugPlayerTeamSourceTests
    {
        [SetUp]
        public void SetUp() => SaveGameIO.ResetForNewGame();

        [TearDown]
        public void TearDown() => SaveGameIO.ResetForNewGame();

        [Test]
        public void NotGenerated_ReturnsGenerated_AndDoesNotCreateRoster()
        {
            Assert.IsFalse(RosterService.IsGenerated);
            var team = DebugBridge.TryBuildPlayerTeam(out var source);
            Assert.IsNull(team);
            Assert.AreEqual("generated", source);
            Assert.IsFalse(RosterService.IsGenerated);
        }

        [Test]
        public void Generated_ReturnsRoster()
        {
            _ = RosterService.Roster;
            Assert.IsTrue(RosterService.IsGenerated);
            DebugBridge.TryBuildPlayerTeam(out var source);
            Assert.AreEqual("roster", source);
        }
    }
}
