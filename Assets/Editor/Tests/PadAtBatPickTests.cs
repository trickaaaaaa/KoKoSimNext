using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Unity.Match;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>采配カードの可否を引く局面（issue #2520）。判定を見せた後だけ次の球の窓で引く。</summary>
    public class PadAtBatPickTests
    {
        private static LiveAtBat Make(int balls, int pa, bool first = true) => new LiveAtBat
        {
            Inning = 1, IsTop = true, AwayScore = 0, HomeScore = 0, Outs = 0,
            BatterName = "b", PitcherName = "p",
            BaseFirst = first, Balls = balls, PitchNumberInPa = pa,
        };

        [Test]
        public void BeforeCall_KeepsCurrent()
        {
            var cur = Make(2, 3); var next = Make(3, 4);
            Assert.AreSame(cur, MatchLiveController.PickPadAtBat(cur, next, false));
        }

        [Test]
        public void AfterCall_UsesNextWindow_SoPitchoutUnavailableAtThreeBalls()
        {
            var cur = Make(2, 3); var next = Make(3, 4);
            var picked = MatchLiveController.PickPadAtBat(cur, next, true);
            Assert.AreSame(next, picked);
            Assert.IsFalse(KokoSim.Engine.Match.Game.StealReadModel.CanPitchout(picked.Balls));
        }

        [Test]
        public void AfterCall_NextPlateAppearance_KeepsCurrent()
        {
            var cur = Make(2, 3); var next = Make(0, 1);
            Assert.AreSame(cur, MatchLiveController.PickPadAtBat(cur, next, true));
        }
    }
}
