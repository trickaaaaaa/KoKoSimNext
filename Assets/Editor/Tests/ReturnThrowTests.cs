using System;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 捕手から投手への返球（issue #3296・<c>DuelStageRig.ReturnThrow.cs</c>）。素体・収録の無い端末では組めないので Ignore する。
    /// </summary>
    public class ReturnThrowTests
    {
        private const float Dt = 1f / 60f;
        private const float WithReturn = DuelStageRig.DefaultPitchInterval + DuelStageRig.ReturnThrowExtraSeconds;
        private const float AfterFoul = DuelStageRig.DefaultPitchInterval + DuelStageRig.FoulReturnExtraSeconds;
        private DuelStageRig _rig;

        [SetUp]
        public void BuildRig() => _rig = NewRig();

        [TearDown]
        public void DisposeRig()
        {
            _rig?.Dispose();
            _rig = null;
        }

        private static DuelStageRig NewRig()
        {
            var rig = new DuelStageRig();
            if (!rig.Available || !rig.CanReturnThrow)
            {
                rig.Dispose();
                Assert.Ignore("返球の収録が無い端末");
            }
            rig.EnsureSize(320, 180);
            return rig;
        }

        /// <summary>1球投げ、<paramref name="until"/> 秒まで進める。<paramref name="each"/> は離してからの秒で毎コマ呼ぶ。</summary>
        private static void Pitch(DuelStageRig rig, bool left, bool returns, DuelPitchOutcome outcome, float flight, float until, Action<float> each = null, float x = 0.05f, float y = 0.75f)
        {
            rig.SetHandedness(false, left);
            rig.ResetForNewPlateAppearance();
            rig.OnPitchWindup(flight);
            int windup = Mathf.RoundToInt(DuelStageRig.WindupSeconds / Dt);
            for (int i = 0; i < windup; i++) rig.Tick(Dt);
            rig.OnPitchReleased(returns ? WithReturn : DuelStageRig.DefaultPitchInterval, outcome, new DuelPitchFlight(x, y, x, y, flight, 0.4f, 0.1f, 135f));
            if (returns) Assert.That(rig.BeginReturnThrow(), Is.True, "返球が始まらない");
            int n = Mathf.RoundToInt(until / Dt);
            for (int i = 1; i <= n; i++) { rig.Tick(Dt); each?.Invoke(i * Dt); }
        }

        [TestCase(false, 0.47f)]
        [TestCase(true, 0.47f)]
        [TestCase(false, 0.66f)]   // 遅い変化球
        public void WalksBack_WithoutSlidingThePlantedFoot_AndKeepsTheNeckUp(bool left, float flight)
        {
            Vector3 l0 = default, r0 = default, r1 = default, l1 = default, prevBall = default, prevHips = default;
            bool lSet = false, rSet = false, r1Set = false, l1Set = false, have = false;
            float slide = 0f, bow = 0f, tilt = 0f, ballStep = 0f, hipStep = 0f, ballAt = 0f, bowAt = 0f, hipAt = 0f, caught = -1f, released = -1f;
            int prevStage = 0;
            var steps = new System.Collections.Generic.List<(float T, float D)>();
            Pitch(_rig, left, true, DuelPitchOutcome.CalledStrike, flight, 3.75f, t =>
            {
                var p = _rig.ReturnPoseForTest(); var s = _rig.ReturnThrowForTest;
                if (s.Pitcher == 1)
                {
                    float u = p.StepU;
                    void Hold(ref Vector3 at, ref bool set, Vector3 now) { if (!set) { at = now; set = true; } slide = Mathf.Max(slide, new Vector2(now.x - at.x, now.z - at.z).magnitude); }
                    if (u > 0.02f && u < 0.30f) Hold(ref l0, ref lSet, p.LeftFoot);
                    if (u > 0.38f && u < 0.64f) Hold(ref r1, ref r1Set, p.RightFoot);
                    if (u > 0.72f && u < 1f) Hold(ref l1, ref l1Set, p.LeftFoot);
                    if (u >= 1f) Hold(ref r0, ref rSet, p.RightFoot);
                }
                if (s.Pitcher >= 1 && s.On)
                {
                    if (Mathf.Abs(p.NeckBowDeg) > bow) { bow = Mathf.Abs(p.NeckBowDeg); bowAt = t; }
                    tilt = Mathf.Max(tilt, Mathf.Abs(p.NeckTiltDeg));
                }
                if (s.Ball == 3 && caught < 0f) caught = t;
                if (have && t > flight + 0.05f)
                {
                    float d = (p.Ball - prevBall).magnitude;
                    if (s.Ball == 2 && released < 0f) released = t;
                    if (s.Ball != 2 && prevStage != 2) steps.Add((t, d));   // 飛んでいる間と、グラブに入るコマは球の速さ
                    if ((p.Hips - prevHips).magnitude > hipStep) { hipStep = (p.Hips - prevHips).magnitude; hipAt = t; }
                }
                prevStage = s.Ball; prevBall = p.Ball; prevHips = p.Hips; have = true;
            });
            // 放す直前の0.12秒は腕の振り（手が1コマ0.3m 動く）なので見ない
            foreach (var (t, d) in steps) if ((t < released - 0.12f || t > released) && d > ballStep) { ballStep = d; ballAt = t; }
            TestContext.WriteLine($"返球: 着いた足のずれ {slide * 100f:F1}cm／うつむき {bow:F1}°（{bowAt:F2}s） 傾き {tilt:F1}°／飛んでいない球の1コマ {ballStep:F2}m（{ballAt:F2}s）／腰の1コマ {hipStep * 100f:F1}cm（{hipAt:F2}s）／受けた {caught:F2}s");
            Assert.That(caught, Is.InRange(2.2f, 2.7f), "投手が返球を受けていない");
            Assert.That(slide, Is.LessThan(0.02f), "後ろへ下がる間、着いている足が滑っている");
            Assert.That(bow, Is.LessThan(2f), "受け取りからセットまでの間に、首がうつむいた");
            Assert.That(tilt, Is.LessThan(2f), "受け取りからセットまでの間に、首が傾いた");
            Assert.That(ballStep, Is.LessThan(0.25f), "持っている球が1コマで跳んだ");
            Assert.That(hipStep, Is.LessThan(0.06f), "投手の体が1コマで跳んだ");
        }

        /// <summary>返球のあとの投球フォームは、返球の無い球のあとと同じ（コマの刻みをそろえて比べる）。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void NextDelivery_IsTheSameForm_AsWithoutTheReturn(bool left)
        {
            var with = new System.Collections.Generic.List<Quaternion[]>(); var without = new System.Collections.Generic.List<Quaternion[]>();
            Pitch(_rig, left, true, DuelPitchOutcome.Take, 0.47f, WithReturn - Dt, t => { if (t > WithReturn - 0.95f) with.Add(_rig.ReturnPoseForTest().Bones); });
            var plain = NewRig(); var home = new Vector3[2];   // 捕手の立ち位置の基準（返球なし・あり）
            try { Pitch(plain, left, false, DuelPitchOutcome.Take, 0.47f, DuelStageRig.DefaultPitchInterval - Dt, t => { if (t > DuelStageRig.DefaultPitchInterval - 0.95f) without.Add(plain.ReturnPoseForTest().Bones); }); }
            finally { home[0] = plain.CatcherBaseForTest; plain.Dispose(); }
            home[1] = _rig.CatcherBaseForTest;
            float worst = 0f; int at = 0, bone = 0, n = Mathf.Min(with.Count, without.Count);
            Assert.That(n, Is.GreaterThan(40));
            for (int i = 0; i < n; i++)
                for (int k = 0; k < with[i].Length; k++)
                {
                    float d = Quaternion.Angle(with[with.Count - n + i][k], without[without.Count - n + i][k]);
                    if (d > worst) { worst = d; at = i; bone = k; }
                }
            TestContext.WriteLine($"返球: フォームの差 {worst:F2}°（{at}コマ目・骨{bone}）");
            Assert.That(worst, Is.LessThan(1f), "返球のあとの投球フォームが、いつもと違う");
            Assert.That((home[1] - home[0]).magnitude, Is.LessThan(0.002f), "返球のあと、捕手の立ち位置の基準がずれている");
        }

        /// <summary>途中で場面が切れたら、投手はセット、捕手は構え、球は投手の手へ戻る。</summary>
        [Test]
        public void Interrupted_ReturnsEveryoneToTheirPlaces([Values(0.60f, 0.90f, 1.45f, 2.00f, 2.50f, 3.00f, 3.50f)] float at, [Values("伝令", "攻撃の伝令", "俯瞰へ", "打席の頭", "左右の入れ替え")] string how)
        {
            Pitch(_rig, false, true, DuelPitchOutcome.SwingMiss, 0.47f, at);
            Assert.That(_rig.ReturnThrowActive, Is.True, "前提: 返球の途中");
            switch (how)
            {
                case "伝令": _rig.BeginTimeoutScene(true); for (int i = 0; i < 30; i++) _rig.Tick(Dt); _rig.EndTimeoutScene(); _rig.ResetPitcherToSetAfterTimeoutScene(); break;
                case "攻撃の伝令": _rig.BeginOffenseTimeoutScene(); for (int i = 0; i < 30; i++) _rig.Tick(Dt); _rig.EndTimeoutScene(); _rig.ResetPitcherToSetAfterTimeoutScene(); break;
                case "俯瞰へ": _rig.HideBall(); _rig.ResetForNewPlateAppearance(); break;
                case "打席の頭": _rig.ResetForNewPlateAppearance(); break;
                default: _rig.SetHandedness(false, true); break;
            }
            Assert.That(_rig.ReturnThrowActive, Is.False, "返球が続いている");
            for (int i = 0; i < 120; i++) _rig.Tick(Dt);   // 捕った形で判定を待っている捕手が、自分で構えへ戻るまで
            var p = _rig.ReturnPoseForTest();
            Assert.That(p.CatcherAtStance, Is.True, "捕手が構えに戻っていない");
            Assert.That(p.BallInPitcherHand, Is.True, "球が投手の手に戻っていない");
            Assert.That(p.PitcherAtSet, Is.True, "投手がセットに戻っていない");
        }

        /// <summary>投手板は、投手の立つ面からわずかに出るだけ（厚いと足が板の中へ埋まって見える）。</summary>
        [Test]
        public void Rubber_LiesAlmostFlush_WithTheMound()
        {
            var rubber = GameObject.Find("pitcher_rubber");
            if (rubber == null) Assert.Ignore("焼いた球場が無い端末");
            var b = rubber.GetComponent<MeshRenderer>().bounds; float stage = rubber.transform.root.position.y;
            Assert.That(b.min.y - stage, Is.EqualTo(0.254f).Within(0.005f), "板がマウンドの面から離れている");
            Assert.That(b.size.y, Is.InRange(0.005f, 0.02f), "板が厚く、足が埋まって見える");
        }

        [Test]
        public void OnlyCaughtPitchesAndFouls_AtNormalSpeed_ShowTheReturn()
        {
            foreach (DuelPitchOutcome o in Enum.GetValues(typeof(DuelPitchOutcome)))
            {
                bool caught = o is DuelPitchOutcome.Take or DuelPitchOutcome.CalledStrike or DuelPitchOutcome.SwingMiss or DuelPitchOutcome.FoulContact;
                Assert.That(MatchLiveController.ReturnsBall(o, 1f, false), Is.EqualTo(caught), o + " の球で返球を見せるか");
                Assert.That(MatchLiveController.ReturnsBall(o, 2f, false), Is.False, "2倍速では返球を見せない");
                Assert.That(MatchLiveController.ReturnsBall(o, 2f, false, longGap: true), Is.EqualTo(caught), "バントが決まらず間を空ける球は、2倍速でも返球を見せる（issue #3547）");
                Assert.That(MatchLiveController.ReturnsBall(o, 4f, false, longGap: true), Is.False, "4倍速では見せない");
                Assert.That(MatchLiveController.ReturnsBall(o, 1f, true), Is.False, "盗塁・挟殺・守備ビューのファウルが続く球では返球を見せない");
            }
        }

        /// <summary>ファウルのあとに采配カードを押せる時間は、見逃しのあとより短くない（issue #3525）。</summary>
        [Test]
        public void AfterAFoul_ThereIsNoLessTimeToGiveOrders()
            => Assert.That(MatchLiveController.ReturnThrowExtraFor(DuelPitchOutcome.FoulContact), Is.GreaterThanOrEqualTo(MatchLiveController.ReturnThrowExtraFor(DuelPitchOutcome.CalledStrike)));

        /// <summary>
        /// ファウルのあと: 投手はセットへ飛ばずに受けるまで見て待ち、球は捕手の右手から出て投手のグラブに入り、振りかぶる前にセットに入る。
        /// 打球がまだ画面に見えている間は、新しい球を出さない（球は1つしか描かない）。
        /// </summary>
        [TestCase(false, "飛んで消える")]
        [TestCase(true, "飛んで消える")]
        [TestCase(false, "足元に残る")]     // しばらく画面に見えている
        [TestCase(false, "打球の記録なし")]
        public void AfterAFoul_TheCatcherThrowsANewBall(bool left, string kind)
        {
            _rig.SetHandedness(false, left);
            _rig.ResetForNewPlateAppearance();
            _rig.OnPitchWindup(0.47f);
            for (int i = 0; i < Mathf.RoundToInt(DuelStageRig.WindupSeconds / Dt); i++) _rig.Tick(Dt);
            var batted = kind == "打球の記録なし" ? null : kind == "足元に残る"
                ? new KokoSim.Engine.Match.Timeline.Playback.ArcSegment(0, 0, 0, 1.9, -0.6, 1.2, 0.5)
                : new KokoSim.Engine.Match.Timeline.Playback.ArcSegment(0, 0, 0, 1.0, -30, 8, 12);
            _rig.OnPitchReleased(AfterFoul, DuelPitchOutcome.FoulContact, new DuelPitchFlight(0.05f, 0.75f, 0.05f, 0.75f, 0.47f, 0.4f, 0.1f, 135f), batted);
            Assert.That(_rig.BeginReturnThrow(), Is.True, "ファウルのあとの返球が始まらない");
            float set = -1f, cut = -1f, received = -1f, shownUntil = 0f, newBall = -1f, step = 0f; bool early = false; Vector3 prev = default; int prevBall = 0;
            for (int i = 1; i <= Mathf.RoundToInt(AfterFoul / Dt); i++)
            {
                _rig.Tick(Dt);
                float t = i * Dt; var s = _rig.ReturnThrowForTest; var p = _rig.ReturnPoseForTest();
                if (_rig.BattedBallShowing) { shownUntil = t; if (s.Ball > 0) early = true; }
                if (s.On && s.Pitcher == 0 && t > 1f && p.PitcherAtSet) Assert.Fail($"{t:F2}秒: 受ける前に投手がセットの姿勢へ飛んだ");
                if (newBall < 0f && s.Ball > 0) newBall = t;
                if (received < 0f && s.Ball == 3) received = t;
                if (set < 0f && s.Pitcher == 3) set = t;
                if (cut < 0f && _rig.HasCutToNextWindup) cut = t;
                if (prevBall >= 1 && s.Ball == prevBall && s.Ball == 2) step = Mathf.Max(step, (p.Ball - prev).magnitude);
                prev = p.Ball; prevBall = s.Ball;
            }
            TestContext.WriteLine($"返球: ファウル 打球が見えた{shownUntil:F2} 新しい球{newBall:F2} 受けた{received:F2} セット{set:F2} 振りかぶり{cut:F2} 1コマ{step:F2}m");
            Assert.That(early, Is.False, "打球が見えている間に新しい球が出た");
            if (kind == "足元に残る") Assert.That(shownUntil, Is.GreaterThan(1.8f), "まだ見えている打球を、途中で消して新しい球に替えた");
            Assert.That(received, Is.GreaterThan(newBall).And.LessThan(set));
            Assert.That(set, Is.LessThan(cut), "セットに入る前に振りかぶった");
            Assert.That(cut, Is.EqualTo(AfterFoul - DuelStageRig.WindupSeconds).Within(0.05f), "采配カードを押せる時間が、足した間と合わない");
            Assert.That(step, Is.LessThan(0.6f), "球が飛んでいる間に跳んだ");
        }

        /// <summary>バントが決まらず考える間を空けた球（issue #3547）: 投手は返球を受けたあと、足した間だけ球を持ったセットで待ち、ちょうど延ばした時刻に振りかぶる。</summary>
        [Test]
        public void WhenTheGapIsStretched_ThePitcherWaitsAtSet_AndTheWindupMovesByTheSameAmount(
            [Values(false, true)] bool left, [Values(DuelPitchOutcome.SwingMiss, DuelPitchOutcome.CalledStrike, DuelPitchOutcome.FoulContact)] DuelPitchOutcome outcome)
        {
            float gap = outcome == DuelPitchOutcome.FoulContact ? AfterFoul : WithReturn;
            _rig.SetHandedness(false, left); _rig.ResetForNewPlateAppearance(); _rig.OnPitchWindup(0.47f);
            for (int i = 0; i < Mathf.RoundToInt(DuelStageRig.WindupSeconds / Dt); i++) _rig.Tick(Dt);
            _rig.OnPitchReleased(gap, outcome, new DuelPitchFlight(0.05f, 0.75f, 0.05f, 0.75f, 0.47f, 0.4f, 0.1f, 135f));
            Assert.That(_rig.BeginReturnThrow(), Is.True, "返球が始まらない");
            float extra = MatchLiveController.BuntThinkExtra(1f, gap, _rig.CallMomentSeconds), call = _rig.CallMomentSeconds, set = -1f, cut = -1f;
            Assert.That(extra, Is.GreaterThan(0.5f), "前提: 間が足りず、足すことになる");
            _rig.ShiftNextRelease(extra);
            for (int i = 1; i <= Mathf.RoundToInt((gap + extra) / Dt) && cut < 0f; i++)
            {
                _rig.Tick(Dt); float t = i * Dt; var p = _rig.ReturnPoseForTest();
                if (_rig.HasCutToNextWindup) { cut = t; break; }
                if (set < 0f && _rig.ReturnThrowForTest.Pitcher == 3) set = t;
                if (set >= 0f && t > set + 0.4f)
                {
                    Assert.That(p.PitcherAtSet, Is.True, $"{t:F2}秒: 投手がセットで止まっていない");
                    Assert.That(p.BallInPitcherHand, Is.True, $"{t:F2}秒: 球が投手の手に無い");
                }
            }
            Assert.That(set, Is.InRange(0f, cut - 0.5f), "セットに入って待つ");
            Assert.That(cut - call, Is.EqualTo(MatchLiveController.BuntThinkSeconds).Within(0.05f), "判定から次の球の動きまで");
        }

        /// <summary>守備ビューから打席の途中へ戻ったら、投手は球を持ったセットで待つ（投げ終わりの続きを動かさない・勝手に振りかぶらない）。</summary>
        [Test]
        public void BackFromTheFieldView_ThePitcherWaitsAtSet([Values(0.3f, 0.9f, 1.8f)] float leftAt)
        {
            Pitch(_rig, false, false, DuelPitchOutcome.FoulContact, 0.47f, leftAt);
            _rig.SettlePitcherAfterFieldView();
            for (float t = 0f; t < 2.0f; t += Dt)
            {
                var p = _rig.ReturnPoseForTest();
                Assert.That(p.PitcherAtSet, Is.True, $"{t:F2}秒: 投手がセットで止まっていない");
                Assert.That(p.BallInPitcherHand, Is.True, $"{t:F2}秒: 球が投手の手に無い");
                Assert.That(_rig.HasCutToNextWindup, Is.False, $"{t:F2}秒: 前の球の予約で振りかぶった");
                _rig.Tick(Dt);
            }
        }

        /// <summary>最後の球（次の球の予約が無い）と、捕手が捕らない球では始まらない。</summary>
        [TestCase(-1f, DuelPitchOutcome.CalledStrike)]
        [TestCase(WithReturn, DuelPitchOutcome.InPlayContact)]
        [TestCase(WithReturn, DuelPitchOutcome.NotCaught)]
        public void DoesNotStart_WhenTheCatcherHasNoBallToReturn(float nextIn, DuelPitchOutcome outcome)
        {
            _rig.ResetForNewPlateAppearance();
            _rig.OnPitchWindup(0.47f);
            for (int i = 0; i < 78; i++) _rig.Tick(Dt);
            _rig.OnPitchReleased(nextIn, outcome, new DuelPitchFlight(0.05f, 0.75f, 0.05f, 0.75f, 0.47f, 0.4f, 0.1f, 135f));
            Assert.That(_rig.BeginReturnThrow(), Is.False);
        }
    }
}
