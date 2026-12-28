using System.Collections.Generic;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 打者の両手の握り（issue #3308）の見張り。どれも壊れても例外もログも出ず、絵の手が少し変になるだけの類。
    /// 素体・収録が無い端末ではリグが組めないので Ignore する。
    /// 回し方: python3 tools/run-editmode-tests.py DuelStageBatGripTests
    /// </summary>
    public class DuelStageBatGripTests
    {
        private const float Dt = 1f / 60f;

        private struct Frame
        {
            public float W; public Vector3 BatPos; public Quaternion BatRot; public Vector3 BatTop; public Vector3 BatAxis;
            public float AlongLow, AlongUp, WidthWant;      // グリップエンドからの距離（下の手・上の手）[m]・手の幅[m]
            public float[] JointDist;                        // 人差し指〜小指の先の2関節の、バットの芯からの距離[m]
            public Vector3 LeftFist, RightFist;
            public float WristTwist;                         // 手首に残したねじれ[度]
        }

        private static Vector3 Fist(Animator an, bool left)
        {
            var h = an.GetBoneTransform(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
            var m = an.GetBoneTransform(left ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
            return Vector3.Lerp(h.position, m.position, 0.65f);
        }

        private static Frame Capture(DuelStageRig rig)
        {
            var an = rig.BatterAnimatorForTest; var bat = rig.BatTransformForTest;
            var f = new Frame { W = rig.BatGripWeightForTest, WristTwist = rig.BatGripWristTwistForTest, BatPos = bat.position, BatRot = bat.rotation, BatAxis = bat.up };
            float half = rig.BatHalfLengthForTest; var end = bat.position - bat.up * half;
            f.LeftFist = Fist(an, true); f.RightFist = Fist(an, false);
            f.AlongLow = Vector3.Dot(f.LeftFist - end, bat.up); f.AlongUp = Vector3.Dot(f.RightFist - end, bat.up);
            var ix = an.GetBoneTransform(HumanBodyBones.LeftIndexProximal); var lt = an.GetBoneTransform(HumanBodyBones.LeftLittleProximal);
            f.WidthWant = (ix.position - lt.position).magnitude + 0.022f;
            var joints = new List<float>();
            foreach (bool left in new[] { true, false })
            {
                int o = (int)(left ? HumanBodyBones.LeftThumbProximal : HumanBodyBones.RightThumbProximal);
                for (int fi = 1; fi < 5; fi++)
                    for (int k = 1; k < 3; k++)
                    {
                        var p = an.GetBoneTransform((HumanBodyBones)(o + fi * 3 + k)).position;
                        joints.Add(Vector3.Cross(p - bat.position, bat.up).magnitude);
                    }
            }
            f.JointDist = joints.ToArray();
            return f;
        }

        /// <summary>1打席ぶんの空振りを振らせて、毎コマの実測を返す。<paramref name="bunt"/> ならバントの構えのまま待つ。</summary>
        private static List<Frame> Run(bool batterLeft, bool grip, bool bunt = false, bool buntToSwing = false, bool stanceToBunt = false)
        {
            DuelStageRig.BatGripOff = !grip;
            var rig = new DuelStageRig();
            try
            {
                if (!rig.Available) Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）");
                rig.EnsureSize(320, 180);
                rig.SetHandedness(batterLeft, false);
                if (bunt || buntToSwing) rig.PrepareBatterBunt(true);
                for (int i = 0; i < 24; i++) rig.Tick(1f / DuelStageRig.PoseFps);
                var frames = new List<Frame>();
                if (stanceToBunt)
                {
                    // 通常の構えからバントの構えへ（移行クリップ 1.10秒。重みが 1→0 へなめらかに動く区間）
                    rig.PrepareBatterBunt(true, 2f);
                    for (int i = 0; i < 150; i++) { rig.Tick(Dt); if (rig.BatActiveForTest) frames.Add(Capture(rig)); }
                    return frames;
                }
                if (buntToSwing)
                {
                    // バントの構えから通常の構えへ戻す（重みが 1→0 へ動く区間）。毎コマ記録する
                    rig.PrepareBatterBunt(false, 2f);
                    for (int i = 0; i < 150; i++) { rig.Tick(Dt); if (rig.BatActiveForTest) frames.Add(Capture(rig)); }
                    return frames;
                }
                if (!bunt)
                {
                    rig.OnPitchWindup(0.45f);
                    for (float t = Dt; t < DuelStageRig.WindupSeconds + 1e-4f; t += Dt) { rig.Tick(Dt); if (rig.BatActiveForTest) frames.Add(Capture(rig)); }
                    rig.OnPitchReleased(-1f, DuelPitchOutcome.SwingMiss, new DuelPitchFlight(0f, 0.7f, 0f, 0.7f, 0.5f, 0.3f, 0f));
                    for (int i = 0; i < 150; i++) { rig.Tick(Dt); if (rig.BatActiveForTest) frames.Add(Capture(rig)); }
                }
                else
                {
                    for (int i = 0; i < 90; i++) { rig.Tick(Dt); if (rig.BatActiveForTest) frames.Add(Capture(rig)); }
                }
                return frames;
            }
            finally { rig.Dispose(); DuelStageRig.BatGripOff = false; }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HandsAreStackedByHandWidth_LowerHandNearerTheKnob(bool batterLeft)
        {
            var frames = Run(batterLeft, true);
            int n = 0, idx = -1;
            foreach (var f in frames)
            {
                idx++;
                if (f.W < 0.001f) continue;
                // 重みが半分しか効かない区間（片手へ向かう絞り・バントの出入り）でも、下の手が上の手より先に来る
                Assert.That(f.AlongLow, Is.LessThan(f.AlongUp), $"コマ{idx}: 下の手（骨の左手）が上の手より先に来ていない（W={f.W:F2}）");
                if (f.W < 0.99f) continue;
                n++;
                Assert.That(f.AlongUp - f.AlongLow, Is.EqualTo(f.WidthWant).Within(0.01f), $"コマ{idx}/{frames.Count}: 両手の間隔が手の幅から外れた（拳に重なる／離れる）下={f.AlongLow:F3} 上={f.AlongUp:F3}");
            }
            Assert.That(n, Is.GreaterThan(30), "握りが効いたコマが足りない（窓が閉じている）");
        }

        /// <summary>
        /// 手首に残るねじれが上限を超えない。当たる直前は手を135〜180度回すので、前腕へ渡し切れないと袖口がつぶれて肌がのぞく。
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void WristTwistStaysUnderTheLimit_ThroughTheSwing(bool batterLeft)
        {
            float worst = 0f;
            foreach (var f in Run(batterLeft, true)) if (f.W > 0.001f) worst = Mathf.Max(worst, f.WristTwist);
            Assert.That(worst, Is.GreaterThan(DuelStageRig.GripWristTwistMaxDeg - 1f), "前提: 上限まで手を回すコマがある（検査が空振りしていない）");
            Assert.That(worst, Is.LessThan(DuelStageRig.GripWristTwistMaxDeg + 0.5f), "手首のねじれが上限を超えた（袖口がつぶれる）");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FingerJointsWrapTheBat_2to3cmFromTheCore(bool batterLeft)
        {
            var frames = Run(batterLeft, true);
            int n = 0;
            foreach (var f in frames)
            {
                if (f.W < 0.99f) continue;
                n++;
                foreach (var d in f.JointDist)
                    Assert.That(d, Is.InRange(0.020f, 0.030f), "指の先の2関節がバットの芯から2〜3cmに無い（浮く／食い込む）");
            }
            Assert.That(n, Is.GreaterThan(30));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void BatPoseIsUnchangedByTheGrip(bool batterLeft)
        {
            var on = Run(batterLeft, true); var off = Run(batterLeft, false);
            Assert.That(on.Count, Is.EqualTo(off.Count));
            bool any = false;
            for (int i = 0; i < on.Count; i++)
            {
                if (on[i].W > 0.001f) any = true;
                Assert.That(Vector3.Distance(on[i].BatPos, off[i].BatPos), Is.LessThan(0.001f), $"コマ{i}: バットの位置が握りの有無で動いた");
                Assert.That(Quaternion.Angle(on[i].BatRot, off[i].BatRot), Is.LessThan(0.1f), $"コマ{i}: バットの向きが握りの有無で動いた");
            }
            Assert.That(any, Is.True, "握りが一度も効いていない");
        }

        [Test]
        public void BuntStance_HandsAreUnchanged()
        {
            var on = Run(false, true, bunt: true); var off = Run(false, false, bunt: true);
            Assert.That(on.Count, Is.EqualTo(off.Count));
            for (int i = 0; i < on.Count; i++)
            {
                Assert.That(on[i].W, Is.LessThan(0.001f), $"コマ{i}: バントの構えに握りが効いている");
                Assert.That(Vector3.Distance(on[i].LeftFist, off[i].LeftFist), Is.LessThan(0.001f), $"コマ{i}: バントの左手が動いた");
                Assert.That(Vector3.Distance(on[i].RightFist, off[i].RightFist), Is.LessThan(0.001f), $"コマ{i}: バントの右手が動いた");
            }
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void BuntStanceTransitions_GripFadesAndBatStaysPut(bool batterLeft, bool stanceToBunt)
        {
            // stanceToBunt: 通常の構え→バントの構え（移行クリップで重みが1→0へなめらかに動く）。
            // それ以外: バントの構え→通常の構え（切り替えの1コマで重みが変わる。並びとバットの位置だけ見る）
            var on = Run(batterLeft, true, buntToSwing: !stanceToBunt, stanceToBunt: stanceToBunt);
            var off = Run(batterLeft, false, buntToSwing: !stanceToBunt, stanceToBunt: stanceToBunt);
            Assert.That(on.Count, Is.EqualTo(off.Count));
            float prev = -1f; int mid = 0; bool sawZero = false, sawOne = false;
            for (int i = 0; i < on.Count; i++)
            {
                float w = on[i].W;
                if (w < 0.001f) sawZero = true;
                if (w > 0.99f) sawOne = true;
                if (w > 0.05f && w < 0.95f) mid++;
                if (stanceToBunt && prev >= 0f) Assert.That(Mathf.Abs(w - prev), Is.LessThan(0.35f), $"コマ{i}: 握りの重みが飛んだ {prev:F2}→{w:F2}");
                prev = w;
                if (w > 0.001f) Assert.That(on[i].AlongLow, Is.LessThan(on[i].AlongUp), $"コマ{i}: 移り変わりで下の手と上の手が逆になった（W={w:F2}）");
                Assert.That(Vector3.Distance(on[i].BatPos, off[i].BatPos), Is.LessThan(0.001f), $"コマ{i}: 移り変わりでバットの位置が動いた");
                Assert.That(Quaternion.Angle(on[i].BatRot, off[i].BatRot), Is.LessThan(0.1f), $"コマ{i}: 移り変わりでバットの向きが動いた");
            }
            Assert.That(sawZero && sawOne, Is.True, "バントの構え（重み0）と通常の構え（重み1）の両方を通っていない");
            if (stanceToBunt) Assert.That(mid, Is.GreaterThan(0), "重みが途中の値を取るコマが無い（なめらかにつながっていない）");
        }

        /// <summary>握りの1コマあたりの重さ（issue #3308）。ポーズが進むコマだけ重いので、全コマの平均と進むコマの平均を Console に出し、進むコマは 2ms 未満を要求する。</summary>
        [Test]
        public void GripCostPerPoseFrame_IsSmall()
        {
            double Time(bool grip, out int ticks)
            {
                DuelStageRig.BatGripOff = !grip;
                var rig = new DuelStageRig();
                try
                {
                    if (!rig.Available) Assert.Ignore("DuelStageRig が組めない");
                    rig.EnsureSize(320, 180);
                    for (int i = 0; i < 24; i++) rig.Tick(1f / DuelStageRig.PoseFps);
                    var sw = System.Diagnostics.Stopwatch.StartNew(); ticks = 0;
                    for (int k = 0; k < 6; k++) for (int i = 0; i < 60; i++) { rig.Tick(Dt); ticks++; }
                    return sw.Elapsed.TotalMilliseconds;
                }
                finally { rig.Dispose(); DuelStageRig.BatGripOff = false; }
            }
            Time(true, out _); Time(false, out _);   // 暖機
            double on = Time(true, out int n), off = Time(false, out _);
            double perTick = (on - off) / n, perPose = perTick * (Dt * DuelStageRig.PoseFps > 0 ? 1.0 / (Dt * DuelStageRig.PoseFps) : 1.0);
            Debug.Log($"[BatGripCost] 全Tick平均 +{perTick:F3}ms／ポーズが進むコマ平均 +{perPose:F3}ms（握りあり {on:F1}ms・なし {off:F1}ms・{n}Tick）");
            Assert.That(perPose, Is.LessThan(2.0), "握りが1ポーズコマあたり2ms以上かかっている");
        }
    }
}
