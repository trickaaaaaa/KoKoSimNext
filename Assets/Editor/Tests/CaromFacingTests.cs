using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Unity.Match;
using NUnit.Framework;

namespace KokoSim.EditorTests
{
    /// <summary>フェンスの跳ね返りを待つ外野手の向き（issue #2395）。当たる少し前から捕るまで、フェンス側を向く。</summary>
    public sealed class CaromFacingTests
    {
        private static readonly PlaybackVec Hit = new PlaybackVec(0, 118);

        [TestCase(3.6f)]
        [TestCase(4.0f)]
        [TestCase(4.9f)]
        public void BetweenTheFenceHitAndTheCatch_FacesTheFence(float t)
        {
            Assert.IsTrue(DuelStageRig.TryCaromWatchYaw(4f, Hit, 5f, new PlaybackVec(0, 112), t, out var yaw));
            Assert.AreEqual(0f, yaw, 0.01f);   // 0°＝中堅方向（本塁は180°）
        }

        [TestCase(3.4f)]   // まだ早い＝従来の向き
        [TestCase(5.0f)]   // 捕った瞬間から送球の向きへ
        public void OutsideTheWindow_LeavesTheFacingAlone(float t)
            => Assert.IsFalse(DuelStageRig.TryCaromWatchYaw(4f, Hit, 5f, new PlaybackVec(0, 112), t, out _));

        /// <summary>捕る収録はグラブが体の正面にある＝グラブを球へ向けても体がフェンス側を向いたまま（横へ動く収録は約72°ずれる）。</summary>
        [TestCase(0f)]
        [TestCase(5f)]
        public void CatchClip_KeepsTheBodyTowardTheBall(float speedMps)
            => Assert.Less(DuelStageRig.CaromBodyOffsetDegForTest(speedMps), 30f);

        /// <summary>捕ってからの振り返りは1コマ（12fps）で45°を超えず、0.3秒で回り切る。その後は通常の速さ。</summary>
        [Test]
        public void TurningToThrow_IsSpreadOverSeveralFrames()
        {
            const float turn = 110f, normal = 1200f, frame = 1f / 12f;
            float left = turn;
            for (float t = 0f; t < 0.3f; t += frame)
            {
                float step = DuelStageRig.CaromTurnRate(turn, t, normal) * frame;
                Assert.LessOrEqual(step, 45f);
                left -= step;
            }
            Assert.LessOrEqual(left, 0.5f);
            Assert.AreEqual(normal, DuelStageRig.CaromTurnRate(turn, 0.31f, normal));
        }

        [Test]
        public void StandingAtTheHitPoint_StillFacesAwayFromHome()
        {
            Assert.IsTrue(DuelStageRig.TryCaromWatchYaw(4f, Hit, 5f, new PlaybackVec(0, 117.8), 4.5f, out var yaw));
            Assert.AreEqual(0f, yaw, 0.01f);
        }
    }
}
