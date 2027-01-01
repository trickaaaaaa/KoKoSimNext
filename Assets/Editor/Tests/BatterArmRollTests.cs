using System.Collections.Generic;
using KokoSim.Unity.Match;
using NUnit.Framework;
using UnityEngine;

namespace KokoSim.EditorTests
{
    /// <summary>
    /// 打者の手のひねりを、前腕の補助の骨へ分ける（<c>DuelStageRig.BatterArms.cs</c>・design-18 §3.3）。素体・収録の無い端末、補助の骨の無い素体では Ignore する。
    /// 回し方: python3 tools/run-editmode-tests.py BatterArmRollTests
    /// </summary>
    public class BatterArmRollTests
    {
        private const float Pose = 1f / DuelStageRig.PoseFps, Flight = 0.47f;
        private DuelStageRig _rig;

        [TearDown]
        public void CleanUp() { _rig?.Dispose(); _rig = null; DuelStageRig.BatterArmRollOff = false; }

        private static readonly HumanBodyBones[] Bones =
        {
            HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm, HumanBodyBones.LeftHand, HumanBodyBones.RightHand,
            HumanBodyBones.LeftIndexProximal, HumanBodyBones.RightIndexProximal,
        };

        private sealed class Frame { public Vector3[] P; public Quaternion[] R; public Vector3 Bat; public (float Hand, float Roll)[] Arms; }

        private List<Frame> Record(bool left, bool off, DuelPitchOutcome outcome, bool bunt)
        {
            DuelStageRig.BatterArmRollOff = off; _rig = new DuelStageRig(); if (!_rig.Available) { CleanUp(); Assert.Ignore("DuelStageRig が組めない（素体/クリップ未導入の端末）"); }
            _rig.EnsureSize(320, 180); _rig.SetHandedness(left, false); for (int i = 0; i < 24; i++) _rig.Tick(Pose);
            if (_rig.BatterArmRollForTest(true) == null) { CleanUp(); Assert.Ignore("補助の骨の無い素体"); }
            _rig.ResetForNewPlateAppearance(); if (bunt) _rig.PrepareBatterBunt(true, DuelStageRig.WindupSeconds); _rig.OnPitchWindup(Flight);
            var l = new List<Frame>(); void Step() { _rig.Tick(Pose); l.Add(Read()); }
            for (float t = 0f; t < DuelStageRig.WindupSeconds - 1e-4f; t += Pose) Step(); float x = left ? -0.05f : 0.05f;
            _rig.OnPitchReleased(-1f, outcome, new DuelPitchFlight(x, 0.75f, x, 0.75f, Flight, 0.4f, 0.1f, 130f), null, bunt); for (float t = 0f; t < Flight + 2.2f; t += Pose) Step();
            CleanUp(); return l;
        }

        private Frame Read()
        {
            var an = _rig.BatterAnimatorForTest; var bat = _rig.BatTransformForTest;
            return new Frame
            {
                P = System.Array.ConvertAll(Bones, b => an.GetBoneTransform(b).position), R = System.Array.ConvertAll(Bones, b => an.GetBoneTransform(b).rotation), Bat = bat.position + bat.up * 0.4f,
                Arms = new[] { _rig.BatterArmRollForTest(true).Value, _rig.BatterArmRollForTest(false).Value },
            };
        }

        /// <summary>補助の骨は、手のひねりの半分を受け持つ。大きくひねるコマほど回り、ひねらないコマでは元の向きに戻っている。</summary>
        [Test]
        public void TheHelperBoneTakesHalfOfTheHandTwist([Values(false, true)] bool left, [Values(false, true)] bool bunt)
        {
            var l = Record(left, false, DuelPitchOutcome.SwingMiss, bunt); float most = 0f;
            for (int i = 0; i < l.Count; i++)
                foreach (var (hand, roll) in l[i].Arms) { Assert.That(roll, Is.EqualTo(Mathf.Min(60f, Mathf.Abs(hand) * 0.5f)).Within(1f), $"コマ{i}: 手のひねり {hand:F0} 度に対して、補助の骨が {roll:F0} 度"); most = Mathf.Max(most, roll); }
            Assert.That(most, Is.GreaterThan(15f), "前提: 手を大きくひねるコマがある（検査が空振りしていない）");
        }

        /// <summary>変わるのは袖と肌だけ。腕・手・指・バットの位置と向きは、補助の骨を使わないときと同じ。</summary>
        [Test]
        public void NothingElseMoves([Values(false, true)] bool left, [Values(DuelPitchOutcome.SwingMiss, DuelPitchOutcome.HitByPitch)] DuelPitchOutcome outcome)
        {
            var on = Record(left, false, outcome, false); var off = Record(left, true, outcome, false); Assert.That(on.Count, Is.EqualTo(off.Count)); bool turned = false;
            for (int i = 0; i < on.Count; i++)
            {
                for (int b = 0; b < Bones.Length; b++) { Assert.That(Vector3.Distance(on[i].P[b], off[i].P[b]), Is.LessThan(0.0005f), $"コマ{i}: {Bones[b]} が動いた"); Assert.That(Quaternion.Angle(on[i].R[b], off[i].R[b]), Is.LessThan(0.2f), $"コマ{i}: {Bones[b]} が回った"); }
                Assert.That(Vector3.Distance(on[i].Bat, off[i].Bat), Is.LessThan(0.0005f), $"コマ{i}: バットが動いた"); Assert.That(off[i].Arms[0].Roll, Is.LessThan(0.1f), "切ったのに回っている"); turned |= on[i].Arms[0].Roll > 5f;
            }
            Assert.That(turned, Is.True, "前提: 補助の骨が回っている");
        }
    }
}
