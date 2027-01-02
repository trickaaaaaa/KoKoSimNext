using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 併殺で二塁に入った野手の、腰から下（design-18 §4.5-62）。足の運びと腰の通り道を先に決め、脚はそこへ無理のない角度で合わせる。
    ///
    /// <para>収録の脚をそのまま足の置き場へ引っ張ると、届かずに伸び切る・足首が33度まで折れる・体の内側へ34度交差する、が起きた。収録の骨盤は30度傾くので、
    /// 胸だけ起こすと胴がS字に折れた（オーナー指摘 2027-01-02「足の腰の角度が急すぎるとことか、グニャってなってるとこある」）。
    /// ここでは、足の裏を地面に平らに置く・ひざをつま先の向きへ曲げる・届かない分は踵を上げる・骨盤ごと起こす、で組む。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>1歩: 足を上げる時刻・着く時刻と、つま先の着く所（x・高さ・z）・つま先の向き[度]・途中で上げる高さ[m]・着いた後の踵の上がり[度]。同じ所へ高さ0で「着く」歩は、着いたまま向きだけ変える。</summary>
        private readonly struct PivotStep
        {
            public readonly float Lift, Land, Yaw, Height, Heel; public readonly Vector3 To;
            public PivotStep(float lift, float land, Vector3 to, float yaw, float height, float heel) { Lift = lift; Land = land; To = to; Yaw = yaw; Height = height; Heel = heel; }
        }

        /// <summary>脚を伸ばす上限（脚の長さに対する割合。ひざが約20度曲がったまま）と、踵を上げる上限[度]。</summary>
        private const float PivotLegReach = 0.985f, PivotHeelMaxDeg = 42f;
        /// <summary>足首（すねと足の甲）の角度の下限[度]。体が足を越えてこれより折れるときは、踵を上げる。</summary>
        private const float PivotAnkleMinDeg = 72f;
        /// <summary>離した後、足と腰をここまで決める[秒]と、収録へ返すのにかける秒。</summary>
        private const float PivotFollowSeconds = 1.30f, PivotFollowOutSeconds = 0.40f;

        /// <summary>いまの足の置き場とつま先の向き。</summary>
        private static (Vector3 Toe, float Yaw, float Heel) PivotFootAt(PivotStep[] steps, float t)
        {
            var at = steps[0].To; float yaw = steps[0].Yaw, heel = steps[0].Heel;
            for (int i = 1; i < steps.Length && t > steps[i].Lift; i++)
            {
                float u = Mathf.InverseLerp(steps[i].Lift, steps[i].Land, t);
                at = PsStep(at, steps[i].To, u, steps[i].Height); yaw = Mathf.LerpAngle(yaw, steps[i].Yaw, Mathf.SmoothStep(0f, 1f, u)); heel = Mathf.Lerp(heel, steps[i].Heel, Mathf.SmoothStep(0f, 1f, u));
            }
            return (at, yaw, heel);
        }

        private readonly Quaternion[] _pivotLegRaw = new Quaternion[6], _pivotLegShown = new Quaternion[6];
        private bool _pivotLegWritten;

        private static Transform[] PivotLegs(Actor a) => new[]
        {
            a.Animator.GetBoneTransform(HumanBodyBones.RightUpperLeg), a.Animator.GetBoneTransform(HumanBodyBones.RightLowerLeg), a.Animator.GetBoneTransform(HumanBodyBones.RightFoot),
            a.Animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg), a.Animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg), a.Animator.GetBoneTransform(HumanBodyBones.LeftFoot),
        };

        /// <summary>組んだ両脚を元へ戻す（毎コマの頭・姿勢のつなぎを外す前）。</summary>
        private void UndoPivotFeet()
        {
            if (!_pivotLegWritten) return;
            _pivotLegWritten = false;
            var a = _pivot.On ? FielderActor(_pivot.Who) : null;
            if (a?.Animator == null) return;
            var leg = PivotLegs(a);
            for (int i = 0; i < 6; i++) if (Quaternion.Angle(leg[i].localRotation, _pivotLegShown[i]) > 0.02f) return;   // 収録が書き直した
            for (int i = 0; i < 6; i++) leg[i].localRotation = _pivotLegRaw[i];
        }

        /// <summary>
        /// 両脚を、決めた足の運びどおりに組む。走り込みの最後の2歩から、投げ終えて後ろの足が前へ着くまで。姿勢のつなぎ（<see cref="ApplyPoseBlend"/>）の
        /// 後に呼ぶ＝先に組むと、受ける形から投げる形へつなぐ間に足が滑る。
        /// </summary>
        private void PosePivotFeet(float t)
        {
            var a = _pivot.On ? FielderActor(_pivot.Who) : null;
            if (a?.Animator == null) return;
            float start = float.PositiveInfinity;
            foreach (var e in _catchEvents) if (e.Relay && e.Fired && IsPivotCatch(e.Pos, e.TCatch)) start = e.TStart;
            if (float.IsInfinity(start)) return;
            bool planned = _stepThrow.On && _stepThrow.Snap && _stepThrow.Who == _pivot.Who;
            if (!planned && t >= _pivot.TCatch + 0.1f) return;   // 踏み出して投げる予定が無い（ふつうの送球に任せる）
            float w = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(start, start + PivotFootSeconds, t)) * (planned ? PivotFollowWeight(t) : 1f);
            if (w <= 0f) return;
            var node = a.Mirrored ? a.MirrorNode : null; var scale = node != null ? node.localScale : Vector3.one; float mir = MirrorSign(a);
            if (node != null) node.localScale = Vector3.one;   // 左投げは鏡を外した空間で骨を回す
            try
            {
                var leg = PivotLegs(a); for (int i = 0; i < 6; i++) _pivotLegRaw[i] = leg[i].localRotation;
                var thrw = PivotFootAt(_pivot.ThrowSteps, t); var glove = PivotFootAt(_pivot.GloveSteps, t);
                PivotLeg(a, leg[0], leg[1], leg[2], a.FootFlatR, a.ArchR, thrw.Toe, thrw.Yaw, thrw.Heel, w, mir);
                PivotLeg(a, leg[3], leg[4], leg[5], a.FootFlatL, a.ArchL, glove.Toe, glove.Yaw, glove.Heel, w, mir);
                for (int i = 0; i < 6; i++) _pivotLegShown[i] = leg[i].localRotation;
                _pivotLegWritten = true;
            }
            finally { if (node != null) node.localScale = scale; }
        }

        private float PivotFollowWeight(float t) => 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(_stepThrow.TRelease + PivotFollowSeconds, _stepThrow.TRelease + PivotFollowSeconds + PivotFollowOutSeconds, t));

        /// <summary>
        /// 片脚を組む。足の裏は平ら（<paramref name="flat"/>・<paramref name="arch"/>＝立ち姿の足の向きと、足首からつま先まで）。届かなければ踵を上げ、それでも届かない分だけ足を寄せる。
        /// ひざは、つま先の向きと骨盤の正面の間へ曲げる。
        /// </summary>
        private void PivotLeg(Actor a, Transform upper, Transform lower, Transform foot, Quaternion flat, Vector3 arch, Vector3 toe, float yaw, float heel, float weight, float mir)
        {
            var root = _root.transform; var spin = Quaternion.Euler(0f, yaw * mir, 0f);
            Vector3 hip = root.InverseTransformPoint(upper.position), at = new Vector3(toe.x * mir, a.GroundY + toe.y + StepToeRestM, toe.z), ahead = spin * Vector3.forward;
            float reach = (Vector3.Distance(upper.position, lower.position) + Vector3.Distance(lower.position, foot.position)) * PivotLegReach;
            arch = spin * arch; var side = Vector3.Cross(Vector3.up, ahead); float most = Mathf.Max(heel, PivotHeelMaxDeg);
            Vector3 Ankle(float deg) => at - Quaternion.AngleAxis(deg, side) * arch;
            if ((Ankle(heel) - hip).magnitude > reach)
            {
                float lo = heel, hi = most;
                for (int i = 0; i < 10; i++) { float m = (lo + hi) * 0.5f; if ((Ankle(m) - hip).magnitude > reach) lo = m; else hi = m; }
                heel = hi;
                var d = Ankle(heel) - hip; float flatReach = Mathf.Sqrt(Mathf.Max(0.01f, reach * reach - d.y * d.y)), over = new Vector2(d.x, d.z).magnitude - flatReach;
                if (over > 0f) at -= new Vector3(d.x, 0f, d.z).normalized * over;
            }
            var pelvis = root.InverseTransformDirection(a.Animator.GetBoneTransform(HumanBodyBones.Hips).rotation * Vector3.forward); pelvis.y = 0f;
            Vector3 from = root.InverseTransformPoint(foot.position), pole = root.TransformDirection((ahead * 0.65f + pelvis.normalized * 0.35f).normalized); var clip = Quaternion.Inverse(root.rotation) * foot.rotation;
            for (int pass = 0; ; pass++)
            {
                DuelIk.TwoBoneIk(upper, lower, foot, root.TransformPoint(Vector3.Lerp(from, Ankle(heel), weight)), 0f, pole);
                float bent = Vector3.Angle(root.InverseTransformDirection(lower.position - foot.position), Quaternion.AngleAxis(heel, side) * arch);
                if (pass == 3 || bent >= PivotAnkleMinDeg - 0.5f || heel >= most) break;
                heel = Mathf.Min(most, heel + PivotAnkleMinDeg - bent);
            }
            foot.rotation = root.rotation * Quaternion.Slerp(clip, Quaternion.AngleAxis(heel, side) * spin * flat, weight);
        }

        /// <summary>腰の高さ（割合 → 足元から[m]。1を超えたら離した後）。低いまま受けて低いまま踏み出し、投げ終えたら起きる。</summary>
        private static readonly Vector2[] PsHipsHeight = { new(0f, 0.68f), new(0.30f, 0.66f), new(0.60f, 0.65f), new(0.80f, 0.66f), new(1f, 0.70f), new(1.7f, 0.80f) };
        /// <summary>収録の骨盤の傾きを残す上限[度]。収録は踏み出す間に30度・離した後に64度まで傾く＝いったん起こし、前への傾きは <see cref="PsLean"/> で付け直す。</summary>
        private const float PsPelvisTiltDeg = 8f;
        /// <summary>
        /// 体の回る順番（u → 一塁に対する向き[度]。90＝横向き・0＝正面）。u は 0＝踏み出し始める・1＝足が着く・2＝離す。
        /// 後ろ足で押して<b>腰が先に開き、胸は遅れて回り、腕が最後</b>。収録では足が着くまで腰も胸も止まったままで、最後の0.1秒に腕と同時に回っていた
        /// ＝腕の力だけで投げて見えた（オーナー指摘 2027-01-02）。
        /// </summary>
        private static readonly Vector2[] PsPelvisTurn = { new(0f, 86f), new(0.5f, 76f), new(1f, 47f), new(1.5f, 16f), new(2f, -6f), new(2.25f, -18f) };
        private static readonly Vector2[] PsChestTurn = { new(0f, 94f), new(0.6f, 98f), new(1f, 85f), new(1.4f, 54f), new(1.75f, 9f), new(2f, -26f), new(2.25f, -50f) };
        /// <summary>上体の、一塁への傾き（u → 度。負は後ろ足の側）。足が着くまでは後ろ足に残し、離すときに乗せ、投げ終えたら戻る。</summary>
        private static readonly Vector2[] PsLean = { new(0f, -3f), new(0.7f, -9f), new(1f, -6f), new(1.5f, 8f), new(2f, 21f), new(2.3f, 31f), new(2.7f, 26f), new(3.4f, 10f) };
        private Quaternion _psHipsRaw, _psHipsShown;
        private bool _psHipsWritten;

        /// <summary>割合（受ける0 → 離す1。離した後は0.6秒で1ずつ進む）。</summary>
        private float PsShare(float t) => t > _stepThrow.TRelease ? 1f + (t - _stepThrow.TRelease) / 0.6f : (t - _stepThrow.TCatch) / Mathf.Max(0.1f, _stepThrow.TRelease - _stepThrow.TCatch);

        /// <summary>骨盤を起こす（鏡を外して呼ぶ）。胸だけを起こすと胴がS字に折れるので、上体ごと起こす。</summary>
        private void PsPelvis(Actor a, float t)
        {
            var hips = a.Animator.GetBoneTransform(HumanBodyBones.Hips); _psHipsRaw = hips.localRotation;
            var x = a.Animator.GetBoneTransform(HumanBodyBones.RightUpperLeg).position - a.Animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg).position;
            var up = Vector3.ProjectOnPlane(a.Animator.GetBoneTransform(HumanBodyBones.Spine).position - hips.position, x.normalized).normalized;
            float tilt = Vector3.Angle(up, _root.transform.up), over = tilt - PsPelvisTiltDeg;
            if (over > 0f) hips.rotation = Quaternion.AngleAxis(over * PivotFollowWeight(t), Vector3.Cross(up, _root.transform.up).normalized) * hips.rotation;
            _psHipsShown = hips.localRotation; _psHipsWritten = true;
        }

        /// <summary>踏み出し始める・足が着く・離す を 0・1・2 とした進み（離した後は0.6秒で1ずつ）。</summary>
        private float PsPhase(float t)
        {
            float from = Mathf.Lerp(_stepThrow.TCatch, _stepThrow.TRelease, _pivot.Cross ? 0.50f : 0.42f), by = PsSwingAt(_stepThrow);
            return t > _stepThrow.TRelease ? 2f + (t - _stepThrow.TRelease) / 0.6f : t > by ? 1f + Mathf.InverseLerp(by, _stepThrow.TRelease, t) : (t - from) / Mathf.Max(0.05f, by - from);
        }

        /// <summary>腰・胸の順に回し、上体を一塁へ乗せる（鏡を外して呼ぶ）。</summary>
        private void PsTurn(Actor a, float t)
        {
            var hips = a.Animator.GetBoneTransform(HumanBodyBones.Hips);
            float u = PsPhase(t), w = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.5f, 0.2f, u)), mir = MirrorSign(a), aim = _stepThrow.TargetYaw * mir;
            if (w <= 0f) return;
            var up = _root.transform.up; float turn = w * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(2f, 2.3f, u)));
            if (turn > 0f && DrawnBodyYaw(a, out float pelvis, out float chest))
            {
                float p = Mathf.DeltaAngle(Mathf.DeltaAngle(aim, pelvis), CqCurve(PsPelvisTurn, u)) * turn, c = Mathf.DeltaAngle(Mathf.DeltaAngle(aim, chest), CqCurve(PsChestTurn, u)) * turn - p;
                hips.rotation = Quaternion.AngleAxis(p, up) * hips.rotation;
                RotateBone(a, HumanBodyBones.Spine, up, c * 0.5f); RotateBone(a, HumanBodyBones.Chest, up, c * 0.5f);
            }
            var to = _root.transform.TransformDirection(Quaternion.Euler(0f, aim, 0f) * Vector3.forward); var trunk = a.Animator.GetBoneTransform(HumanBodyBones.Neck).position - hips.position;
            float lean = (CqCurve(PsLean, u) - Mathf.Atan2(Vector3.Dot(trunk, to), Vector3.Dot(trunk, up)) * Mathf.Rad2Deg) * w * PivotFollowWeight(t); var across = Vector3.Cross(up, to);
            hips.rotation = Quaternion.AngleAxis(lean * 0.55f, across) * hips.rotation; RotateBone(a, HumanBodyBones.Spine, across, lean * 0.45f);
            _psHipsShown = hips.localRotation;
        }

        private void UndoPsPelvis(Actor a)
        {
            if (!_psHipsWritten) return;
            _psHipsWritten = false;
            var hips = a?.Animator != null ? a.Animator.GetBoneTransform(HumanBodyBones.Hips) : null;
            if (hips != null && Quaternion.Angle(hips.localRotation, _psHipsShown) <= 0.02f) hips.localRotation = _psHipsRaw;
        }

        /// <summary>
        /// 体の位置（<see cref="LockStepThrowBody"/> から）: 腰を決めた通り道に乗せる（<see cref="PivotHipsAt"/>）。足は後から合わせる。
        /// 収録の足に体を合わせると、軸足の上まで行き過ぎてから戻る＝意味のないステップに見えた。
        /// </summary>
        private void PsLockBody(Actor a, float t)
        {
            var hips = StepAt(a, HumanBodyBones.Hips);
            var d = PivotHipsAt(t) - StepXZ(a, HumanBodyBones.Hips);
            _stepThrow.Shift += d;
            var move = new Vector3(d.x * MirrorSign(a), 0f, d.y);
            a.BasePos += move;
            a.Go.transform.localPosition += move + Vector3.up * ((CqCurve(PsHipsHeight, PsShare(t)) - (hips.y - a.GroundY)) * PivotFollowWeight(t));
        }

        /// <summary>腰の位置。走ってきた勢いがだんだん止まり、踏み出す間に一塁へ乗っていき、投げ終えたら踏み出した足の上に立つ。</summary>
        private Vector2 PivotHipsAt(float t)
        {
            float c = PsShare(Mathf.Min(t, _stepThrow.TRelease)), by = PsShare(PsSwingAt(_stepThrow));
            var at = SecondBag + _pivot.Along * CqCurve(_pivot.Cross ? PivotCrossBody : PivotStepBody, c);
            at = Vector2.Lerp(at, _pivot.HipsEnd, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.36f, by, c)));
            at = Vector2.Lerp(at, _pivot.HipsRelease, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(by - 0.22f, 1.03f, c)));
            return Vector2.Lerp(at, _pivot.HipsAfter, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.05f, 0.50f, t - _stepThrow.TRelease)));
        }
    }
}
