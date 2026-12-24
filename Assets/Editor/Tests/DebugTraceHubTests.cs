using KokoSim.Engine.Match.Game;
using KokoSim.Unity.Debugging;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>HUD の開閉と観測（<see cref="DebugTraceHub"/>）の状態遷移（issue #2631・設計書17 §12.4）。</summary>
    public class DebugTraceHubTests
    {
        [SetUp] public void SetUp() => Reset();
        [TearDown] public void TearDown() => Reset();

        private static void Reset() { DebugTraceHub.SetHudVisible(false); DebugTraceHub.Enabled = false; }

        [Test]
        public void OpenThenClose_RestoresEnabled()
        {
            DebugTraceHub.SetHudVisible(true);
            Assert.IsTrue(DebugTraceHub.Enabled);
            DebugTraceHub.SetHudVisible(false);
            Assert.IsFalse(DebugTraceHub.Enabled);
        }

        [Test]
        public void EnabledRaisedBefore_SurvivesClose()
        {
            DebugTraceHub.Enabled = true;
            DebugTraceHub.SetHudVisible(true);
            DebugTraceHub.SetHudVisible(false);
            Assert.IsTrue(DebugTraceHub.Enabled);
        }

        [Test]
        public void ScenarioRaiseWhileHudOpen_SurvivesClose()
        {
            DebugTraceHub.SetHudVisible(true);
            DebugTraceHub.RaiseForScenario();
            DebugTraceHub.SetHudVisible(false);
            Assert.IsTrue(DebugTraceHub.Enabled);
        }

        [Test]
        public void AttachTo_ReturnsSameWhenClosed()
        {
            var ctx = new GameContext();
            Assert.AreSame(ctx, DebugTraceHub.AttachTo(ctx));
        }
    }
}
