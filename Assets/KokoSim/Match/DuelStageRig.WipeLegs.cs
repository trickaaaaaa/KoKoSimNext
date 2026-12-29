using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 汗をぬぐう投手（<c>DuelStageRig.Wipe.cs</c>・issue #3312）の足腰。立つ収録を1点で止めた上に腕だけを重ねると、
    /// ぬぐう約3.5秒のあいだ腰と脚がまったく動かない。腕を上げる前に反対の足へ体重を移し、抜けた足のひざを緩め、
    /// 横を向く前に一度沈む（オーナー承認 2026-12-29）。腕の段取りは変えない。
    ///
    /// <para>足は着いた場所に留める。動き出しは 腰 → 背骨 → 首 の順に遅らせる（いっせいに動くと人形に見える）。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        private const float WpSpineLag = 0.07f, WpNeckLag = 0.13f;   // 腰から遅れて動く時間[秒]
        private const float WpHipToGloveM = 0.068f, WpHipToThrowM = 0.056f;   // 体重を移すときの腰の横ずれ[m]
        private const float WpHeelDeg = 13f;                         // 体重の抜けた足の、かかとの浮き
        private const float WpLegReach = 0.996f;                     // 脚を伸ばし切らない割合

        private readonly Transform[] _wpThigh = new Transform[2], _wpShin = new Transform[2], _wpFoot = new Transform[2], _wpToe = new Transform[2];
        private readonly Vector3[] _wpAnkle = new Vector3[2], _wpKneeDir = new Vector3[2];
        private readonly Quaternion[] _wpFootRot = new Quaternion[2], _wpToeRot = new Quaternion[2];

        /// <summary>0 → 1 → 0 と膨らむ山。</summary>
        private static float WpBump(float a, float b, float t) { float s = Mathf.Sin(Mathf.InverseLerp(a, b, t) * Mathf.PI); return s * s; }

        /// <summary>少し行き過ぎてから落ち着く移り方。</summary>
        private static float WpSettle(float a, float b, float t) => Ssr(a, b, t) + 0.09f * WpBump(a + (b - a) * 0.75f, b + 0.35f, t);

        /// <summary>
        /// 体重を載せている足。−1＝グラブ側／＋1＝投げる側。投げる腕を上げる前にグラブ側へ、グラブを上げる前に投げる側へ移す。
        /// 横を向く収録へつなぐ瞬間（<see cref="WpTurnAt"/>）には、遅れて動く首まで含めて0に戻っている（つなぎで姿勢を控えるため）。
        /// </summary>
        private static float WpWeight(float t)
            => -WpSettle(0f, 0.34f, t) + 2f * WpSettle(1.12f, 1.58f, t) - 1.35f * WpSettle(2.12f, 2.60f, t) + 0.35f * Ssr(2.98f, 3.38f, t);

        /// <summary>腰の沈み[m]。</summary>
        private static float WpSink(float t)
        {
            float inhale = Ssr(0.80f, 1.10f, t) * (1f - Ssr(1.95f, 2.30f, t)), exhale = Ssr(1.95f, 2.30f, t) * (1f - Ssr(2.8f, 3.3f, t));
            return 0.020f * WpBump(0.06f, 0.66f, t)                                  // 帽子を取りに行く
                 + 0.012f * Ssr(0.55f, 1.15f, t) * (1f - Ssr(1.15f, 1.50f, t))        // ぬぐう間も止めずに、ゆっくり沈み続ける
                 + 0.012f * Ssr(1.60f, 2.10f, t) * (1f - Ssr(2.15f, 2.55f, t))
                 + 0.012f * WpBump(2.34f, 2.90f, t)                                   // かぶり直す
                 - 0.005f * inhale + 0.016f * exhale
                 + 0.036f * Ssr(3.54f, 3.76f, t) * (1f - Ssr(3.82f, 4.20f, t));       // 横を向く前に沈み、伸びてセットへ
        }

        /// <summary>腕を重ねる前に、腰・脚・背骨・首を動かす。</summary>
        private void WpLegs(float t)
        {
            if (t <= 0f) return;
            var an = _pitcher.Animator; float m = MirrorSign(_pitcher);
            var hips = an.GetBoneTransform(HumanBodyBones.Hips); var spine = an.GetBoneTransform(HumanBodyBones.Spine);
            var chest = an.GetBoneTransform(HumanBodyBones.Chest); var neck = an.GetBoneTransform(HumanBodyBones.Neck);
            for (int k = 0; k < 2; k++)   // 0=左脚 1=右脚
            {
                _wpThigh[k] = an.GetBoneTransform(k == 0 ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg);
                _wpShin[k] = an.GetBoneTransform(k == 0 ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg);
                _wpFoot[k] = an.GetBoneTransform(k == 0 ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot);
                _wpToe[k] = an.GetBoneTransform(k == 0 ? HumanBodyBones.LeftToes : HumanBodyBones.RightToes);
            }
            var right = Vector3.ProjectOnPlane(_wpThigh[1].position - _wpThigh[0].position, Vector3.up).normalized; var fwd = Vector3.Cross(right, Vector3.up) * m;
            void Turn(Transform b, float deg, Vector3 axis) { if (Mathf.Abs(deg) > 0.01f) b.rotation = Quaternion.AngleAxis(deg * m, axis) * b.rotation; }
            float w = WpWeight(t), late = WpWeight(t - WpSpineLag), last = WpWeight(t - WpNeckLag);

            // 足の行き先を先に控える: 着いた場所のまま。体重の抜けた足だけ、つま先を軸にかかとが浮く
            for (int k = 0; k < 2; k++)
            {
                var toe = _wpToe[k]; _wpAnkle[k] = _wpFoot[k].position; _wpFootRot[k] = _wpFoot[k].rotation; _wpKneeDir[k] = (_wpShin[k].position - _wpThigh[k].position).normalized;
                if (toe == null) continue;
                _wpToeRot[k] = toe.rotation;
                var lift = Quaternion.AngleAxis(WpHeelDeg * Mathf.Clamp01(k == 1 ? -w : w) * m, right);
                _wpAnkle[k] = toe.position + lift * (_wpAnkle[k] - toe.position); _wpFootRot[k] = lift * _wpFootRot[k];
            }

            // 腰: 載せる足の上へ寄り、抜けた側が下がる。載せた脚は伸びる
            hips.position += right * ((w < 0f ? WpHipToGloveM : WpHipToThrowM) * w) + Vector3.up * ((w < 0f ? -0.016f : 0.004f) * w - WpSink(t));
            Turn(hips, 5f * w, fwd); Turn(hips, 5f * w, Vector3.up);
            // 背骨と首は遅れて釣り合いを取る＝顔の高さと向きは保つ
            Turn(spine, -6.5f * late, fwd); Turn(spine, -4f * late, Vector3.up); Turn(chest, -2f * late, fwd); Turn(neck, 3f * last, fwd);

            // どちらの脚も届く高さまで下げてから、足を元の場所へ戻す
            for (int i = 0; i < 4; i++) for (int k = 0; k < 2; k++)
            {
                float leg = (Vector3.Distance(_wpThigh[k].position, _wpShin[k].position) + Vector3.Distance(_wpShin[k].position, _wpFoot[k].position)) * WpLegReach;
                float over = Vector3.Distance(_wpThigh[k].position, _wpAnkle[k]) - leg; if (over > 0f) hips.position -= Vector3.up * over;
            }
            for (int k = 0; k < 2; k++)
            {
                DuelIk.TwoBoneIk(_wpThigh[k], _wpShin[k], _wpFoot[k], _wpAnkle[k], 0f, _wpKneeDir[k] * 0.4f + fwd * 0.6f + right * (k == 1 ? 0.12f : -0.12f));
                _wpFoot[k].rotation = _wpFootRot[k]; if (_wpToe[k] != null) _wpToe[k].rotation = _wpToeRot[k];
            }
        }
    }
}
