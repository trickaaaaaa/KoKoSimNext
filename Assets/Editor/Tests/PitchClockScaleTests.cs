using KokoSim.Unity.Match;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 倍速ごとの「采配カードを押せる実時間」の固定（issue #2120）。2倍速のときだけ、判定から次球の投手モーション開始までの
    /// 球間の時計を落として1倍速の3/4を残す。0.5/1/4倍速は従来のまま。
    /// </summary>
    public class PitchClockScaleTests
    {
        // 判定（球審のコール）から受付締切（次球の投手モーション開始）までのプレー時間。
        // リリース間隔3.6秒−振りかぶり1.30秒−判定の時刻（約1.0秒）≒1.3秒（1倍速の実時間と同じ）
        private const float AcceptPlaySeconds = 1.3f;

        [TestCase(0.5f, 2.6f)]
        [TestCase(1f, 1.3f)]
        [TestCase(2f, 0.975f)]
        [TestCase(4f, 0.325f)]
        public void AcceptRealSeconds_PerSpeed(float speed, float expected)
        {
            Assert.AreEqual(expected, MatchLiveController.TacticsAcceptRealSeconds(speed, AcceptPlaySeconds), 1e-4f);
        }

        [Test]
        public void At2x_KeepsThreeQuartersOf1xAcceptTime_InTargetRange()
        {
            var x1 = MatchLiveController.TacticsAcceptRealSeconds(1f, AcceptPlaySeconds);
            var x2 = MatchLiveController.TacticsAcceptRealSeconds(2f, AcceptPlaySeconds);
            Assert.AreEqual(0.75f, x2 / x1, 1e-4f);
            Assert.That(x2, Is.InRange(0.9f, 1.0f));
        }

        [TestCase(0.5f)]
        [TestCase(1f)]
        [TestCase(2f)]
        [TestCase(4f)]
        public void OutsideAcceptWindow_ClockFollowsSpeedButton(float speed)
        {
            Assert.AreEqual(speed, MatchLiveController.PitchClockScale(speed, false), 1e-6f);
        }

        [TestCase(0.5f)]
        [TestCase(1f)]
        [TestCase(4f)]
        public void InsideAcceptWindow_OnlyTwoTimesChanges(float speed)
        {
            Assert.AreEqual(speed, MatchLiveController.PitchClockScale(speed, true), 1e-6f);
        }

        // issue #2927: 振りかぶりから描く球（初球・守備ビュー帰り・継投後）はリリース前を締め切る
        [Test]
        public void Accepting_ClosedWhileFirstPitchWindupPending_ReopensAtRelease()
        {
            Assert.IsFalse(MatchLiveController.IsTacticsAccepting(true, true, false, true));
            Assert.IsTrue(MatchLiveController.IsTacticsAccepting(true, true, false, false));
            Assert.IsFalse(MatchLiveController.IsTacticsAccepting(true, true, true, false));
            Assert.IsTrue(MatchLiveController.IsTacticsAccepting(false, true, false, true));
            Assert.IsTrue(MatchLiveController.IsTacticsAccepting(true, false, false, true));
        }
    }
}
