using System.Collections.Generic;
using System.IO;
using System.Linq;
using KokoSim.EditorTools;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>投球フォーム（土台からのずれ）と、開発用の投球フォームエディター。</summary>
    public class PitchingFormTests
    {
        private static PitchingFormPose Shift(Vector3 move = default, Vector3 turn = default, float swivel = 0f)
            => new PitchingFormPose { Move = move, Turn = turn, Swivel = swivel };

        private static PitchingForm Form(PitchingFormPart part, float t, PitchingFormPose pose, bool sidearm = false)
        {
            var f = new PitchingForm { Sidearm = sidearm };
            f.SetKey(part, t, pose);
            return f;
        }

        private static DuelStageRig NewRig(bool left = false)
        {
            var rig = new DuelStageRig();
            if (!rig.Available) { rig.Dispose(); Assert.Ignore("DuelStageRig が組めない（素体・収録が無い端末）"); }
            rig.EnsureSize(64, 48);
            rig.SetHandedness(false, left);
            rig.Tick(0.001f);
            return rig;
        }

        // ===== キーのつなぎ方 =====

        [Test]
        public void Keys_AreHit_AndTheCurveNeverOvershoots()
        {
            var f = new PitchingForm();
            var keys = new[] { (2.0f, 0.10f), (2.4f, 0.30f), (2.6f, 0.30f), (3.0f, -0.20f), (3.6f, -0.05f) };
            foreach (var (t, v) in keys) f.SetKey(PitchingFormPart.Hips, t, Shift(new Vector3(0f, v, 0f)));
            foreach (var (t, v) in keys) Assert.AreEqual(v, f.Evaluate(PitchingFormPart.Hips, PitchingForm.Snap(t)).Move.y, 1e-4f);

            var all = new List<(float T, float V)> { (PitchingForm.StartTime, 0f) };
            all.AddRange(keys.Select(k => (PitchingForm.Snap(k.Item1), k.Item2)));
            all.Add((PitchingForm.EndTime, 0f));
            for (int i = 1; i < all.Count; i++)
                for (float u = 0f; u <= 1f; u += 0.05f)
                {
                    float v = f.Evaluate(PitchingFormPart.Hips, Mathf.Lerp(all[i - 1].T, all[i].T, u)).Move.y;
                    Assert.That(v, Is.InRange(Mathf.Min(all[i - 1].V, all[i].V) - 1e-4f, Mathf.Max(all[i - 1].V, all[i].V) + 1e-4f), "キーの値からはみ出した");
                }
        }

        /// <summary>ひじの向きは近いほうへ回ってつながる＝170度から−170度へは20度だけ動き、途中で腕が1回転しない。</summary>
        [Test]
        public void Swivel_TakesTheShortWayRound()
        {
            var f = Form(PitchingFormPart.GloveArm, 2.4f, Shift(swivel: 100f));
            f.SetKey(PitchingFormPart.GloveArm, 2.5f, Shift(swivel: 170f));
            f.SetKey(PitchingFormPart.GloveArm, 2.6f, Shift(swivel: -170f));
            f.SetKey(PitchingFormPart.GloveArm, 2.7f, Shift(swivel: -120f));
            float Angle(float t) => f.Evaluate(PitchingFormPart.GloveArm, t).Swivel;
            Assert.AreEqual(0f, Mathf.DeltaAngle(-170f, Angle(PitchingForm.Snap(2.6f))), 1e-3f, "キーの値を通る");
            Assert.AreEqual(0f, Mathf.DeltaAngle(180f, Angle((PitchingForm.Snap(2.5f) + PitchingForm.Snap(2.6f)) * 0.5f)), 6f, "間は180度のあたり");
            for (float t = 2.4f; t < 2.7f; t += 1f / 240f)
                Assert.That(Mathf.DeltaAngle(Angle(t), Angle(t + 1f / 240f)), Is.InRange(-0.01f, 6f), t + "秒で逆へ回った");
        }

        /// <summary>両端は必ず土台の形＝セットや次の球とのつなぎ目で体が跳ばない。途中でも速さが急に変わらない。</summary>
        [Test]
        public void Curve_StartsAndEndsAtTheBase_Smoothly()
        {
            var f = Form(PitchingFormPart.Chest, 2.5f, Shift(turn: new Vector3(20f, 0f, 30f)));
            f.SetKey(PitchingFormPart.Chest, 3.0f, Shift(turn: new Vector3(35f, 10f, 10f)));
            Assert.IsTrue(f.Evaluate(PitchingFormPart.Chest, PitchingForm.StartTime).IsZero);
            Assert.IsTrue(f.Evaluate(PitchingFormPart.Chest, PitchingForm.EndTime).IsZero);
            Assert.IsTrue(f.Evaluate(PitchingFormPart.Head, 2.5f).IsZero, "触っていない場所が動いた");
            const float h = 1f / 240f;
            for (float t = PitchingForm.StartTime; t < PitchingForm.EndTime - 2f * h; t += h)
            {
                var a = f.Evaluate(PitchingFormPart.Chest, t).Turn; var b = f.Evaluate(PitchingFormPart.Chest, t + h).Turn; var c = f.Evaluate(PitchingFormPart.Chest, t + 2f * h).Turn;
                Assert.Less((c - 2f * b + a).magnitude, 0.05f, t + "秒で折れ曲がった");
            }
        }

        [Test]
        public void Keys_StayInOrder_OnOneFrameGrid()
        {
            var f = new PitchingForm();
            var a = f.SetKey(PitchingFormPart.Head, 2.5f, default);
            var b = f.SetKey(PitchingFormPart.Head, 3.0f, default);
            Assert.AreSame(a, f.SetKey(PitchingFormPart.Head, 2.503f, Shift(turn: Vector3.up)), "同じコマにキーが2つできた");
            f.MoveKey(PitchingFormPart.Head, a, 3.4f);
            Assert.AreEqual(b.Time - PitchingForm.MinGap, a.Time, 1e-4f, "隣のキーを追い越した");
            f.MoveKey(PitchingFormPart.Head, a, 0f);
            Assert.Greater(a.Time, PitchingForm.StartTime);
            f.MoveKey(PitchingFormPart.Head, b, 99f);
            Assert.Less(b.Time, PitchingForm.EndTime);
            f.RemoveKey(PitchingFormPart.Head, a.Time);
            Assert.AreEqual(1, f.Find(PitchingFormPart.Head).Keys.Count);
        }

        [Test]
        public void Turn_RoundTrips()
        {
            foreach (var turn in new[] { new Vector3(30f, 0f, 0f), new Vector3(0f, -80f, 0f), new Vector3(10f, 45f, -60f), Vector3.zero })
                Assert.Less((PitchingFormPose.ToTurn(PitchingFormPose.ToRotation(turn)) - turn).magnitude, 0.01f);
            // x＝前へ倒す・y＝利き腕側へひねる・z＝利き腕側へ倒す
            Assert.Greater((PitchingFormPose.ToRotation(new Vector3(30f, 0f, 0f)) * Vector3.up).z, 0.4f);
            Assert.Greater((PitchingFormPose.ToRotation(new Vector3(0f, 30f, 0f)) * Vector3.forward).x, 0.4f);
            Assert.Greater((PitchingFormPose.ToRotation(new Vector3(0f, 0f, 30f)) * Vector3.up).x, 0.4f);
        }

        // ===== ファイル =====

        [Test]
        public void File_KeepsEverything_AndNamesTheParts()
        {
            var f = Form(PitchingFormPart.StrideLeg, 2.6f, Shift(new Vector3(0.1f, 0.2f, 0.3f), new Vector3(1f, 2f, 3f), 4f), sidearm: true);
            f.SetKey(PitchingFormPart.Head, 3f, Shift(turn: Vector3.one));
            var json = f.ToJson();
            StringAssert.Contains("StrideLeg", json);
            var back = PitchingForm.FromJson(json);
            Assert.IsTrue(back.Sidearm);
            Assert.AreEqual(f.Evaluate(PitchingFormPart.StrideLeg, 2.6f), back.Evaluate(PitchingFormPart.StrideLeg, 2.6f));
            Assert.AreEqual(Vector3.one, back.Evaluate(PitchingFormPart.Head, 3f).Turn);
            Assert.IsNull(PitchingForm.FromJson("こわれた"));
            Assert.IsNull(PitchingForm.FromJson(""));
        }

        [Test]
        public void SavedForms_AllLoad_AndNamesAreClean()
        {
            foreach (var n in PitchingFormFiles.Names()) Assert.IsNotNull(PitchingFormFiles.Load(n), n + " が読めない");
            Assert.AreEqual("サイド改", PitchingFormFiles.CleanName(" サイド/改? "));
            Assert.IsFalse(File.Exists(PitchingFormFiles.PathOf(PitchingFormFiles.FreeName("サイド"))));
        }

        // ===== 骨への当て方 =====

        /// <summary>キーの無いフォームは、いつもの投げ方と同じ形。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void NoKeys_ChangeNothing(bool sidearm)
        {
            using var rig = NewRig();
            rig.SetPitcherSidearm(sidearm);
            foreach (var t in new[] { 0f, 1.75f, 2.4f, 2.97f, 3.6f, 4.55f })
            {
                rig.SetPitchingForm(null);
                rig.PosePitcherAt(0f); rig.PosePitcherAt(t);
                var a = AllBones(rig);
                rig.SetPitchingForm(new PitchingForm { Sidearm = sidearm });
                rig.PosePitcherAt(0f); rig.PosePitcherAt(t);
                var b = AllBones(rig);
                for (int i = 0; i < a.Count; i++)
                {
                    Assert.Less(Vector3.Distance(a[i].position, b[i].position), 1e-4f, t + "秒");
                    Assert.Less(Quaternion.Angle(a[i].rotation, b[i].rotation), 0.05f, t + "秒");
                }
            }
        }

        /// <summary>置いた所へ手が行く。左投手は鏡写しで、同じ値が「利き腕側」のまま。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void Hand_GoesWhereItIsPut_OnBothHands(bool left)
        {
            using var rig = NewRig(left);
            var move = new Vector3(0.12f, -0.15f, 0.05f);
            float t = PitchingForm.Snap(2.2f);   // 腕が曲がっていて、どこへでも届く所
            rig.PosePitcherAt(0f); rig.PosePitcherAt(t);
            var before = Bone(rig, HumanBodyBones.RightHand);
            var frame = rig.PitcherFrame;
            rig.SetPitchingForm(Form(PitchingFormPart.ThrowArm, t, Shift(move)));
            rig.PosePitcherAt(0f); rig.PosePitcherAt(t);
            Assert.Less((frame.ToForm(Bone(rig, HumanBodyBones.RightHand) - before) - move).magnitude, 0.005f);
            Assert.AreEqual(left ? 1f : -1f, Mathf.Sign(frame.Side.x), "三塁側（-x）が右投手の利き腕側");
        }

        /// <summary>腰を下げて回しても、地面の足は動かない。頭は捕手を見たまま。</summary>
        [Test]
        public void MovingTheHips_KeepsTheFeetAndTheGaze()
        {
            using var rig = NewRig();
            const float t = 2.7f;
            rig.PosePitcherAt(t);
            Vector3 pivot = Bone(rig, HumanBodyBones.RightFoot), stride = Bone(rig, HumanBodyBones.LeftFoot), hips = Bone(rig, HumanBodyBones.Hips);
            var head = rig.PitcherAnimator.GetBoneTransform(HumanBodyBones.Head).rotation;
            var f = Form(PitchingFormPart.Hips, t, Shift(new Vector3(0f, -0.10f, 0f), new Vector3(0f, 0f, 8f)));
            rig.SetPitchingForm(f);
            rig.PosePitcherAt(0f); rig.PosePitcherAt(t);
            float w = f.Evaluate(PitchingFormPart.Hips, t).Move.y;
            Assert.AreEqual(w, Bone(rig, HumanBodyBones.Hips).y - hips.y, 0.002f);
            Assert.Less(Vector3.Distance(pivot, Bone(rig, HumanBodyBones.RightFoot)), 0.01f, "軸足が滑った");
            Assert.Less(Vector3.Distance(stride, Bone(rig, HumanBodyBones.LeftFoot)), 0.01f, "踏み出した足が滑った");
            Assert.Less(Quaternion.Angle(head, rig.PitcherAnimator.GetBoneTransform(HumanBodyBones.Head).rotation), 1f, "頭が捕手から外れた");
        }

        /// <summary>少しずつ送っても、頭からやり直しても、同じ姿勢になる（再生と、止めて直すときで形が違わない）。</summary>
        [Test]
        public void SteppingAndSeeking_GiveTheSamePose()
        {
            using var rig = NewRig();
            rig.SetPitchingForm(Form(PitchingFormPart.ThrowArm, 2.8f, Shift(new Vector3(0.2f, -0.2f, 0f))));
            rig.PosePitcherAt(PitchingForm.StartTime);
            for (float t = PitchingForm.StartTime; t < 2.8f; t += 1f / 60f) rig.PosePitcherAt(t);
            rig.PosePitcherAt(2.8f);
            var a = Bone(rig, HumanBodyBones.RightHand);
            rig.PosePitcherAt(0f); rig.PosePitcherAt(2.8f);
            Assert.Less(Vector3.Distance(a, Bone(rig, HumanBodyBones.RightHand)), 0.01f);
        }

        /// <summary>どの時刻から飛んできても、立ち位置まで同じになる（測り直すたびに投手が横へずれていた・最大36cm）。</summary>
        [Test]
        public void Jumping_FromAnyTime_LandsOnTheSameSpot()
        {
            using var rig = NewRig();
            rig.PosePitcherAt(0f); rig.PosePitcherAt(2.6f);
            Vector3 foot = Bone(rig, HumanBodyBones.RightFoot), hand = Bone(rig, HumanBodyBones.RightHand);
            foreach (var from in new[] { 4.5f, 3.2f, 2.97f, 1.75f, 5.5f })
            {
                rig.PosePitcherAt(from); rig.PosePitcherAt(2.6f);
                Assert.Less(Vector3.Distance(foot, Bone(rig, HumanBodyBones.RightFoot)), 0.005f, from + "秒から飛ぶと軸足がずれる");
                Assert.Less(Vector3.Distance(hand, Bone(rig, HumanBodyBones.RightHand)), 0.005f, from + "秒から飛ぶと手がずれる");
            }
            var first = rig.SamplePitchingForm(new PitchingForm());
            rig.PosePitcherAt(3.4f);
            var again = rig.SamplePitchingForm(new PitchingForm());
            for (int i = 0; i < first.Count; i++) Assert.Less(Vector3.Distance(first[i].ThrowHand, again[i].ThrowHand), 0.005f, "測り直すと通り道がずれる");
        }

        /// <summary>試合の流れ（振りかぶり→リリース）の中でもフォームが効き、球はその手から出る。</summary>
        [Test]
        public void Form_WorksInTheRealFlow()
        {
            Vector3 Hand(PitchingForm form)
            {
                using var rig = NewRig();
                rig.SetPitchingForm(form);
                rig.OnPitchWindup(0.47f);
                for (float t = 0f; t < 0.45f; t += 1f / 60f) rig.Tick(1f / 60f);
                return Bone(rig, HumanBodyBones.RightHand);
            }
            var low = Form(PitchingFormPart.ThrowArm, 2.2f, Shift(new Vector3(0f, -0.2f, 0f)));
            Assert.Less(Hand(low).y, Hand(null).y - 0.12f, "試合の流れでフォームが効いていない");
        }

        // ===== テンポと、球を離す時刻 =====

        private static PitchingForm Tempo(float at, float speed, float fade = 0.15f)
        {
            var f = Form(PitchingFormPart.Tempo, at, new PitchingFormPose { Tempo = Mathf.Log(speed, 2f) });
            f.SetKey(PitchingFormPart.Tempo, at - fade, default);
            f.SetKey(PitchingFormPart.Tempo, at + fade, default);
            return f;
        }

        /// <summary>何も変えていなければ、長さはいつもの定数そのもの。遅くすると延び、速くすると縮む。行きと帰りは逆になる。</summary>
        [Test]
        public void Tempo_StretchesTheDelivery_AndTimesConvertBothWays()
        {
            var plain = Form(PitchingFormPart.Head, 2.5f, Shift(turn: Vector3.up));
            Assert.AreEqual(DuelStageRig.WindupSeconds, plain.WindupSeconds);
            Assert.AreEqual(DuelStageRig.FollowSeconds, plain.FollowSeconds);
            Assert.AreEqual(2.6f, plain.Advance(2.5f, 0.1f), 1e-6f);

            var pause = Tempo(2.1f, 0.25f);
            var quick = Tempo(2.4f, 2f, 0.4f);
            Assert.AreEqual(0.25f, pause.SpeedAt(PitchingForm.Snap(2.1f)), 0.001f);
            Assert.AreEqual(1f, pause.SpeedAt(2.6f), 0.001f, "溜めの外まで遅くなった");
            Assert.Greater(pause.WindupSeconds, DuelStageRig.WindupSeconds + 0.2f);
            Assert.AreEqual(DuelStageRig.FollowSeconds, pause.FollowSeconds, 0.001f, "離した後まで変わった");
            Assert.Less(quick.WindupSeconds, DuelStageRig.WindupSeconds - 0.15f);
            foreach (var f in new[] { pause, quick })
                for (float t = PitchingForm.StartTime; t <= PitchingForm.EndTime; t += 0.07f)
                {
                    Assert.AreEqual(t, f.ClipAt(f.RealAt(t)), 0.002f);
                    Assert.Greater(f.RealAt(t + 0.01f), f.RealAt(t), "時間が戻った");
                }
            var back = PitchingForm.FromJson(pause.ToJson());
            Assert.AreEqual(pause.WindupSeconds, back.WindupSeconds, 1e-4f);
        }

        /// <summary>
        /// 試合の流れ: 溜めがあっても、クイックでも、球が出る瞬間に投手がちょうど離す形になる。次の球も同じ。
        /// </summary>
        [TestCase(2.1f, 0.2f)]
        [TestCase(2.4f, 2.5f)]
        [TestCase(3.4f, 0.4f)]
        public void Tempo_StaysInStepWithTheMatchClock(float at, float speed)
        {
            using var rig = NewRig();
            var form = Tempo(at, speed);
            rig.SetPitchingForm(form);
            const float dt = 1f / 60f;
            float interval = DuelStageRig.DefaultPitchInterval + rig.PitcherExtraSeconds;
            rig.OnPitchWindup(0.47f);
            for (float t = 0f; t < rig.PitcherWindupSeconds - dt * 0.5f; t += dt) rig.Tick(dt);
            Assert.AreEqual(form.AnchorTime, rig.PitcherClipTime, 0.06f, "1球目: 球が出る瞬間に、投手が離す形に居ない");

            rig.OnPitchReleased(interval, DuelPitchOutcome.Take, new DuelPitchFlight(0.05f, 0.75f, 0.05f, 0.75f, 0.47f, 0.4f, 0f));
            float startedAt = -1f, waited = 0f;
            for (float t = 0f; t < interval - dt * 0.5f; t += dt)
            {
                rig.Tick(dt);
                if (startedAt < 0f && rig.HasCutToNextWindup) startedAt = t + dt;
                if (startedAt < 0f && rig.PitcherClipTime < 0.05f) waited += dt;
            }
            Assert.AreEqual(form.AnchorTime, rig.PitcherClipTime, 0.06f, "2球目: 球が出る瞬間に、投手が離す形に居ない");
            Assert.AreEqual(interval - form.WindupSeconds, startedAt, 0.05f, "次の球の投げ始めがずれた");
            Assert.Greater(waited, 0.5f, "セットで待つ間が削られた");
        }

        /// <summary>球を離す時刻をずらすと、球はその時刻の手から出る。</summary>
        [Test]
        public void ReleaseShift_MovesWhereTheBallLeaves()
        {
            using var rig = NewRig();
            var spots = new List<Vector3>();
            foreach (var shift in new[] { -0.06f, 0f, 0.05f })
            {
                var form = new PitchingForm { ReleaseShift = shift };
                rig.SetPitchingForm(form);
                var hand = PitchingFormChecks.PathAt(rig.SamplePitchingForm(form), x => x.ThrowHand, rig.BallReleaseClipTime);
                rig.OnPitchWindup(0.47f);
                for (float t = 0f; t < rig.PitcherWindupSeconds; t += 1f / 60f) rig.Tick(1f / 60f);
                rig.OnPitchReleased(-1f, DuelPitchOutcome.Take, new DuelPitchFlight(0.05f, 0.75f, 0.05f, 0.75f, 0.47f, 0.4f, 0f));
                spots.Add(rig.BallWorldPointForTest());
                Assert.Less(Vector3.Distance(hand, spots.Last()), 0.35f, shift + ": 球が手から離れた所に出た");
            }
            Assert.Greater(Vector3.Distance(spots[0], spots[1]), 0.15f);
            Assert.Greater(Vector3.Distance(spots[1], spots[2]), 0.15f);
        }

        // ===== 点検 =====

        [Test]
        public void Checks_StayQuietOnTheBase_AndCatchBadForms()
        {
            using var rig = NewRig();
            var basis = rig.SamplePitchingForm(new PitchingForm());
            Assert.Greater(basis.Count, 150);
            float release = rig.UsualBallReleaseClipTime;
            Assert.IsEmpty(PitchingFormChecks.Run(basis, basis, release, release));
            Assert.That(PitchingFormChecks.LandingTime(basis), Is.InRange(2.5f, 2.95f), "踏み出した足の着地");

            string Bad(PitchingForm f) => string.Join(" / ", PitchingFormChecks.Run(rig.SamplePitchingForm(f), basis, release + f.ReleaseShift, release).Select(x => x.Text));
            var slide = Form(PitchingFormPart.PivotLeg, 2.1f, Shift(new Vector3(0f, 0f, 0.15f)));
            StringAssert.Contains("軸足が着いたまま", Bad(slide));
            StringAssert.Contains("届かない", Bad(Form(PitchingFormPart.ThrowArm, 2.6f, Shift(new Vector3(0.9f, 0.6f, 0f)))));
            StringAssert.Contains("めり込む", Bad(Form(PitchingFormPart.PivotLeg, 2.2f, Shift(new Vector3(0f, -0.12f, 0f)))));
            var jump = Form(PitchingFormPart.GloveArm, 2.40f, Shift(new Vector3(0f, 0f, 0f)));
            jump.SetKey(PitchingFormPart.GloveArm, 2.40f + PitchingForm.MinGap, Shift(new Vector3(0.25f, 0.2f, 0f)));
            jump.SetKey(PitchingFormPart.GloveArm, 2.40f + 2f * PitchingForm.MinGap, default);
            StringAssert.Contains("1コマで急に動く", Bad(jump));
            // 足上げのところで両手だけを下げる＝グラブが太ももに入る
            var low = Form(PitchingFormPart.GloveArm, 2.05f, Shift(new Vector3(0f, -0.15f, 0f)));
            low.SetKey(PitchingFormPart.ThrowArm, 2.05f, Shift(new Vector3(0f, -0.15f, 0f)));
            StringAssert.Contains("太ももにめり込む", Bad(low));
            StringAssert.Contains("球を離す瞬間の手が", Bad(new PitchingForm { ReleaseShift = PitchingForm.MinReleaseShift }), "腕が振られる前に離している");
        }

        /// <summary>両手が割れた後は手ごとに測る。離れた両手の間に太ももがあっても鳴らず、どちらかの手が入れば鳴る。</summary>
        [Test]
        public void HandsToThigh_MeasuresEachHand_OnceTheyAreApart()
        {
            float Gap(Vector3 glove, Vector3 hand) => PitchingFormChecks.HandsToThigh(new PitchingFormSample
                { StrideHip = new Vector3(0.05f, 0.95f, 0f), StrideKnee = new Vector3(0.35f, 0.80f, 0f), GloveHand = glove, ThrowHand = hand });
            Vector3 ahead = new Vector3(0.2f, 1.0f, 0.4f), behind = new Vector3(0.1f, 0.9f, -0.35f), onThigh = new Vector3(0.2f, 0.90f, 0f);
            Assert.Greater(Gap(ahead, behind), 0.30f, "太ももの両側に手がある");
            Assert.Less(Gap(onThigh, behind), 0.10f, "グラブが太ももに入った");
            Assert.Less(Gap(ahead, onThigh), 0.10f, "投げる手が太ももに入った");
            Assert.Less(Gap(new Vector3(0.2f, 0.88f, 0.10f), new Vector3(0.2f, 0.88f, -0.10f)), 0.05f, "組んだ両手の間に太ももがある");
        }

        // ===== 窓 =====

        /// <summary>点を引っぱると、その点が引っぱった方へ動く（全部の点・右投げと左投げ）。</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void DraggingAHandle_MovesThatPointThatWay(bool left)
        {
            using var rig = NewRig(left);
            var w = ScriptableObject.CreateInstance<PitchingFormEditorWindow>();
            try
            {
                DuelStageRig.PitcherShoulderOff = true;   // 腕を上げると肩も付いて上がり、引いた量より多く動く（ねらいどおり）。ここでは引いた量の計算だけを見る
                float t = PitchingForm.Snap(2.7f);
                foreach (var h in PitchingFormEditorWindow.Handles3D)
                {
                    rig.SetPitchingForm(null);
                    rig.PosePitcherAt(0f); rig.PosePitcherAt(t);
                    Vector3 dot = Dot(rig, h), pivot = Bone(rig, h.Grip == PitchingFormEditorWindow.Grip.Move ? h.Bone : h.Pivot), end = Bone(rig, h.End);
                    var frame = rig.PitcherFrame;
                    var pull = new Vector3(0.03f, 0.03f, 0.02f);
                    if (h.Grip == PitchingFormEditorWindow.Grip.Swivel)   // ひじ・ひざは輪の上だけを動く
                        pull = Vector3.Cross((end - pivot).normalized, Vector3.ProjectOnPlane(dot - pivot, end - pivot).normalized) * 0.04f;
                    else if (h.Grip == PitchingFormEditorWindow.Grip.Turn)
                        pull = Vector3.ProjectOnPlane(pull, (dot - pivot).normalized);
                    var pose = PitchingFormEditorWindow.Dragged(h, default, frame, dot, pivot, end, pull, null);
                    rig.SetPitchingForm(Form(h.Part, t, pose));
                    rig.PosePitcherAt(0f); rig.PosePitcherAt(t);
                    var moved = Dot(rig, h) - dot;
                    Assert.Less(Vector3.Angle(moved, pull), 25f, h.Label + "が引っぱった方へ動かない");
                    Assert.That(moved.magnitude, Is.InRange(pull.magnitude * 0.6f, pull.magnitude * 1.4f), h.Label + "の動く量");
                }
            }
            finally { Object.DestroyImmediate(w); DuelStageRig.PitcherShoulderOff = false; }
        }

        [Test]
        public void Window_EditsMeasuresAndUndoes()
        {
            var w = ScriptableObject.CreateInstance<PitchingFormEditorWindow>();
            try
            {
                if (!w.EnsureRig()) Assert.Ignore("DuelStageRig が組めない（素体・収録が無い端末）");
                w.SeekTo(2.6f);
                UnityEditor.Undo.IncrementCurrentGroup();
                w.SetPose(PitchingFormPart.ThrowArm, Shift(new Vector3(0f, -0.3f, 0f)));
                UnityEditor.Undo.IncrementCurrentGroup();
                var keys = w.Form.Find(PitchingFormPart.ThrowArm).Keys;
                Assert.AreEqual(3, keys.Count, "動かした所と、前後の土台へ戻る所");
                Assert.IsTrue(keys[0].Pose.IsZero && !keys[1].Pose.IsZero && keys[2].Pose.IsZero);
                w.SeekTo(2.7f);
                w.SetPose(PitchingFormPart.ThrowArm, Shift(new Vector3(0f, -0.2f, 0f)));
                Assert.AreEqual(4, keys.Count, "2つ目からは1つずつ");
                UnityEditor.Undo.PerformUndo();
                w.PoseNow();
                w.Measure();
                Assert.IsNotNull(w.Findings);
                UnityEditor.Undo.PerformUndo();
                Assert.IsFalse(w.Form.HasKeys, "元に戻せない");
            }
            finally { Object.DestroyImmediate(w); }
        }

        /// <summary>本物のマウス操作で、体の点と、時間の帯のキーを引っぱれる（選んでいない場所のキーでも途中で切れない）。</summary>
        [Test]
        public void Mouse_DragsHandlesAndKeys()
        {
            var w = ScriptableObject.CreateInstance<PitchingFormEditorWindow>();
            try
            {
                w.ShowPopup();   // 枠の無い窓＝座標がずれない
                w.position = new Rect(50f, 50f, 1200f, 820f);
                if (!w.EnsureRig()) Assert.Ignore("DuelStageRig が組めない（素体・収録が無い端末）");
                w.Measure();
                w.SetView(0);
                w.SeekTo(2.5f);
                void Mouse(EventType type, Vector2 p) => w.SendEvent(new Event { type = type, mousePosition = p, button = 0, clickCount = 1 });
                Mouse(EventType.Repaint, Vector2.zero);

                var hand = PitchingFormEditorWindow.Handles3D.Single(h => h.Label == "グラブの手の位置");
                Vector2 Now() { w.PoseNow(); return w.ToGui(PitchingFormEditorWindow.DotOf(w.Rig, hand)); }
                var from = Now(); var by = new Vector2(14f, -10f);
                Mouse(EventType.MouseDown, from);
                Mouse(EventType.MouseDrag, from + by * 0.5f);
                Mouse(EventType.MouseDrag, from + by);
                Mouse(EventType.MouseUp, from + by);
                Assert.Less(Vector2.Distance(Now(), from + by), 3f, "点がマウスに付いてこない");

                w.SetPose(PitchingFormPart.Head, Shift(turn: new Vector3(0f, 10f, 0f)));   // 別の場所を選んでおく（つまみの数が変わる）
                Mouse(EventType.Repaint, Vector2.zero);
                var key = w.Form.Find(PitchingFormPart.GloveArm).Keys[1];
                float was = key.Time;
                Mouse(EventType.MouseDown, w.TimelinePoint(PitchingFormPart.GloveArm, was));
                Mouse(EventType.MouseDrag, w.TimelinePoint(PitchingFormPart.GloveArm, was + 0.1f));
                Mouse(EventType.MouseUp, w.TimelinePoint(PitchingFormPart.GloveArm, was + 0.1f));
                Assert.AreEqual(was + 0.1f, w.Form.Find(PitchingFormPart.GloveArm).Keys[1].Time, 0.01f, "キーが動かない");

                float release = w.Rig.BallReleaseClipTime;
                Mouse(EventType.MouseDown, w.RulerPoint(release));
                Mouse(EventType.MouseDrag, w.RulerPoint(release - 0.05f));
                Mouse(EventType.MouseUp, w.RulerPoint(release - 0.05f));
                Assert.AreEqual(-0.05f, w.Form.ReleaseShift, 0.006f, "「球を離す」の線が動かない");
            }
            finally { w.Close(); }
        }

        // ===== 補助 =====

        private static Vector3 Bone(DuelStageRig rig, HumanBodyBones b)
        {
            var t = rig.PitcherAnimator.GetBoneTransform(b);
            return t != null ? t.position : Vector3.zero;
        }

        private static Vector3 Dot(DuelStageRig rig, PitchingFormEditorWindow.Handle h) => PitchingFormEditorWindow.DotOf(rig, h);

        private static List<Pose> AllBones(DuelStageRig rig)
            => rig.PitcherAnimator.GetComponentsInChildren<Transform>().Select(t => new Pose(t.position, t.rotation)).ToList();
    }
}
