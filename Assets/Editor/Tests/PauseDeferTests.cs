using NUnit.Framework;
using KokoSim.Unity.Match;

namespace KokoSim.EditorTests
{
    /// <summary>issue #2470: 打球の再生中に押したタイムは、再生が終わるまで開かない（結果の先出し防止）。</summary>
    public class PauseDeferTests
    {
        [Test] public void Idle_OpensImmediately() => Assert.IsFalse(MatchLiveController.ShouldDeferPause(false, false));
        [Test] public void PreResolvedStep_Defers() => Assert.IsTrue(MatchLiveController.ShouldDeferPause(true, false));
        [Test] public void BattedBallPlayback_Defers() => Assert.IsTrue(MatchLiveController.ShouldDeferPause(false, true));
    }
}
