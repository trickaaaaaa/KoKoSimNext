using KokoSim.Engine.Players;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 足上げの形（design-18 §4.5-㊲）。どの選手がどの形かは <see cref="BatterLegLifts"/> が決める（見た目だけの個性で、試合の結果には使わない）。
    /// 前足が地面を離れてから着くまでの通り道だけを描く。着く場所と時刻は収録のまま＝
    /// どの形でも、着いた後の体・当たる瞬間の手とバットは変わらない。
    /// 収録の足上げは、ひざが上がらず（39cm）かかとが後ろへ跳ねるだけだった。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>上げ始め・上げ切り・下ろし始め・着く[クリップ秒]。</summary>
        private const float LiftFrom = 0.15f, LiftFull = 0.50f, LiftDownFrom = 0.60f, LiftDownTo = 0.88f;
        /// <summary>上げ切ったときの太ももの角度（水平から下へ）と、本塁側から捕手側へ閉じる角度、すねを捕手側・体側へ引く角度[度]。</summary>
        private const float LiftHighThighDeg = 0f, LiftNormalThighDeg = 20f, LiftHighCloseDeg = 12f, LiftNormalCloseDeg = -6f, LiftShinBackDeg = 6f, LiftShinInDeg = 12f;
        /// <summary>つま先を下げる角度[度]。</summary>
        private const float LiftToeDownDeg = 18f;
        /// <summary>すり足: 引く量・浮かせる量[m]と、収録の足の高さ・向きへ返す区間[クリップ秒]。</summary>
        private const float SlideBackM = 0.08f, SlideUpM = 0.015f, SlideReturnFrom = 0.84f, SlideReturnTo = 0.98f;

        /// <summary>いまの打者の足の上げ方。打席の頭で画面側が入れる。</summary>
        public BatterLegLift LegLift { get; set; } = BatterLegLift.Normal;

        private Vector3 _liftStance; private Quaternion _liftStanceRot; private bool _liftSet;   // 構えの前足の場所と向き

        private void RememberFrontFoot(Animator an, Transform root)
        {
            var f = an.GetBoneTransform(HumanBodyBones.LeftFoot); _liftStance = root.InverseTransformPoint(f.position); _liftStanceRot = f.rotation; _liftSet = true;
        }

        /// <summary>前足の置き場所のずらしを、形ごとの通り道に合わせて返す。足の向きもここで決める。knee はひざを向ける先（決めないときは null）。</summary>
        private Vector3 LiftFrontFoot(Animator an, Transform root, Vector3 hips, Vector3 lead, float t, out Vector3? knee, out float kneeWeight)
        {
            knee = null; kneeWeight = 0f; if (!_liftSet || t >= SlideReturnTo) return lead;
            var foot = an.GetBoneTransform(HumanBodyBones.LeftFoot); var clip = root.InverseTransformPoint(foot.position); var land = clip + lead;
            bool fading = _batter.FadeRemaining > 0f && _batter.FadeDuration > 1e-4f;
            float up = Ssr(LiftFrom, LiftFull, t); if (fading) up = Mathf.Min(up, Smooth(1f - Mathf.Clamp01(_batter.FadeRemaining / _batter.FadeDuration)));
            float down = Ssr(LiftDownFrom, LiftDownTo, t);
            if (LegLift == BatterLegLift.Slide)
            {
                var low = Vector3.Lerp(_liftStance - Vector3.forward * (SlideBackM * up), land, Ssr(0.55f, 0.86f, t)); float back = Ssr(SlideReturnFrom, SlideReturnTo, t);
                low.y = Mathf.Lerp(_liftStance.y + SlideUpM * up, land.y, back);
                foot.rotation = Quaternion.Slerp(_liftStanceRot, foot.rotation, Ssr(0.60f, SlideReturnTo, t));
                return low - clip;
            }
            if (down >= 1f) return lead;
            var hip = root.InverseTransformPoint(an.GetBoneTransform(HumanBodyBones.LeftUpperLeg).position) + hips;
            var k0 = root.InverseTransformPoint(an.GetBoneTransform(HumanBodyBones.LeftLowerLeg).position); float a = Vector3.Distance(hip - hips, k0), b = Vector3.Distance(k0, clip);
            float th = (LegLift == BatterLegLift.High ? LiftHighThighDeg : LiftNormalThighDeg) * Mathf.Deg2Rad, close = (LegLift == BatterLegLift.High ? LiftHighCloseDeg : LiftNormalCloseDeg) * Mathf.Deg2Rad, plate = -BatterBack;
            var thigh = new Vector3(plate * Mathf.Cos(close) * Mathf.Cos(th), -Mathf.Sin(th), -Mathf.Sin(close) * Mathf.Cos(th));
            var shin = new Vector3(-plate * Mathf.Tan(LiftShinInDeg * Mathf.Deg2Rad), -1f, -Mathf.Tan(LiftShinBackDeg * Mathf.Deg2Rad)).normalized;
            var apex = hip + thigh * a + shin * b;
            knee = root.TransformDirection(thigh + Vector3.up * 0.3f); kneeWeight = up * (1f - down);
            var hang = Quaternion.AngleAxis(LiftToeDownDeg, root.TransformDirection(Vector3.back) * plate) * _liftStanceRot;
            foot.rotation = Quaternion.Slerp(Quaternion.Slerp(_liftStanceRot, hang, up), foot.rotation, down);
            return Vector3.Lerp(Vector3.Lerp(_liftStance, apex, up), land, down) - clip;
        }

        /// <summary>検査用: 前足のひざの高さ・つま先・足首（ステージの座標）。</summary>
        internal (float KneeY, Vector3 Toe, Vector3 Ankle) FrontLegForTest
        {
            get
            {
                Vector3 P(HumanBodyBones b) => _root.transform.InverseTransformPoint(_batter.Animator.GetBoneTransform(b).position);
                return (P(HumanBodyBones.LeftLowerLeg).y, P(HumanBodyBones.LeftToes), P(HumanBodyBones.LeftFoot));
            }
        }

        /// <summary>前ひざの向きを、上げた太ももの向きへ寄せる（足首は動かさない）。</summary>
        private static void PointFrontKnee(Animator an, Vector3 dir, float w)
        {
            if (w <= 0.001f) return;
            var u = an.GetBoneTransform(HumanBodyBones.LeftUpperLeg); var l = an.GetBoneTransform(HumanBodyBones.LeftLowerLeg); var f = an.GetBoneTransform(HumanBodyBones.LeftFoot); var rot = f.rotation;
            var axis = (f.position - u.position).normalized; var now = Vector3.ProjectOnPlane(l.position - u.position, axis).normalized; var want = Vector3.ProjectOnPlane(dir, axis).normalized;
            if (now.sqrMagnitude < 0.5f || want.sqrMagnitude < 0.5f) return;
            DuelIk.TwoBoneIk(u, l, f, f.position, 0f, Vector3.Slerp(now, want, w)); f.rotation = rot;
        }
    }
}
