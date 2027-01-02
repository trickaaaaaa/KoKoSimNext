using System.Collections.Generic;
using KokoSim.Engine.Match.Field;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 守備ビューで収録が切り替わる瞬間の、姿勢の飛びをつなぐ（design-18 §4.5-㉜）。
    ///
    /// 構え・歩き・走り・捕る・投げるの切り替わりは、途中の形なしの1コマ切り替えで、頭が30〜65cm飛ぶ（1プレーに5〜15回）。
    /// 12コマでは他の動きも飛び飛びで目立たなかったが、30コマではそこだけカクッと見える。切り替わった瞬間に「直前に見せた姿勢との差」を控え、
    /// 短い時間で0へ消す。元の姿勢を作る処理（位置・捕球・送球・足）には触らない＝<see cref="SetFieldTime"/> の頭で外し、描く直前に足す。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>つなぐ長さ[秒]。飛びが大きいほど長くする（1mあたりの秒と、範囲）。</summary>
        private const float PoseBlendMinSec = 0.12f, PoseBlendMaxSec = 0.20f, PoseBlendSecPerM = 0.30f;
        /// <summary>
        /// 捕る瞬間がこの先にあるときは、それまでにつなぎ終える（捕る瞬間にはグラブが球に届いていること）。これより近いとき[秒]は縮めない＝
        /// 捕ると同時に投げる収録へ切り替わる場面で、コマの刻み次第で極端に短くなり、体が30cm飛んだ。
        /// </summary>
        private const float PoseBlendBeforeCatchSec = 0.04f;
        /// <summary>フェンスまでこれより近い野手はつながない[m]。混ざった姿勢は手の向きが読めず、指先がフェンスへ入る（0.2秒で走る距離＋手の届く距離）。</summary>
        private const float PoseBlendFenceM = 3.5f;
        /// <summary>フェンスの前で跳ね返りを拾い（issue #3651）、または弾いた球を足元で拾い（issue #3641）、深くしゃがんだ姿勢から投げる構えへ起き上がるまでの長さ[秒]。</summary>
        private const float CrouchToThrowBlendSec = 0.28f;
        /// <summary>飛びとみなす、腰のずれ[m]・腰の向き[度]・関節の角度[度]。</summary>
        private const float PoseJumpHipsM = 0.06f, PoseJumpHipsDeg = 12f, PoseJumpJointDeg = 18f;

        private const int BlendBones = (int)HumanBodyBones.LastBone;
        private static readonly HumanBodyBones[] PoseJumpJoints =
        {
            HumanBodyBones.Spine, HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg,
            HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm,
        };

        private sealed class PoseBlend
        {
            public readonly Transform[] Bones = new Transform[BlendBones];
            public readonly Quaternion[] Raw = new Quaternion[BlendBones], Shown = new Quaternion[BlendBones], Offset = new Quaternion[BlendBones];
            public Vector3 RawHips, ShownHips, HipsOffset, ShownHead;   // ShownHips・ShownHead は立ち位置から見た座標（ステージの向き）
            public Quaternion ShownHipsRot, HipsRotOffset = Quaternion.identity;
            public AnimationClip Clip; public float Time, Start, Seconds; public bool Seen, Running, Written;
        }

        private readonly Dictionary<Actor, PoseBlend> _poseBlends = new();

        /// <summary>検査・見比べ用: つなぎを切る。</summary>
        internal static bool PoseBlendOff;

        /// <summary>検査用: 立ち位置から見た頭の位置[m]。</summary>
        internal Vector3 FielderHeadForTest(FieldPosition pos)
        {
            var a = FielderActor(pos); var at = StagePos(a); at.y = 0f;
            return _root.transform.InverseTransformPoint(a.Animator.GetBoneTransform(HumanBodyBones.Head).position) - at;
        }

        /// <summary>検査用: 投げる手の位置[m]（ステージの座標）。左投げは体ごと鏡写しなので、骨はいつも右手。</summary>
        internal Vector3 ThrowHandForTest(FieldPosition pos) => _root.transform.InverseTransformPoint(FielderActor(pos).Animator.GetBoneTransform(HumanBodyBones.RightHand).position);

        /// <summary>検査用: 野手の収録を切り替える。</summary>
        internal void SetFielderClipForTest(FieldPosition pos, string clipName, float seek) => SetActorClip(FielderActor(pos), LoadClip(clipName), seek, 0f);

        private void ResetPoseBlend()
        {
            UndoPoseBlend();
            foreach (var b in _poseBlends.Values) { b.Seen = false; b.Running = false; }
        }

        /// <summary>足した差を外して元の姿勢へ戻す。その間に収録が骨を書き直していたら、もう元の姿勢なので何もしない。</summary>
        private void UndoPoseBlend()
        {
            foreach (var b in _poseBlends.Values)
            {
                if (!b.Written) continue;
                b.Written = false;
                bool untouched = true;
                for (int i = 1; i < BlendBones && untouched; i += 3)
                    if (b.Bones[i] != null && Quaternion.Angle(b.Bones[i].localRotation, b.Shown[i]) > 0.02f) untouched = false;
                if (!untouched) continue;
                for (int i = 0; i < BlendBones; i++) if (b.Bones[i] != null) b.Bones[i].localRotation = b.Raw[i];
                b.Bones[0].localPosition = b.RawHips;
            }
        }

        private void ApplyPoseBlend(float t)
        {
            if (PoseBlendOff) return;
            foreach (var pos in AllFieldPositions) BlendActor(FielderActor(pos), pos, t);
            for (int i = 0; i < _runnerCast.Count; i++) BlendActor(_runnerCast[i], null, t);
        }

        /// <summary>つなぐ長さ[秒]。<paramref name="gapM"/>＝頭の飛び[m]、<paramref name="untilCatch"/>＝次に捕るまで[秒]。</summary>
        internal static float PoseBlendSeconds(float gapM, float untilCatch)
        {
            float s = Mathf.Clamp(gapM * PoseBlendSecPerM, PoseBlendMinSec, PoseBlendMaxSec);
            return untilCatch > PoseBlendBeforeCatchSec ? Mathf.Min(s, untilCatch) : s;
        }

        private void BlendActor(Actor a, FieldPosition? pos, float t)
        {
            if (a?.Go == null || a.Animator == null || !a.Go.activeInHierarchy) return;
            if (!_poseBlends.TryGetValue(a, out var b))
            {
                b = new PoseBlend();
                for (int i = 0; i < BlendBones; i++) b.Bones[i] = a.Animator.GetBoneTransform((HumanBodyBones)i);
                if (b.Bones[0] == null) return;
                _poseBlends[a] = b;
            }
            var root = _root.transform; var hipsBone = b.Bones[0]; var headBone = b.Bones[(int)HumanBodyBones.Head];
            for (int i = 0; i < BlendBones; i++) if (b.Bones[i] != null) b.Raw[i] = b.Bones[i].localRotation;
            b.RawHips = hipsBone.localPosition;
            var stand = StagePos(a); stand.y = 0f;
            var hips = root.InverseTransformPoint(hipsBone.position) - stand; var hipsRot = Quaternion.Inverse(root.rotation) * hipsBone.rotation;

            bool looped = a.Clip == b.Clip && a.Clip != null && a.Clip.isLooping && a.Time < b.Time;
            bool fading = a.FadeRemaining > 0f && !(a == _catcher && CqRunning);   // 捕手の素早い送球は収録どうしをつなぐが、拾うときの前かがみは骨の後直しなのでここで受ける
            bool relay = b.Seen && pos != null && pos == _relayToThrow;   // 半身で受けた形から、腕を胸へ引き寄せて投げる形へ
            if (relay) _relayToThrow = null;
            bool cut = relay || b.Seen && !fading && !looped && (a.Clip != b.Clip || Mathf.Abs(a.Time - b.Time) > 0.25f);
            // つなぎの途中でまた切り替わったら、飛びが小さくても必ず取り直す。控えてある差は前の収録を基準にした量で、
            // 新しい収録へそのまま足すと行き過ぎる（歩き→横歩き→歩き と1コマだけ挟まる一塁手で、頭が32cm飛んだ）
            bool again = cut && b.Running, leapThrow = false;
            if (again) b.Running = false;
            if (cut && (again || relay || PoseJumped(b, hips, hipsRot))
                && (BodyClearanceAt(stand.x, stand.z) > PoseBlendFenceM || (leapThrow = pos is { } leaper && ThrowsAfterWallLeap(leaper, t))))
            {
                float gap = headBone == null ? 0f : Vector3.Distance(root.InverseTransformPoint(headBone.position) - stand, b.ShownHead);
                float untilCatch = float.PositiveInfinity;
                if (pos is { } p)
                    foreach (var e in _catchEvents)
                        if (e.Pos == p && e.TCatch > t) untilCatch = Mathf.Min(untilCatch, e.TCatch - t);
                // 二塁を踏みながら投げる野手は、踏む瞬間に足がベースに乗っていること
                if (_stepThrow.On && pos == _stepThrow.Who && _stepThrow.TStep > t) untilCatch = Mathf.Min(untilCatch, _stepThrow.TStep - t);
                bool rises = leapThrow || (pos is { } picker && float.IsPositiveInfinity(untilCatch) && ThrowsAfterPickup(picker, t));
                b.Seconds = rises ? CrouchToThrowBlendSec : relay ? _stepThrow.On && _stepThrow.Snap ? PsBlendSeconds : RelayBlendSeconds(untilCatch) : PoseBlendSeconds(gap, untilCatch);
                b.Start = t; b.Running = true;
                for (int i = 1; i < BlendBones; i++) if (b.Bones[i] != null) b.Offset[i] = Quaternion.Inverse(b.Raw[i]) * b.Shown[i];
                b.HipsOffset = b.ShownHips - hips; b.HipsRotOffset = b.ShownHipsRot * Quaternion.Inverse(hipsRot);
            }
            if (b.Running)
            {
                float u = (t - b.Start) / b.Seconds;
                if (u < 0f || u >= 1f) b.Running = false;
                else
                {
                    float w = 1f - Smooth(u);
                    for (int i = 1; i < BlendBones; i++)
                        if (b.Bones[i] != null) b.Bones[i].localRotation = b.Raw[i] * Quaternion.Slerp(Quaternion.identity, b.Offset[i], w);
                    hipsBone.rotation = root.rotation * (Quaternion.Slerp(Quaternion.identity, b.HipsRotOffset, w) * hipsRot);
                    hipsBone.position = root.TransformPoint(stand + hips + b.HipsOffset * w);
                    b.Written = true;
                }
            }
            for (int i = 0; i < BlendBones; i++) if (b.Bones[i] != null) b.Shown[i] = b.Bones[i].localRotation;
            b.ShownHips = root.InverseTransformPoint(hipsBone.position) - stand; b.ShownHipsRot = Quaternion.Inverse(root.rotation) * hipsBone.rotation;
            if (headBone != null) b.ShownHead = root.InverseTransformPoint(headBone.position) - stand;
            b.Clip = a.Clip; b.Time = a.Time; b.Seen = true;
        }

        private static bool PoseJumped(PoseBlend b, Vector3 hips, Quaternion hipsRot)
        {
            if ((b.ShownHips - hips).magnitude > PoseJumpHipsM || Quaternion.Angle(b.ShownHipsRot, hipsRot) > PoseJumpHipsDeg) return true;
            foreach (var j in PoseJumpJoints)
                if (b.Bones[(int)j] != null && Quaternion.Angle(b.Shown[(int)j], b.Raw[(int)j]) > PoseJumpJointDeg) return true;
            return false;
        }
    }
}
