using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 振りの下半身（design-18 §4.5-㊱）。
    ///
    ///  1. 足上げ〜踏み出し: 軸足（後ろ足）を構えで踏んだ所に留める。構えと打撃の収録は軸足の場所が19cm・向きが25度違い、
    ///     そのままつなぐと足を上げる間に滑る。体は軸足に付けて動かし、踏み出しで収録の位置へ返す（前足の着く場所は変えない）
    ///  2. 着地〜振り終わり: 腰を捕手側・上へ残し、前ひざを伸ばして突っ張る（壁）。前ひざの曲がりは腰の高さで決まる
    ///  3. 構えへ戻る間: 最後に描いた場所との差を消していく
    ///
    /// 表示だけ。体が動くぶん、当たる瞬間の握り（<see cref="SwingContactGrip"/>）の実測値も合わせてある。
    /// ここの量か区間を変えたら、握りを測り直すこと（ずれるとバットが球から外れる）。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>腰を捕手側へ残す量[m]と、その区間（着地→当たる）。End は振り終わり[クリップ秒]。</summary>
        private const float LegBackM = 0.14f, LegFrom = 0.90f, LegHit = 1.15f, LegEnd = 1.40f;
        /// <summary>前ひざの曲がり[度]: 当たる時と、振り終わり。伸ばし始め・伸ばし切り[クリップ秒]と、そのために腰を上げ下げしてよい量[m]。</summary>
        private const float LegKneeHitDeg = 18f, LegKneeEndDeg = 14f, LegKneeFrom = 0.94f, LegKneeFull = 1.16f, LegRiseMaxM = 0.12f, LegDropMaxM = 0.04f;
        /// <summary>軸足に乗るとき、軸足の真上より投手側に残す量[m]（全部乗ると後ろへ揺れすぎる）と、その入り[クリップ秒]。</summary>
        private const float PlantInsideM = 0.08f, PlantInFrom = 0.20f, PlantInFull = 0.45f;
        /// <summary>軸足に乗った体を、踏み出しで収録の位置へ返す区間（腰・前足）と、軸足のかかとが上がり始める時刻[クリップ秒]。</summary>
        private const float PlantHipsFrom = 0.55f, PlantHipsTo = 1.02f, PlantLeadTo = 0.86f, PlantHeelFrom = 0.90f;
        /// <summary>当たった後、体に引かれて軸足のつま先が前へ出る量[m]と区間[クリップ秒]。留めたままだと振り終わりで後ろの脚が伸び切る。</summary>
        private const float PlantDragM = 0.14f, PlantDragFrom = 1.12f, PlantDragTo = 1.40f;

        private Vector3 _legHips, _legLead;           // 最後に描いた腰と前足の場所（ステージの座標）
        private Vector3 _legHipsGap, _legLeadGap;     // 構えへ戻り始めたときの、描いてあった場所との差（クロスフェードの間に消す）
        private bool _legReturning;
        private bool _plantSet;                       // 構えで踏んだ軸足が控えてあるか
        private Vector3 _plantToe, _plantAnkle;       // 構えの軸足のつま先・足首（ステージの座標）
        private float _plantDrag;                     // いまつま先が前へ出ている量[m]
        private Quaternion _plantRot, _plantClipRot, _plantLastRot;   // 構えの軸足の向き・かかとが上がる直前の収録の向き・最後に当てた向き
        private float _plantSink; private bool _plantClipSet;         // 収録の足が構えより沈んでいる量[m]
        private (Vector3 Hips, Vector3 Lead, Vector3 Rear, Quaternion RearRot) _legShift;   // このコマで収録から動かした量（ワールド）と、軸足の収録の向き。振り終わりが抜くのに使う

        private (Vector3 Hips, Vector3 Lead) _stepShift;   // そのうち踏み込みのぶん。振り終わりでも残す（抜くと、着いた足が元の場所へ滑る）

        /// <summary>検査・見比べ用: 下半身の補正を切る。</summary>
        internal static bool BatterLegsOff;

        private void PlantBatterLegs()
        {
            if (BatterLegsOff) return;
            var an = _batter.Animator; var root = _root.transform;
            var foot = an.GetBoneTransform(HumanBodyBones.RightFoot); var toe = an.GetBoneTransform(HumanBodyBones.RightToes);
            if (foot == null || toe == null) return;
            bool swing = _batter.Clip == _swingMissClip && !BatterOnOwnIdle, fading = _batter.FadeRemaining > 0f && _batter.FadeDuration > 1e-4f;
            if (!swing && !(fading && _batter.FadeFromClip == _swingMissClip))
            {
                _legReturning = false; _plantClipSet = false;
                if (_batter.Clip != _batter.IdleClip || fading) { _plantSet &= _batter.Clip == _batter.IdleClip; return; }
                _plantToe = root.InverseTransformPoint(toe.position); _plantAnkle = root.InverseTransformPoint(foot.position); _plantRot = _plantLastRot = foot.rotation; _plantSet = true; RememberFrontFoot(an, root);
                return;
            }
            Vector3 Local(HumanBodyBones b) => root.InverseTransformPoint(an.GetBoneTransform(b).position);
            Vector3 hips, lead; Quaternion turn; float drag, kneeW = 0f; Vector3? knee = null;
            if (swing)
            {
                float t = _batter.Time;
                if (!_plantSet) { _plantToe = root.InverseTransformPoint(toe.position); _plantAnkle = root.InverseTransformPoint(foot.position); _plantRot = foot.rotation; _plantSet = true; }
                if (t <= PlantHeelFrom || !_plantClipSet) { _plantClipRot = foot.rotation; _plantSink = _plantToe.y - root.InverseTransformPoint(toe.position).y; _plantClipSet = true; }
                // 体は軸足に付いて動く（収録どうしの軸足の位置のずれと、つなぎの跳びがここで消える）
                float over = _plantAnkle.z - root.InverseTransformPoint(foot.position).z + PlantInsideM * Ssr(PlantInFrom, PlantInFull, t);
                var stepIn = StepInNow(t);   // 外角の球は、前の足をホームベース側へ（issue #3479）
                float drift = LungeDrift;             // 前へ出された振りは、途中から腰を残せず投手側へ流れる
                hips = new Vector3(stepIn.Hips, 0f, over * (1f - Ssr(PlantHipsFrom, PlantHipsTo, t)) - LegBackM * Ssr(LegFrom, LegHit, t) * (1f - drift) + LgHipsM * drift);
                lead = new Vector3(stepIn.Foot, _plantSink, over * (1f - Ssr(PlantHipsFrom, PlantLeadTo, t)));
                hips.y = Mathf.Lerp(BraceRise(an, root, hips, lead, t), -LgSinkM, drift);
                lead = LiftFrontFoot(an, root, hips, lead, t, out knee, out kneeW);
                turn = _plantRot * Quaternion.Inverse(_plantClipRot) * foot.rotation;
                _legReturning = false; _plantLastRot = turn; drag = _plantDrag = LungeSwing ? LgDragPreM * drift : PlantDragM * Ssr(PlantDragFrom, PlantDragTo, t);
                if (drift > 0f) turn = Quaternion.AngleAxis(LgHeelDeg * drift, root.right) * turn;   // かかとが浮いて、後ろの脚が伸びる
            }
            else
            {
                if (!_legReturning) { _legReturning = true; _legHipsGap = _legHips - Local(HumanBodyBones.Hips); _legLeadGap = _legLead - Local(HumanBodyBones.LeftFoot); _footReturnM = _liftSet ? new Vector2(_legLead.x - _liftStance.x, _legLead.z - _liftStance.z).magnitude : 0f; }
                float k = Smooth(Mathf.Clamp01(_batter.FadeRemaining / _batter.FadeDuration));
                hips = _legHipsGap * k; lead = _legLeadGap * k + Vector3.up * FootReturnLift(k); drag = _plantDrag * k; turn = Quaternion.Slerp(_plantRot, _plantLastRot, k);
            }
            // 軸足は、当たるまでつま先を構えで踏んだ所に置いたまま。かかとはつま先を支点に上がる
            var clipRot = foot.rotation; foot.rotation = turn;
            var rear = root.TransformPoint(_plantToe + Vector3.forward * drag) - toe.position;
            _legShift = (root.TransformVector(hips), root.TransformVector(lead), rear, clipRot);
            var kept = swing ? StepInNow(_batter.Time) : (0f, 0f); _stepShift = (root.TransformVector(new Vector3(kept.Item2, 0f, 0f)), root.TransformVector(new Vector3(kept.Item1, 0f, 0f)));
            DuelBatterTopOpen.ShiftHips(an, _legShift.Hips, _legShift.Lead, rear);
            if (swing && LungeToeOut(_batter.Time) is var toeOut && toeOut > 0f) { var front = an.GetBoneTransform(HumanBodyBones.LeftFoot); front.rotation = Quaternion.AngleAxis(toeOut * LungeSide, Vector3.up) * front.rotation; }
            if (knee is { } dir) PointFrontKnee(an, dir, kneeW);
            _legHips = Local(HumanBodyBones.Hips); _legLead = Local(HumanBodyBones.LeftFoot);
        }

        /// <summary>検査用: 軸足のつま先・頭・腰（ステージの座標）と、前ひざの曲がり[度]。</summary>
        internal (Vector3 RearToe, Vector3 Head, Vector3 Hips, float FrontKneeDeg) BatterLegsForTest
        {
            get
            {
                Vector3 P(HumanBodyBones b) => _root.transform.InverseTransformPoint(_batter.Animator.GetBoneTransform(b).position);
                var knee = P(HumanBodyBones.LeftLowerLeg);
                return (P(HumanBodyBones.RightToes), P(HumanBodyBones.Head), P(HumanBodyBones.Hips), Vector3.Angle(knee - P(HumanBodyBones.LeftUpperLeg), P(HumanBodyBones.LeftFoot) - knee));
            }
        }

        /// <summary>前ひざを伸ばすために腰を上げる量[m]。</summary>
        private float BraceRise(Animator an, Transform root, Vector3 hips, Vector3 lead, float t)
        {
            float w = Ssr(LegKneeFrom, LegKneeFull, t); if (w <= 0f) return 0f;
            var hip = root.InverseTransformPoint(an.GetBoneTransform(HumanBodyBones.LeftUpperLeg).position); var knee = root.InverseTransformPoint(an.GetBoneTransform(HumanBodyBones.LeftLowerLeg).position); var ankle = root.InverseTransformPoint(an.GetBoneTransform(HumanBodyBones.LeftFoot).position);
            float a = Vector3.Distance(hip, knee), b = Vector3.Distance(knee, ankle), bend = Mathf.Lerp(LegKneeHitDeg, LegKneeEndDeg, Ssr(LegHit, LegEnd, t)) * Mathf.Deg2Rad;
            float reach = Mathf.Sqrt(a * a + b * b + 2f * a * b * Mathf.Cos(bend));
            var from = hip + new Vector3(hips.x, 0f, hips.z) - ankle - lead; float flat = new Vector2(from.x, from.z).magnitude;
            return Mathf.Clamp(Mathf.Sqrt(Mathf.Max(0f, reach * reach - flat * flat)) - from.y, -LegDropMaxM, LegRiseMaxM) * w;
        }
    }
}
