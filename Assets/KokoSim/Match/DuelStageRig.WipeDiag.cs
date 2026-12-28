#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>汗をぬぐう動き（issue #3312）の測定。テストと撮影の目安に使う。</summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>ぬぐう動きの、いまのコマの測定値。</summary>
        internal struct WipeProbe
        {
            public float Time; public int Stage;
            /// <summary>帽子を手に持っているか。</summary>
            public bool CapHeld;
            /// <summary>二の腕のねじれ[度]（素立ちから振っただけの向きとの差）。</summary>
            public float ArmTwistDeg;
            /// <summary>袖口（前腕の先のひねり用の骨）と手のねじれの差[度]。半回転に近いと袖口の輪がつぶれて、手首の肌が点になって突き出る。</summary>
            public float CuffTwistDeg;
            /// <summary>袖の付け根の太さ（素立ちを1）。</summary>
            public float SleeveGirth;
            /// <summary>前腕の芯と額の距離[m]。</summary>
            public float ForearmToForeheadM;
            /// <summary>帽子の、元の位置からのずれ[m]と向きのずれ[度]。</summary>
            public float CapOffsetM, CapOffsetDeg;
            /// <summary>帽子のつまむ所（つばの角）と、つまむ指先の距離[m]。</summary>
            public float PinchToBrimM;
            /// <summary>手の中心の、顔の真ん中からの離れ[m]（顔の正面から見た面で測る。顔の半幅は約7.5cm）。</summary>
            public float HandFromFaceM;
        }

        private SkinnedMeshRenderer _wpSuit; private Mesh _wpBake; private int[] _wpRing; private float _wpRing0;

        internal WipeProbe MeasureWipe()
        {
            var an = _pitcher.Animator; var ru = an.GetBoneTransform(HumanBodyBones.RightUpperArm); var rl = an.GetBoneTransform(HumanBodyBones.RightLowerArm);
            var rh = an.GetBoneTransform(HumanBodyBones.RightHand); var head = an.GetBoneTransform(HumanBodyBones.Head);
            var p = new WipeProbe { Time = _wpT, Stage = _wpOn ? _wpStage : -1, CapHeld = _wpCapHeld };
            if (WpBind(ru, rl, rh))
            {
                p.ArmTwistDeg = Mathf.Abs(WpTwistBack(_wpArmBind, WpFromClavicle(ru) * ru.localRotation, _wpArmAxis, out _));
                float roll = _wpRoll == null ? 0f : 2f * Mathf.Atan2(Vector3.Dot(WpVector(_wpRoll.localRotation * Quaternion.Inverse(_wpRollHome)), _wpForearmAxis), (_wpRoll.localRotation * Quaternion.Inverse(_wpRollHome)).w) * Mathf.Rad2Deg;
                p.CuffTwistDeg = Mathf.Abs(Mathf.DeltaAngle(roll, WpHandTwist(rh.localRotation)));
                p.SleeveGirth = WpSleeveGirth(ru, rl);
            }
            var hf = head.TransformDirection(_pitcher.HeadFwdLocal).normalized; var hu = head.TransformDirection(_pitcher.HeadUpLocal).normalized; var hr = Vector3.Cross(hu, hf) * MirrorSign(_pitcher);
            var forehead = head.position + hu * 0.125f + hf * 0.09f; var ab = rh.position - rl.position;
            p.ForearmToForeheadM = (rl.position + ab * Mathf.Clamp01(Vector3.Dot(forehead - rl.position, ab) / ab.sqrMagnitude) - forehead).magnitude;
            var hand = (rh.position + an.GetBoneTransform(HumanBodyBones.RightMiddleProximal).position) * 0.5f - head.position;
            p.HandFromFaceM = new Vector2(Vector3.Dot(hand, hr), Vector3.Dot(hand, hu) - 0.03f).magnitude;
            if (WpFindCap())
            {
                p.CapOffsetDeg = Quaternion.Angle(_wpCap.localRotation, _wpCapHomeR);
                var tip = (an.GetBoneTransform(HumanBodyBones.RightIndexDistal).position + an.GetBoneTransform(HumanBodyBones.RightThumbDistal).position) * 0.5f;
                var home = _wpCap.parent.localToWorldMatrix * Matrix4x4.TRS(_wpCapHomeP, _wpCapHomeR, _wpCap.localScale);
                var center = _wpCap.GetComponent<MeshFilter>().sharedMesh.bounds.center;   // 帽子の原点は頭から離れているので、中心で測る
                p.CapOffsetM = (_wpCap.TransformPoint(center) - home.MultiplyPoint3x4(center)).magnitude;
                p.PinchToBrimM = (_wpCap.TransformPoint(home.inverse.MultiplyPoint3x4(head.position + hr * WpBrim.x + hu * WpBrim.y + hf * WpBrim.z)) - tip).magnitude;
            }
            return p;
        }

        private static Vector3 WpVector(Quaternion q) => new Vector3(q.x, q.y, q.z);

        /// <summary>帽子のつばの先の、右寄りの点（頭から見た右・上・前[m]）。帽子の頂点から割り出す。<see cref="WpBrim"/> の裏付け。</summary>
        internal Vector3 MeasureCapBrim()
        {
            if (!WpFindCap()) return Vector3.zero;
            var head = _pitcher.Animator.GetBoneTransform(HumanBodyBones.Head); float best = float.MinValue; var at = Vector3.zero;
            var hf = head.TransformDirection(_pitcher.HeadFwdLocal).normalized; var hu = head.TransformDirection(_pitcher.HeadUpLocal).normalized; var hr = Vector3.Cross(hu, hf) * MirrorSign(_pitcher);
            foreach (var v in _wpCap.GetComponent<MeshFilter>().sharedMesh.vertices)
            {
                var d = _wpCap.TransformPoint(v) - head.position; var q = new Vector3(Vector3.Dot(d, hr), Vector3.Dot(d, hu), Vector3.Dot(d, hf));
                float score = q.z + 0.35f * Mathf.Clamp(q.x, 0f, 0.07f); if (score > best) { best = score; at = q; }
            }
            return at;
        }

        /// <summary>袖の付け根（二の腕の付け根から3〜9cm）の、腕の軸からの平均の太さ。素立ちを1とする。</summary>
        private float WpSleeveGirth(Transform ru, Transform rl)
        {
            if (_wpSuit == null)
                foreach (var sk in _pitcher.Go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    if (System.Array.IndexOf(sk.bones, ru) >= 0 && System.Array.IndexOf(sk.bones, rl) >= 0) { _wpSuit = sk; break; }
            if (_wpSuit == null) return 0f;
            if (_wpBake == null) _wpBake = new Mesh { hideFlags = HideFlags.HideAndDontSave };
            _wpSuit.BakeMesh(_wpBake, true); var vs = _wpBake.vertices;
            if (_wpRing == null)
            {
                int iu = System.Array.IndexOf(_wpSuit.bones, ru); var bp = _wpSuit.sharedMesh.bindposes[iu]; float sc = ru.lossyScale.y; var o = _wpSuit.sharedMesh.vertices; var wt = _wpSuit.sharedMesh.boneWeights; var l = new List<int>();
                for (int i = 0; i < o.Length; i++)
                {
                    var q = bp.MultiplyPoint3x4(o[i]) * sc; float a = Vector3.Dot(q, _wpArmAxis), r = (q - _wpArmAxis * a).magnitude;
                    if (a > 0.03f && a < 0.09f && r < 0.14f && wt[i].boneIndex0 == iu) { l.Add(i); _wpRing0 += r; }
                }
                _wpRing = l.ToArray(); _wpRing0 /= Mathf.Max(1, l.Count);
            }
            var dir = (rl.position - ru.position).normalized; var tr = _wpSuit.transform; float sum = 0f;
            foreach (int i in _wpRing) { var q = tr.TransformPoint(vs[i]) - ru.position; sum += (q - dir * Vector3.Dot(q, dir)).magnitude; }
            return sum / Mathf.Max(1, _wpRing.Length) / Mathf.Max(1e-4f, _wpRing0);
        }

        internal float SwirlAlphaForTest => _swirlAlpha;
        /// <summary>投手がいつものセット（投球の収録の0秒で静止・球は手の中）にいるか。</summary>
        internal bool PitcherAtSetForTest => PitcherAtSet && _pitcher.Speed == 0f && _ballHeld && _ball.activeSelf && _pitcher.EndAt == _pitcher.DefaultEndAt
            && (_wpRoll == null || Quaternion.Angle(_wpRoll.localRotation, _wpRollHome) < 0.1f);

        /// <summary>投手の姿勢（体の中の座標で見た、腰の位置と主な骨の向き）。</summary>
        internal (float ClipTime, Vector3 Hips, Quaternion[] Bones) PitcherPoseForTest()
        {
            var an = _pitcher.Animator; var root = _root.transform;
            var ids = new[] { HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.Neck, HumanBodyBones.Head, HumanBodyBones.LeftShoulder, HumanBodyBones.RightShoulder,
                HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
                HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot };
            var q = new Quaternion[ids.Length]; for (int i = 0; i < q.Length; i++) q[i] = Quaternion.Inverse(root.rotation) * an.GetBoneTransform(ids[i]).rotation;
            return (_pitcher.Time, root.InverseTransformPoint(an.GetBoneTransform(HumanBodyBones.Hips).position), q);
        }

        /// <summary>撮影用: 右手首の位置（stage-local）。</summary>
        internal Vector3 WipeWristForCapture() => _root.transform.InverseTransformPoint(_pitcher.Animator.GetBoneTransform(HumanBodyBones.RightHand).position);

        internal string WipeDiagForCapture()
        {
            var p = MeasureWipe();
            return System.FormattableString.Invariant($"t={p.Time:F2} 段={p.Stage} 帽子={(p.CapHeld ? "手" : "頭")} ねじれ={p.ArmTwistDeg:F0} 袖={p.SleeveGirth * 100f:F0}% 額={p.ForearmToForeheadM * 100f:F1}cm 帽子ずれ={p.CapOffsetM * 100f:F1}cm/{p.CapOffsetDeg:F0}度 つば={p.PinchToBrimM * 100f:F1}cm 袖口={p.CuffTwistDeg:F0}度 顔から={p.HandFromFaceM * 100f:F0}cm") + (p.Time <= 0f ? " つばの先=" + MeasureCapBrim().ToString("F3") + " 帽子の親=" + _wpCap.parent.name : "");
        }
    }
}
#endif
