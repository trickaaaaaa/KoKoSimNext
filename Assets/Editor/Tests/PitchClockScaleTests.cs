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

        /// <summary>守備ビュー（大きなファウル・盗塁・暴投）から打席の途中へ戻ったら、打席の頭と同じだけ待ってから投げる（issue #3525）。</summary>
        [TestCase(true, false, 1f, 1.8f)]
        [TestCase(false, false, 1f, 0f)]
        [TestCase(false, true, 1f, 1.8f)]
        [TestCase(false, true, 2f, 1.8f)]
        [TestCase(false, true, 4f, 0f)]   // 4倍速は流す速さ＝待たない
        public void WindowHold_AfterTheFieldView(bool paHead, bool backFromField, float speed, float expected)
            => Assert.AreEqual(expected, MatchLiveController.WindowHoldSeconds(paHead, backFromField, speed, 1.8f), 1e-6f);

        // issue #3547: 自分で出したバントが決まらなかった球のあと、判定から次の球の動きまでを5秒にそろえる
        [TestCase(1.09f, 5.1f)]   // 空振り
        [TestCase(0.73f, 5.1f)]   // 見逃し・ボール
        [TestCase(0.45f, 5.7f)]   // ファウル
        [TestCase(1.09f, 3.6f)]   // 返球の収録が無い端末
        public void AfterAnUndecidedBunt_FiveSecondsToThink(float callAt, float interval)
        {
            foreach (var speed in new[] { 0.5f, 1f, 2f })
            {
                float next = interval + MatchLiveController.BuntThinkExtra(speed, interval, callAt), accept = next - DuelStageRig.WindupSeconds - callAt;
                Assert.AreEqual(5f, accept, 1e-4f);
            }
            Assert.AreEqual(3.75f, MatchLiveController.TacticsAcceptRealSeconds(2f, 5f), 1e-4f, "2倍速は等速の3/4");
        }

        [Test]
        public void AfterAnUndecidedBunt_NothingIsAdded_At4x_OrWhenThereIsAlreadyEnoughTime()
        {
            Assert.AreEqual(0f, MatchLiveController.BuntThinkExtra(4f, 5.1f, 1.09f));
            Assert.AreEqual(0f, MatchLiveController.BuntThinkExtra(1f, 9f, 1.09f), "縮めはしない");
        }

        /// <summary>守備ビューから戻ったあとの待ちも、実時間は同じ（窓の時計は速度ボタンの倍率で進む）。</summary>
        [TestCase(1f, 5f)]
        [TestCase(2f, 3.75f)]
        public void AfterAnUndecidedBunt_TheHoldAfterTheFieldViewIsTheSame(float speed, float real)
            => Assert.AreEqual(real, MatchLiveController.BuntThinkHoldSeconds(speed) / speed, 1e-4f);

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

        /// <summary>膝をつく振りのあと（issue #3636）: 打者が構えに戻ってから、投手が動き出す。等速・2倍速は足し、4倍速は今のまま。</summary>
        [Test]
        public void LungeWait_HoldsThePitcherUntilTheBatterIsBack([Values(0.5f, 1f, 2f)] float speed, [Values(false, true)] bool foul)
        {
            float callAt = 1.09f, interval = DuelStageRig.DefaultPitchInterval + (foul ? DuelStageRig.FoulReturnExtraSeconds : DuelStageRig.ReturnThrowExtraSeconds);
            float next = interval + MatchLiveController.LungeWaitExtra(speed, interval, callAt);
            Assert.GreaterOrEqual(next - DuelStageRig.WindupSeconds, callAt + DuelStageRig.LungeRecoverSeconds - 1e-3f, "投手の動き出しが、打者の立ち上がりより先");
            Assert.GreaterOrEqual(next, interval, "縮めはしない");
        }

        [Test]
        public void LungeWait_LeavesFastSpeedAndLongGapsAlone()
        {
            Assert.AreEqual(0f, MatchLiveController.LungeWaitExtra(4f, 2f, 1.09f), "4倍速は今のまま");
            Assert.AreEqual(0f, MatchLiveController.LungeWaitExtra(1f, 20f, 1.09f), "もう十分長い間は足さない");
        }
    }
}
