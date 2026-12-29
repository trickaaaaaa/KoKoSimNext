using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 投手が打席の頭で、投げる側の足でプレートの前の土をかきならし、踏み固めてからセットに入る（design-18 §4.5-㊷）。
    ///
    /// <para>段取りは汗ぬぐい（<c>DuelStageRig.Wipe.cs</c>）と同じ＝正面を向いて立つ収録の上に重ね、横を向く収録でセットへ入る。やめる条件も同じ。
    /// グラブの側の足に乗り、腰 → 足 → 腕 の順に動く。顔はならしている所を見る。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        private const float RkFirst = 0.28f, RkPeriod = 0.60f;       // 1かき目の始まり・1かきの長さ[秒]
        private const float RkSwing = 0.24f, RkDrag = 0.32f;         // 足を前へ運ぶ・手前へ引く
        private const float RkPat = 0.36f, RkHome = 0.30f;           // 踏み固める・足を戻す
        private const float RkFrontM = 0.32f, RkBackM = 0.06f;       // 足の行き先（立っていた所から本塁の側へ[m]）。プレートの手前の土だけをかく

        private const float RkSoftM = 0.035f;                        // 腰を滑らかに沈める幅[m]

        private const int RkStrokes = 2;                             // かく回数（オーナー決定 2026-12-29。3回も試した）
        private const float RkPatAt = RkFirst + RkPeriod * RkStrokes, RkHomeAt = RkPatAt + RkPat;
        /// <summary>横を向き始める秒。</summary>
        private const float RkTurnAt = RkHomeAt + RkHome + 0.04f;

        private float _rkSize = 1f;

        /// <summary>マウンドをならす場面に入る。動き出すのは <see cref="RunPitcherWipe"/> から（汗ぬぐいと同じ待たせ方）。</summary>
        /// <remarks>順番が来ているか（<see cref="PitcherSwayPlan.RakeDue"/>）は打席の頭で、左右を当て直した後に1回だけ見る。</remarks>
        public bool MaybePrepareMoundRake()
        {
            if (!_swPlan.RakeDue || !PrepareMoundRake(_swPlan.NextSize())) return false;
            _swPlan.Raked();
            return true;
        }

        /// <summary>ならすのをやめて、いつものセットへ戻す（高速試合モード）。ならしていなければ何もしない。</summary>
        public void StopMoundRake() { if (_wpRake) WpStop(); }

        internal bool PrepareMoundRake(float size)
        {
            if (!Available || _wpOn || _pitcher == null || _toActive || _otActive || _woActive || _fieldPlay != null) return false;
            _rkSize = size;
            return WpBegin(rake: true);
        }

        /// <summary>ならし始めから、セットで約0.4秒止まり終わるまで[秒]。ここまで1球目を待たせる。</summary>
        internal const float MoundRakeSeconds = PitcherWipeTotalSeconds + RkTurnAt - WpTurnAt;

        /// <summary>ならす足の、立っていた所からのずれ（本塁の側へ・投げる側へ・上へ[m]）と、かかとの浮き[度]。</summary>
        private (float Fwd, float Side, float Up, float Heel) RakeFoot(float t)
        {
            float f = 0f, s = 0f, u = 0f, h = 0f;
            for (int i = 0; i < RkStrokes; i++)
            {
                float a = RkFirst + RkPeriod * i, front = (RkFrontM - 0.05f * i) * _rkSize, side = -0.05f + 0.07f * i;   // 1かきごとに、少しずつ外へ
                float swing = Ssr(a, a + RkSwing, t), drag = Ssr(a + RkSwing, a + RkSwing + RkDrag, t);
                f = Mathf.Lerp(Mathf.Lerp(f, front, swing), RkBackM, drag); s = Mathf.Lerp(Mathf.Lerp(s, side, swing), side + 0.05f, drag);
                u += 0.075f * WpBump(a, a + RkSwing + 0.02f, t);
                h = Mathf.Lerp(Mathf.Lerp(h, 4f, swing), 24f, drag) + 16f * WpBump(a - 0.04f, a + RkSwing * 0.8f, t);
            }
            // 踏み固める: 持ち上げて、トンと下ろす
            float up = Ssr(RkPatAt, RkPatAt + 0.20f, t), stamp = Mathf.InverseLerp(RkPatAt + 0.20f, RkPatAt + 0.29f, t); stamp *= stamp;
            f = Mathf.Lerp(f, 0.14f, up); s = Mathf.Lerp(s, 0.02f, up); h = Mathf.Lerp(h, 0f, up); u += 0.10f * up * (1f - stamp);
            // 足を戻す
            float home = Ssr(RkHomeAt, RkHomeAt + RkHome, t);
            return (Mathf.Lerp(f, 0f, home), Mathf.Lerp(s, 0f, home), u + 0.035f * WpBump(RkHomeAt, RkHomeAt + RkHome, t), h);
        }

        private void PoseMoundRake(float t)
        {
            if (t <= 0f) return;
            // 左投げは鏡を外した空間で組む
            var node = _pitcher.Mirrored ? _pitcher.MirrorNode : null; var mirrored = node != null ? node.localScale : Vector3.one; if (node != null) node.localScale = Vector3.one;
            try { RakeBody(t); } finally { if (node != null) node.localScale = mirrored; }
        }

        private void RakeBody(float t)
        {
            var an = _pitcher.Animator; Transform B(HumanBodyBones b) => an.GetBoneTransform(b);
            Transform hips = B(HumanBodyBones.Hips), spine = B(HumanBodyBones.Spine), chest = B(HumanBodyBones.Chest), neck = B(HumanBodyBones.Neck), head = B(HumanBodyBones.Head);
            for (int k = 0; k < 2; k++)
            {
                _wpThigh[k] = B(k == 0 ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg); _wpShin[k] = B(k == 0 ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg);
                _wpFoot[k] = B(k == 0 ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot); _wpToe[k] = B(k == 0 ? HumanBodyBones.LeftToes : HumanBodyBones.RightToes);
                _wpAnkle[k] = _wpFoot[k].position; _wpFootRot[k] = _wpFoot[k].rotation; _wpKneeDir[k] = (_wpShin[k].position - _wpThigh[k].position).normalized;
                if (_wpToe[k] != null) _wpToeRot[k] = _wpToe[k].rotation;
            }
            var up = Vector3.up; var right = Vector3.ProjectOnPlane(_wpThigh[1].position - _wpThigh[0].position, up).normalized; var fwd = Vector3.Cross(right, up);
            void Turn(Transform b, float deg, Vector3 axis) { if (b != null && Mathf.Abs(deg) > 0.01f) b.rotation = Quaternion.AngleAxis(deg, axis) * b.rotation; }

            float end = RkHomeAt + RkHome;
            float Load(float x) => Ssr(0f, 0.32f, x) * (1f - Ssr(end - 0.34f, end, x));
            float load = Load(t), late = Load(t - WpSpineLag), look = Ssr(0.02f, 0.34f, t) * (1f - Ssr(RkHomeAt - 0.06f, RkHomeAt + 0.26f, t));
            var foot = RakeFoot(t); var lead = RakeFoot(t + 0.05f); var drag = RakeFoot(t - 0.08f);   // 腰は足より先に、腕は後に動く
            float stamp = WpBump(RkPatAt + 0.24f, RkPatAt + 0.44f, t);

            // ならす足: つま先を軸にかかとを浮かせ、着けたまま手前へ引く
            if (_wpToe[1] != null)
            {
                var toe = _wpToe[1].position; var lift = Quaternion.AngleAxis(foot.Heel, right);
                _wpAnkle[1] = toe + fwd * foot.Fwd + right * foot.Side + up * foot.Up + lift * (_wpAnkle[1] - toe); _wpFootRot[1] = lift * _wpFootRot[1];
                _wpToeRot[1] = Quaternion.Slerp(Quaternion.identity, lift, Mathf.Clamp01(foot.Up / 0.03f)) * _wpToeRot[1];
            }

            // 腰: グラブの側の足の上へ寄って沈む。足の出し入れにつれて回る
            float over = Vector3.Dot(_wpAnkle[0] - hips.position, right);
            hips.position += right * (over * 0.70f * load) + up * (0.014f * load - 0.012f * stamp) + fwd * (load * (0.03f + 0.04f * Mathf.Clamp01(lead.Fwd / RkFrontM)));   // 乗った脚は伸びる（届く高さまでで止める）
            Turn(hips, -9f * load * lead.Fwd / RkFrontM, up); Turn(hips, 4f * load, fwd); Turn(hips, 2f * load, right);
            Turn(spine, 6f * late + 2f * stamp, right); Turn(spine, -7f * late, fwd); Turn(spine, 6f * late * drag.Fwd / RkFrontM, up); Turn(chest, 5f * late, right); Turn(chest, 5f * late * drag.Fwd / RkFrontM, up);

            // どちらの脚も届く高さへ。足を前へ着く瞬間に腰がカクッと落ちないよう、届かなくなる手前から滑らかに沈む
            float Short(int k) => Vector3.Distance(_wpThigh[k].position, _wpAnkle[k]) - WpLegReach * (Vector3.Distance(_wpThigh[k].position, _wpShin[k].position) + Vector3.Distance(_wpShin[k].position, _wpFoot[k].position));
            float a = Short(0), b = Short(1), most = 0.5f * (a + b + Mathf.Sqrt((a - b) * (a - b) + RkSoftM * RkSoftM));
            hips.position -= up * (0.5f * (most + Mathf.Sqrt(most * most + RkSoftM * RkSoftM)) * load);
            for (int i = 0; i < 4; i++) for (int k = 0; k < 2; k++) { float far = Short(k); if (far > 0f) hips.position -= up * far; }
            for (int k = 0; k < 2; k++)
            {
                DuelIk.TwoBoneIk(_wpThigh[k], _wpShin[k], _wpFoot[k], _wpAnkle[k], 0f, _wpKneeDir[k] * 0.4f + fwd * 0.6f + right * (k == 1 ? 0.12f : -0.12f));
                _wpFoot[k].rotation = _wpFootRot[k]; if (_wpToe[k] != null) _wpToe[k].rotation = _wpToeRot[k];
            }

            // 腕は力を抜いて下ろし、足と逆へ少し振れる
            float sway = drag.Fwd / RkFrontM;
            RakeArm(true, (-up * 0.13f - right * 0.07f + fwd * (0.02f - 0.05f * sway)) * late);
            RakeArm(false, (right * 0.05f - fwd * (0.02f + 0.06f * sway)) * late);

            // 顔: ならしている所を見る
            var target = _wpFoot[1].position + fwd * 0.10f; var face = head.TransformDirection(_pitcher.HeadFwdLocal);
            var toTarget = Quaternion.FromToRotation(face, (target - head.position).normalized);
            neck.rotation = Quaternion.Slerp(Quaternion.identity, toTarget, 0.28f * look) * neck.rotation;
            head.rotation = Quaternion.Slerp(Quaternion.identity, toTarget, 0.38f * look) * head.rotation;
        }

        private void RakeArm(bool left, Vector3 move)
        {
            var an = _pitcher.Animator; var a = an.GetBoneTransform(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
            var b = an.GetBoneTransform(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm); var c = an.GetBoneTransform(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
            if (move.sqrMagnitude < 1e-8f) return;
            var keep = c.rotation; DuelIk.TwoBoneIk(a, b, c, c.position + move, 0f, b.position - (a.position + c.position) * 0.5f); c.rotation = keep;
        }
    }
}
