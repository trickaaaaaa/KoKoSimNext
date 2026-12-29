using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 打者のトップの形（design-18 §4.5-㉟）。足上げの間にバットを頭の上へ寝かせて先を投手側へ入れ、前の腕が伸びるまで手を捕手側へ引く。
    /// 振り出しでは、引いた手をバットより先に戻す＝手から出て、バットは立ったまま遅れて出てくる。
    /// 収録はバットを持たずに振った動きで、どちらも入っていない。表示だけで、当たる瞬間の手・バット・球の位置は変えない。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>入り始め・入り切り[クリップ秒]と、前の腕の伸び（1で伸び切り）。</summary>
        private const float SwingTopFrom = 0.20f, SwingTopFull = 0.56f, SwingTopLeadReach = 0.93f;
        /// <summary>トップのバットの仰角と、投手側から背中側へ回す角度[度]。</summary>
        private const float SwingTopBatElevDeg = 40f, SwingTopBatWrapDeg = 38f;
        /// <summary>引いた手を戻し始める・戻し切る、当たるまでの残り時間[秒]。</summary>
        private const float SwingHandsFromSec = 0.20f, SwingHandsBySec = 0.07f;

        /// <summary>本塁側の逆＝打者の背中側（ステージの x の符号）。</summary>
        private float BatterBack => _batter.Mirrored ? 1f : -1f;

        private float SwingTopWeight(float t) => Ssr(SwingTopFrom, SwingTopFull, t);

        /// <summary>トップのバットの向き: 構えの向きから、頭の上へ寝て先が投手側へ入る。</summary>
        private Vector3 SwingTopAxis(float w)
        {
            float e = SwingTopBatElevDeg * Mathf.Deg2Rad, y = SwingTopBatWrapDeg * Mathf.Deg2Rad;
            var top = _root.transform.TransformDirection(new Vector3(BatterBack * Mathf.Sin(y) * Mathf.Cos(e), Mathf.Sin(e), Mathf.Cos(y) * Mathf.Cos(e)));
            // 真上を越えて入る（横へ回すと頭に当たる）
            var over = Vector3.Slerp(_batHeldAxis, _root.transform.up, 0.8f).normalized;
            return Vector3.Slerp(Vector3.Slerp(_batHeldAxis, over, w), Vector3.Slerp(over, top, w), w).normalized;
        }

        /// <summary>
        /// 当たるまでの実時間[秒]。足上げと振りで再生の速さが違うので分けて足す（1つの速さで割ると、切り替わる瞬間に進みが跳ぶ）。
        /// 振らない（見逃し）ときは無限。
        /// </summary>
        private float SwingSecondsLeft(float t, float contact)
            => contact <= 0f ? float.PositiveInfinity
                : _batter.SpeedSwitchAt > 0f && t < _batter.SpeedSwitchAt
                    ? (_batter.SpeedSwitchAt - t) / _batter.Speed + (contact - _batter.SpeedSwitchAt) / _batter.SpeedAfterSwitch : (contact - t) / _batter.Speed;

        /// <summary>トップで手を後ろへ引く: 前の腕がほぼ伸びる所まで、握りを捕手側へ。振り出しではバットより先に戻す。</summary>
        private Vector3 SwingTopGrip(Vector3 grip)
        {
            float t = _batter.Time, left = SwingSecondsLeft(t, _swingAnchorClip);
            float w = SwingTopWeight(t) * (float.IsPositiveInfinity(left) ? 1f : Smooth(Mathf.InverseLerp(SwingHandsBySec, SwingHandsFromSec, left)));
            return SwingPullGrip(grip, w);
        }

        /// <summary>前の腕の伸びが <see cref="SwingTopLeadReach"/> になる所まで、握りを捕手側へ引く（w=引く強さ）。</summary>
        private Vector3 SwingPullGrip(Vector3 grip, float w)
        {
            if (w <= 0.001f) return grip;
            var an = _batter.Animator;
            var s = an.GetBoneTransform(HumanBodyBones.LeftUpperArm).position; var e = an.GetBoneTransform(HumanBodyBones.LeftLowerArm).position; var h = an.GetBoneTransform(HumanBodyBones.LeftHand).position;
            float reach = (Vector3.Distance(s, e) + Vector3.Distance(e, h)) * SwingTopLeadReach + SwingExtendHandM;
            var dir = (-_root.transform.forward + _root.transform.up * 0.10f).normalized; var from = grip - s;
            float b = Vector3.Dot(from, dir), c = from.sqrMagnitude - reach * reach;
            float push = c >= 0f ? 0f : -b + Mathf.Sqrt(b * b - c);
            return grip + dir * (Mathf.Clamp(push, 0f, 0.24f) * w);
        }

        /// <summary>検査用: 前の腕の伸び（1で伸び切り）と、握りの高さ[m]。</summary>
        internal (float Reach, float GripY) LeadArmForTest
        {
            get
            {
                Vector3 P(HumanBodyBones b) => _batter.Animator.GetBoneTransform(b).position;
                var s = P(HumanBodyBones.LeftUpperArm); var e = P(HumanBodyBones.LeftLowerArm); var h = P(HumanBodyBones.LeftHand);
                return (Vector3.Distance(s, h) / (Vector3.Distance(s, e) + Vector3.Distance(e, h)), _root.transform.InverseTransformPoint(BatGripWorld()).y);
            }
        }
        /// <summary>検査用: バットと、打者のヘルメット。</summary>
        internal (Transform Bat, Transform Helmet) BatAndHelmetForTest => (_bat.transform, _helmetMount);
    }
}
