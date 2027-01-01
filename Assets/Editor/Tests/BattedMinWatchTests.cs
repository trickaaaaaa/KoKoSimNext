using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Unity.Match;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 打った後、守備ビューへ切り替えるまで対決ビューに残す秒数（issue #3473）。0.4秒残して打者の振り終わりを見せるが、
    /// すぐ捕る・弾む打球では、守備ビューに切り替わってから最初に触るまでを0.5秒より短くしない。
    /// 回し方: python3 tools/run-editmode-tests.py BattedMinWatchTests
    /// </summary>
    public class BattedMinWatchTests
    {
        private static PlaybackPlay Play(params PlaybackBallSegment[] ball) => PlaybackSamples.All[0] with { Ball = ball };
        private static ArcSegment Batted(double seconds) => new(PitchSegment.DurationSeconds, 0, 0, 1.0, 5, 30, 10, seconds);

        [TestCase(2.0, 0.4f, TestName = "Fly_KeepsTheDuelViewFor04Seconds")]
        [TestCase(0.9, 0.4f, TestName = "ExactlyEnoughTime_KeepsTheFull04Seconds")]
        [TestCase(0.7, 0.2f, TestName = "QuickLiner_CutsEarlier")]
        [TestCase(0.4, 0f, TestName = "BallBackToThePitcher_CutsAsSoonAsItLeavesTheFrame")]
        public void HoldsLongEnoughToSeeTheFinish_ButNeverEatsIntoTheCatch(double untilFirstTouch, float expected)
            => Assert.That(MatchLiveController.BattedMinWatchFor(Play(new PitchSegment(0), Batted(untilFirstTouch))), Is.EqualTo(expected).Within(0.01f));

        /// <summary>前へ出された振りは、膝が着く所まで見えるよう0.7秒残す。すぐ捕る打球では、いつもと同じく早く切り替える。</summary>
        [TestCase(2.0, 0.7f)]
        [TestCase(0.7, 0.2f)]
        [TestCase(0.4, 0f)]
        public void ALungingSwing_IsWatchedALittleLonger(double untilFirstTouch, float expected)
            => Assert.That(MatchLiveController.BattedMinWatchFor(Play(new PitchSegment(0), Batted(untilFirstTouch)), true), Is.EqualTo(expected).Within(0.01f));

        [Test]
        public void NoBattedBall_DoesNotHold()
        {
            Assert.That(MatchLiveController.BattedMinWatchFor(null), Is.Zero);
            Assert.That(MatchLiveController.BattedMinWatchFor(Play()), Is.Zero);
            Assert.That(MatchLiveController.BattedMinWatchFor(Play(new PitchSegment(0))), Is.Zero);
        }

        /// <summary>打者が振り終わるまでの時間より長く、球を画面に残す上限より短い。</summary>
        [Test]
        public void TheHoldFitsBetweenTheFinishAndTheSafetyCap()
        {
            Assert.That(MatchLiveController.BattedMinWatchSeconds, Is.GreaterThan(0.2f));
            Assert.That(MatchLiveController.BattedMinWatchSeconds, Is.LessThan(MatchLiveController.BattedHoldSafetyCapSeconds));
        }
    }
}
