using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 併殺で二塁に入った野手の、受けてから投げるまでの速い動き（design-18 §4.5-62。オーナー指摘 2027-01-02「取ったらすぐ持ち替え、トップを作り、
    /// スナップスローするようにして」「受け取った後ステップ踏んで投げた方がいい」）。手本: 日本のプロの試合の併殺（受けてから離すまで約0.6秒）。
    ///
    /// <para>手本の割合（受ける0 → 離す1）: グラブごと投げる肩へ引いて持ち替える 0.1〜0.3／勢いを止める軸足が着く 0.32（ショートは 0.5）／球が耳の横 0.55／トップ 0.67／
    /// 踏み出した足が着く 0.8／離す 1。投げる収録は、手を腰まで下ろして大きく回し、上体を27度倒して振りかぶり、受けてからトップまでに全体の86%を使う。
    /// ここでは両手の通り道と足の運びを決め、上体の傾きに上限を掛け、振り（最後の約0.15秒）だけ収録のまま流す。</para>
    ///
    /// <para>絵だけで、受ける・離す時刻は engine のまま。割合で決めるので、持つ時間の短い（うまい）選手ほど全部が速くなる。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>球をグラブから投げる手へ移す割合（始め・終わり）。</summary>
        private const float PsTake0 = 0.18f, PsTake1 = 0.28f;
        /// <summary>投げる手の通り道（割合, 肩から 外・上・前[m]。腕の長さ50cmの体での値）。始めは受けたときの手の位置。</summary>
        private static readonly Vector4[] PsThrowHand = { new(0.13f, -0.06f, -0.06f, 0.21f), new(0.30f, 0.00f, -0.03f, 0.19f), new(0.43f, 0.06f, 0.05f, 0.15f), new(0.55f, 0.17f, 0.16f, 0.09f), new(0.67f, 0.22f, 0.21f, 0.05f), new(0.82f, 0.20f, 0.21f, 0.05f) };
        /// <summary>グラブの手の通り道（外＝グラブ側）。持ち替えた後も、両手が分かれるまで投げる手に添える。</summary>
        private static readonly Vector4[] PsGloveHand = { new(0.13f, -0.27f, -0.04f, 0.23f), new(0.30f, -0.28f, -0.02f, 0.21f), new(0.43f, -0.20f, 0.04f, 0.21f), new(0.55f, 0.04f, 0.05f, 0.27f), new(0.70f, 0.36f, 0.03f, 0.13f), new(0.84f, 0.42f, -0.06f, 0.02f) };
        /// <summary>手を収録の腕へ返す、収録の中の時刻[秒]（始め・終わり）。振り始めてから。</summary>
        private static readonly Vector2 PsThrowOut = new(1.20f, 1.28f), PsGloveOut = new(1.19f, 1.27f);
        /// <summary>勢いを止める軸足が着く割合。</summary>
        private static float PsPlantBy(bool cross) => cross ? 0.50f : 0.32f;
        /// <summary>収録の使い始め（軸足へ乗る所）と、振り始め[秒]（収録の中）。</summary>
        private const float PsClipFrom = 0.68f, PsClipSwing = StepStrideT, PsClipWhip = StepStrideT + 0.012f;
        /// <summary>腕を振る秒。足が着いてから、腰と胸が回る間は待ち、最後にこの秒で振り抜く。</summary>
        private const float PsWhipSeconds = 0.125f;
        /// <summary>受けた形から投げる形へ体をつなぐ秒（持つ時間に対する割合と、上下限）。</summary>
        private const float PsBlendShare = 0.30f, PsBlendMin = 0.14f, PsBlendMax = 0.30f;
        /// <summary>踏み出すまでの上体の傾きの上限[度]（横・前）。</summary>
        private const float PsSideMaxDeg = 5f, PsForwardMaxDeg = 12f;

        private Vector3 _psHandR, _psHandL;
        private readonly Quaternion[] _psArmRaw = new Quaternion[6], _psArmShown = new Quaternion[6];
        private bool _psArmWritten;

        private bool PsRunning(Actor a) => _stepThrow.On && _stepThrow.Snap && a?.Clip != null && ReferenceEquals(a, FielderActor(_stepThrow.Who));

        /// <summary>投げ始め: 受けた形の両手の位置を控える（収録へ切り替える前に呼ぶ）。</summary>
        private void StartPivotSnap(Actor a)
        {
            if (!PsRunning(a) || a.Animator == null) return;
            var node = a.Mirrored ? a.MirrorNode : null; var scale = node != null ? node.localScale : Vector3.one;
            if (node != null) node.localScale = Vector3.one;
            try { _psHandR = CqFromShoulder(a, true); _psHandL = CqFromShoulder(a, false); }
            finally { if (node != null) node.localScale = scale; }
        }

        /// <summary>軸足が着く時刻。</summary>
        private float PsPlantAt(in StepThrowPlan p) => Mathf.Lerp(p.TCatch, p.TRelease, PsPlantBy(_pivot.Cross));
        /// <summary>踏み出した足が着く時刻（腰と胸はもう回り始めている）。</summary>
        private float PsSwingAt(in StepThrowPlan p) => p.TRelease - PsSwingSeconds(p.TRelease - p.TCatch, _pivot.Cross);
        private static float PsSwingSeconds(float hold, bool cross) => cross ? Mathf.Clamp(hold * 0.23f, 0.13f, 0.20f) : Mathf.Clamp(hold * 0.30f, 0.17f, 0.24f);

        /// <summary>時刻 → 収録の中の時刻。軸足が着くまで・踏み出す間・足が着いて体が回る間（腕はトップのまま）・腕を振る間。</summary>
        private float PsClip(in StepThrowPlan p, float t)
        {
            float plant = PsPlantAt(p), s = PsSwingAt(p), whip = Mathf.Max(s, p.TRelease - PsWhipSeconds);
            return t <= plant ? Mathf.Lerp(PsClipFrom, StepPlantT, Mathf.InverseLerp(p.TCatch, plant, t))
                : t <= s ? Mathf.Lerp(StepPlantT, PsClipSwing, Mathf.InverseLerp(plant, s, t))
                : t <= whip ? Mathf.Lerp(PsClipSwing, PsClipWhip, Mathf.InverseLerp(s, whip, t)) : Mathf.Lerp(PsClipWhip, StepReleaseT, Mathf.InverseLerp(whip, p.TRelease, t));
        }

        /// <summary>収録を進める量（<see cref="StepActor"/> から）。</summary>
        private float PivotSnapStep(Actor a, float adv)
        {
            if (!PsRunning(a) || a.Clip.name != FieldThrowAnchors[StepThrowAnchor].Clip || a.Time < PsClipFrom - 0.01f || a.Time >= StepReleaseT) return adv;
            var p = _stepThrow; float lo = p.TCatch, hi = p.TRelease;
            for (int i = 0; i < 16; i++) { float m = (lo + hi) * 0.5f; if (PsClip(p, m) < a.Time) lo = m; else hi = m; }   // いまの収録の時刻は、プレーの何秒か
            float next = hi + adv / Mathf.Max(0.01f, a.Speed);
            return (next <= p.TRelease ? PsClip(p, next) : StepReleaseT + (next - p.TRelease)) - a.Time;
        }

        /// <summary>受けた形から投げる形へ、体をつなぐ秒。</summary>
        private float PsBlendSeconds => Mathf.Clamp((_stepThrow.TRelease - _stepThrow.TCatch) * PsBlendShare, PsBlendMin, PsBlendMax);

        /// <summary>つま先の置き場（x・高さ・z）。</summary>
        private static Vector3 PsFoot(Vector2 at, float height) => new Vector3(at.x, height, at.y);

        /// <summary>1歩: <paramref name="from"/> から <paramref name="to"/> へ、途中で <paramref name="lift"/> だけ上げて運ぶ。</summary>
        private static Vector3 PsStep(Vector3 from, Vector3 to, float u, float lift)
        {
            float k = Mathf.SmoothStep(0f, 1f, u); var p = Vector3.Lerp(from, to, k); p.y += lift * Mathf.Sin(Mathf.PI * k);
            return p;
        }

        /// <summary>割合 c（受けて動き出す 0 → 離す 1）。</summary>
        private float PsAt(float t) => Mathf.InverseLerp(_stepThrow.TFire, _stepThrow.TRelease, t);

        /// <summary>上体: 踏み出す間に倒れ込みすぎないよう、傾きに上限を掛ける（<see cref="PoseStepThrow"/> の中で、鏡を外して呼ぶ）。</summary>
        private void PsTrunk(Actor a, float ct)
        {
            float w = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.3f, 0.2f, PsPhase(_fieldT)));   // 踏み出してからは PsTurn が決める
            if (w <= 0f || !DrawnBodyYaw(a, out float yaw, out _)) return;
            var hips = a.Animator.GetBoneTransform(HumanBodyBones.Hips); var neck = a.Animator.GetBoneTransform(HumanBodyBones.Neck); var root = _root.transform; var rot = Quaternion.Euler(0f, yaw, 0f);
            var v = Quaternion.Inverse(rot) * root.InverseTransformVector(neck.position - hips.position);
            float side = Mathf.Atan2(v.x, v.y) * Mathf.Rad2Deg, fwd = Mathf.Atan2(v.z, v.y) * Mathf.Rad2Deg;
            float side2 = Mathf.Clamp(side, -PsSideMaxDeg, PsSideMaxDeg), fwd2 = Mathf.Clamp(fwd, Mathf.Lerp(18f, 4f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.15f, 0.60f, PsAt(_fieldT)))), Mathf.Lerp(20f, PsForwardMaxDeg, Mathf.InverseLerp(0.15f, 0.60f, PsAt(_fieldT))));
            var to = new Vector3(Mathf.Tan(side2 * Mathf.Deg2Rad), 1f, Mathf.Tan(fwd2 * Mathf.Deg2Rad));
            Quaternion.FromToRotation(root.TransformDirection(rot * v), root.TransformDirection(rot * to)).ToAngleAxis(out float deg, out var axis);
            if (deg > 180f) deg -= 360f;
            if (Mathf.Abs(deg) < 0.01f) return;
            RotateBone(a, HumanBodyBones.Spine, axis, deg * w * 0.5f); RotateBone(a, HumanBodyBones.Chest, axis, deg * w * 0.5f);
        }

        private static Transform[] PsArms(Actor a) => new[]
        {
            a.Animator.GetBoneTransform(HumanBodyBones.RightUpperArm), a.Animator.GetBoneTransform(HumanBodyBones.RightLowerArm), a.Animator.GetBoneTransform(HumanBodyBones.RightHand),
            a.Animator.GetBoneTransform(HumanBodyBones.LeftUpperArm), a.Animator.GetBoneTransform(HumanBodyBones.LeftLowerArm), a.Animator.GetBoneTransform(HumanBodyBones.LeftHand),
        };

        /// <summary>運んだ腕を元へ戻す（毎コマの頭・姿勢のつなぎを外す前）。</summary>
        private void UndoPivotSnapArms()
        {
            if (!_psArmWritten) return;
            _psArmWritten = false;
            var a = _stepThrow.On ? FielderActor(_stepThrow.Who) : null;
            if (a?.Animator == null) return;
            var arm = PsArms(a);
            for (int i = 0; i < 6; i++) if (Quaternion.Angle(arm[i].localRotation, _psArmShown[i]) > 0.02f) return;   // 収録が書き直した
            for (int i = 0; i < 6; i++) arm[i].localRotation = _psArmRaw[i];
        }

        /// <summary>腕: 受けた形から、持ち替え・トップまで両手を運ぶ（姿勢のつなぎの後に呼ぶ）。振り始めたら収録の腕へ返す。</summary>
        private void PosePivotSnapArms(float t)
        {
            var a = _stepThrow.On && _stepThrow.Snap && t >= _stepThrow.TFire && t < _stepThrow.TRelease ? FielderActor(_stepThrow.Who) : null;
            if (a?.Animator == null || a.Clip == null || a.Clip.name != FieldThrowAnchors[StepThrowAnchor].Clip) return;
            float c = PsAt(t), ct = StepPoseT(a, t);
            var node = a.Mirrored ? a.MirrorNode : null; var scale = node != null ? node.localScale : Vector3.one;
            if (node != null) node.localScale = Vector3.one;   // 左投げは鏡を外した空間で骨を回す
            try
            {
                var arm = PsArms(a); for (int i = 0; i < 6; i++) _psArmRaw[i] = arm[i].localRotation;
                CqChest(a, out var x, out var y, out var z);
                for (int s = 0; s < 2; s++)
                {
                    bool right = s == 0; var o = right ? PsThrowOut : PsGloveOut; float w = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(o.x, o.y, ct));
                    if (w <= 0f) continue;
                    Transform u = arm[s * 3], f = arm[s * 3 + 1], h = arm[s * 3 + 2]; var side = right ? x : -x;
                    Vector3 W(Vector3 v) => side * v.x + y * v.y + z * v.z;
                    var to = u.position + W(CqPath(right ? PsThrowHand : PsGloveHand, right ? _psHandR : _psHandL, c)) * CqArmScale(u, f, h);
                    var pole = W(CqLinear(right ? CqThrowElbow : CqMittElbow, c)).normalized;
                    DuelIk.TwoBoneIk(u, f, h, Vector3.Lerp(h.position, to, w), 0f, Vector3.Slerp((f.position - u.position).normalized, pole, w * Mathf.SmoothStep(0f, 1f, c / 0.15f)));
                }
                for (int i = 0; i < 6; i++) _psArmShown[i] = arm[i].localRotation;
                _psArmWritten = true;
            }
            finally { if (node != null) node.localScale = scale; }
        }

        /// <summary>球の位置: 持ち替えるまではグラブの中、そのあとは投げる手の中。</summary>
        private Vector3 PivotSnapBall(float t, Vector3 hand)
        {
            var a = FielderActor(_stepThrow.Who);
            return a?.Animator == null ? hand : Vector3.Lerp(GlovePocketNow(a), hand, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(PsTake0, PsTake1, PsAt(t))));
        }
    }
}
