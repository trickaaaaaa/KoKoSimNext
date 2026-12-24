using KokoSim.Engine.Saves;
using KokoSim.Unity.Shell;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>試合後の怪我の悪化・大舞台の抽選の種に母種を混ぜる（issue #2560）。</summary>
    public class PostMatchSeedMixTests
    {
        [TearDown]
        public void Restore() => SaveGameIO.ResetForNewGame();

        [Test]
        public void DifferentMasterGivesDifferentSeed_SameMasterSame()
        {
            GameSeed.Reset(0x1111UL);
            var inj1 = GameSession.MatchInjurySeed(1, 13, 1);
            var big1 = GameSession.BigStageSeed(1, 13, 1);
            Assert.AreEqual(inj1, GameSession.MatchInjurySeed(1, 13, 1));
            Assert.AreEqual(big1, GameSession.BigStageSeed(1, 13, 1));
            GameSeed.Reset(0x2222UL);
            Assert.AreNotEqual(inj1, GameSession.MatchInjurySeed(1, 13, 1));
            Assert.AreNotEqual(big1, GameSession.BigStageSeed(1, 13, 1));
        }

        [Test]
        public void LegacySave_SeedMixZero_KeepsOldSequence()
        {
            var s = new SaveState { MasterSeed = 0x1234UL, LegacyFixedSeeds = true };
            GameSeed.Restore(s);
            Assert.AreEqual(0UL, GameSeed.SeedMix);
            Assert.AreEqual(0x2913_0000UL ^ KokoSim.Engine.Core.StreamKey.Of(1, 13, 1), GameSession.MatchInjurySeed(1, 13, 1));
            Assert.AreEqual(0x8167_0000UL ^ KokoSim.Engine.Core.StreamKey.Of(1, 13, 1), GameSession.BigStageSeed(1, 13, 1));
        }
    }
}
