using NUnit.Framework;
using KokoSim.Unity.Match;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// タイムを今開くか待たせるかの条件（issue #2470・#2522）。押してから開くまでの流れは撮影レシピ
    /// pause-playback-2470／pause-fast-2470／pause-queued-fast-2522 が実際の画面で確かめる。
    /// </summary>
    public class PauseDeferTests
    {
        [TestCase(false, false, false, true, TestName = "打席を終わらせる球を描いている間は待つ")]
        public void DeferTerminalPitch(bool engineAhead, bool playback, bool fast, bool wait)
            => Assert.AreEqual(wait, MatchLiveController.ShouldDeferPause(engineAhead, playback, fast, true));

        [TestCase(false, false, false, false, TestName = "采配窓ではすぐ開く")]
        [TestCase(true, false, false, true, TestName = "先に解決した球を預かっている間は待つ")]
        [TestCase(false, true, false, true, TestName = "打球の再生中は待つ")]
        [TestCase(false, true, true, false, TestName = "再生中に高速へ入った後はすぐ開く")]
        public void Defer(bool engineAhead, bool playback, bool fast, bool wait)
            => Assert.AreEqual(wait, MatchLiveController.ShouldDeferPause(engineAhead, playback, fast));
    }
}
