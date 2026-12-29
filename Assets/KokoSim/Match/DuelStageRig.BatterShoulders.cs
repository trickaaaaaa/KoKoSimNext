using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 足上げ〜トップ〜振り出しで、後ろの肩とひじが上がりすぎるのを下げる（design-18 §4.5-㉝・オーナー指摘 2026-12-29）。
    /// 収録は、トップで後ろの肩が前の肩より13cm高く（肩の線が24度傾く）、ひじは肩より10cm上へ張り出す。
    ///
    /// 後ろの鎖骨を下げ、胸から上を倒して肩の線を水平に近づけ、ひじを肩より下へ置く。<b>両手の位置と向き・顔の向きは変えない</b>＝
    /// バットの構え・当たる瞬間の握り（<see cref="SwingContactGrip"/>）には影響しない。当たる前に重みを0へ戻す。
    /// 骨の右が後ろの腕（左打者は鏡映なので同じ式で動く）。ポーズを書き直した直後に1回だけ当てる。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>効かせる窓（打撃の収録の時刻[秒]）: 入り始め・入り切り・抜け始め・抜け切り。</summary>
        private const float ShoulderInFrom = 0.15f, ShoulderInFull = 0.40f, ShoulderOutFrom = 0.88f, ShoulderOutTo = 1.00f;
        /// <summary>後ろの鎖骨を下げる角度[度]と、残した肩の線の傾き[度]（正＝後ろの肩が高い）、ひじを肩より下げる角度[度]。</summary>
        private const float ShoulderClavicleDeg = 20f, ShoulderLineDeg = 4f, ShoulderElbowDownDeg = 24f;

        private float _shoulderLastWeight;   // 打撃の収録の上で最後に当てた重み（構えへ戻るクロスフェードの間に減らす）

        private static readonly (HumanBodyBones Bone, float Share)[] ShoulderChain =
            { (HumanBodyBones.Spine, 0.30f), (HumanBodyBones.Chest, 0.35f), (HumanBodyBones.UpperChest, 0.35f) };

        private float BatterShoulderWeight()
        {
            bool fading = _batter.FadeRemaining > 0f && _batter.FadeDuration > 1e-4f;
            if (_batter.Clip == _swingMissClip && !BatterOnOwnIdle)
            {
                float t = _batter.Time, w = Ssr(ShoulderInFrom, ShoulderInFull, t) * (1f - Ssr(ShoulderOutFrom, ShoulderOutTo, t));
                if (fading && _batter.FadeFromClip != _swingMissClip) w *= Mathf.Clamp01(1f - _batter.FadeRemaining / _batter.FadeDuration);
                return _shoulderLastWeight = w;
            }
            if (fading && _batter.FadeFromClip == _swingMissClip) return _shoulderLastWeight * Mathf.Clamp01(_batter.FadeRemaining / _batter.FadeDuration);
            return _shoulderLastWeight = 0f;
        }

        private void LevelBatterShoulders()
        {
            float w = BatterShoulderWeight();
            if (w <= 0.001f || BatterShouldersOff) return;
            var an = _batter.Animator; Transform B(HumanBodyBones b) => an.GetBoneTransform(b);
            var lu = B(HumanBodyBones.LeftUpperArm); var ll = B(HumanBodyBones.LeftLowerArm); var lh = B(HumanBodyBones.LeftHand);
            var ru = B(HumanBodyBones.RightUpperArm); var rl = B(HumanBodyBones.RightLowerArm); var rh = B(HumanBodyBones.RightHand);
            var clavicle = B(HumanBodyBones.RightShoulder); var head = B(HumanBodyBones.Head);
            if (lu == null || ll == null || lh == null || ru == null || rl == null || rh == null || clavicle == null || head == null) return;
            var (lp, lr, rp, rr, face) = (lh.position, lh.rotation, rh.position, rh.rotation, head.rotation);

            var collar = ru.position - clavicle.position;
            clavicle.rotation = Quaternion.FromToRotation(collar, Tilted(collar, Elevation(collar) - ShoulderClavicleDeg * w)) * clavicle.rotation;
            var line = ru.position - lu.position; float over = (Elevation(line) - ShoulderLineDeg) * w;
            if (over > 0f)
            {
                var lean = Quaternion.FromToRotation(line, Tilted(line, Elevation(line) - over));
                float present = 0f; foreach (var (bone, share) in ShoulderChain) if (B(bone) != null) present += share;
                if (present > 0f)
                    foreach (var (bone, share) in ShoulderChain)
                        if (B(bone) is { } t && t != null) t.rotation = Quaternion.Slerp(Quaternion.identity, lean, share / present) * t.rotation;
            }
            head.rotation = face;

            // 手は元の場所へ。後ろのひじは、いまの向きのまま高さだけ肩より下へ
            DuelIk.TwoBoneIk(lu, ll, lh, lp, 0f); lh.rotation = lr;
            var out0 = rl.position - ru.position; float el = Elevation(out0);
            DuelIk.TwoBoneIk(ru, rl, rh, rp, 0f, Tilted(out0, Mathf.Min(el, Mathf.Lerp(el, -ShoulderElbowDownDeg, w)))); rh.rotation = rr;

            static float Elevation(Vector3 v) => Mathf.Atan2(v.y, new Vector2(v.x, v.z).magnitude) * Mathf.Rad2Deg;
            static Vector3 Tilted(Vector3 v, float deg)
            {
                var h = new Vector3(v.x, 0f, v.z); if (h.sqrMagnitude < 1e-8f) return v;
                return (h.normalized * Mathf.Cos(deg * Mathf.Deg2Rad) + Vector3.up * Mathf.Sin(deg * Mathf.Deg2Rad)) * v.magnitude;
            }
        }

        /// <summary>検査・見比べ用: 肩の補正を切る。</summary>
        internal static bool BatterShouldersOff;

        /// <summary>検査用: 後ろの肩が前の肩より高い量[m]・後ろのひじの肩からの高さ[m]。</summary>
        internal (float ShoulderUp, float ElbowUp) BatterShouldersForTest
        {
            get
            {
                Vector3 P(HumanBodyBones b) => _root.transform.InverseTransformPoint(_batter.Animator.GetBoneTransform(b).position);
                var r = P(HumanBodyBones.RightUpperArm);
                return (r.y - P(HumanBodyBones.LeftUpperArm).y, P(HumanBodyBones.RightLowerArm).y - r.y);
            }
        }
    }
}
