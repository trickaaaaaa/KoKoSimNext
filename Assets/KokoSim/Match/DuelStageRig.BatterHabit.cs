using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 打者が構え直すしぐさ（design-18 §4.5-㊸）。構えの収録の上に、バット・腰・脚・背骨・頭を重ねる。
    ///
    /// <para>バットを組んだ後・両手を握り直す前（<see cref="ApplyBatGrip"/> の手前）に呼ぶ＝バットの行き先を決めて腕を寄せておけば、握りは後から組み直される。
    /// 足は着いた場所に留める。足を上げ始めたら（打撃の収録へ移ったら）すぐ消す＝打つ動きには触らない。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        private const float BhGripUpM = 0.11f;      // 両手の真ん中の、グリップエンドからの高さ[m]
        private const float BhStopSeconds = 0.20f;  // 途中でやめるときに消す時間[秒]

        private readonly BatterHabitPlan _bhPlan = new();
        private BatterHabitKind _bhKind;
        private float _bhT, _bhW, _bhSize = 1f;
        private bool _bhHeld, _bhAtStance;   // 始まりの形で待っているか・前のコマで構えていたか

        /// <summary>いまの打者を伝える（しぐさの種類は名前から決まる）。</summary>
        public void SetBatterHabit(string batterName, ulong gameSeed) => _bhPlan.SetBatter(batterName, gameSeed);

        /// <summary>打席の頭で、たまに構え直す。左右を当て直した後に、打席につき1回だけ呼ぶ。動き出すのは <see cref="RunBatterHabit"/> から（帯などに隠れている間は始めない）。</summary>
        public void PrepareBatterHabit()
        {
            if (!Available || !_bhPlan.DrawAtHead() || !BatterAtStance) return;
            StartBatterHabit(_bhPlan.Kind, _bhPlan.NextSize()); _bhHeld = true;
        }

        /// <summary>しぐさを進め始める（毎コマ呼んでよい）。</summary>
        public void RunBatterHabit() => _bhHeld = false;

        /// <summary>しぐさをやめて構えへ戻す（高速試合モード）。</summary>
        public void StopBatterHabit() => _bhKind = BatterHabitKind.None;

        private bool BatterAtStance => _batter != null && _batter.Go.activeSelf && BatterOnOwnIdle && _batter.Clip == _batter.IdleClip && !_batterBunting && !_hbOn && !TimeoutSceneActive;

        internal static float BatterHabitSeconds(BatterHabitKind k) => k switch { BatterHabitKind.Waggle => 1.55f, BatterHabitKind.DigIn => 2.30f, BatterHabitKind.PlateTap => 2.15f, _ => 0f };

        internal void StartBatterHabit(BatterHabitKind kind, float size = 1f) { _bhKind = kind; _bhT = 0f; _bhW = 1f; _bhSize = size; _bhHeld = false; }

        private void AdvanceBatterHabit(float dt)
        {
            bool on = BatterAtStance, settled = on && _batter.FadeRemaining <= 0f;
            // 見逃しやファウルのあと構えに戻った所。次の足上げに間に合うときだけ
            if (settled && !_bhAtStance && _bhKind == BatterHabitKind.None && _preLoadCountdown > BatterHabitSeconds(BatterHabitKind.Waggle) + 0.1f && _bhPlan.DrawBetweenPitches())
                StartBatterHabit(_bhPlan.Kind, _bhPlan.NextSize());
            _bhAtStance = settled;
            if (_bhKind == BatterHabitKind.None) return;
            if (!_bhHeld || !on) _bhT += dt; _bhW = Mathf.MoveTowards(_bhW, on ? 1f : 0f, dt / BhStopSeconds);
            if (_bhT >= BatterHabitSeconds(_bhKind) || _bhW <= 0f) _bhKind = BatterHabitKind.None;
        }

        private void PoseBatterHabit()
        {
            if (_bhKind == BatterHabitKind.None || _bat == null || !_bat.activeSelf || _batter?.Animator == null || !_batter.PoseAdvanced || _standingPreview) return;
            // 左打者は鏡を外した空間で組み、バットだけ写し戻す
            var node = _batter.Mirrored ? _batter.MirrorNode : null; var plain = Matrix4x4.identity; var scale = Vector3.one;
            if (node != null) { var seen = node.localToWorldMatrix; scale = node.localScale; node.localScale = Vector3.one; plain = node.localToWorldMatrix * seen.inverse; }
            Vector3 center = plain.MultiplyPoint3x4(_bat.transform.position), axis = plain.MultiplyVector(_bat.transform.up).normalized;
            try { BatterHabitBody(ref center, ref axis, _bhW * _bhW * (3f - 2f * _bhW)); }
            finally { if (node != null) node.localScale = scale; }
            var back = plain.inverse; axis = back.MultiplyVector(axis).normalized;
            _bat.transform.SetPositionAndRotation(back.MultiplyPoint3x4(center), Quaternion.FromToRotation(Vector3.up, axis));
        }

        private void BatterHabitBody(ref Vector3 center, ref Vector3 axis, float w)
        {
            var an = _batter.Animator; Transform B(HumanBodyBones b) => an.GetBoneTransform(b);
            Transform hips = B(HumanBodyBones.Hips), spine = B(HumanBodyBones.Spine), chest = B(HumanBodyBones.Chest), neck = B(HumanBodyBones.Neck), head = B(HumanBodyBones.Head);
            var root = _root.transform; float side = -Mathf.Sign(root.InverseTransformPoint(_batter.Go.transform.position).x);
            Vector3 up = Vector3.up, plate = root.right * side, mound = root.forward, home = root.position;   // 鏡を外した空間では、左打者も右打席に立っている
            for (int k = 0; k < 2; k++)
            {
                _bhThigh[k] = B(k == 0 ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg); _bhShin[k] = B(k == 0 ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg);
                _bhFoot[k] = B(k == 0 ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot); _bhAnkle[k] = _bhFoot[k].position; _bhFootRot[k] = _bhFoot[k].rotation; _bhKnee[k] = (_bhShin[k].position - _bhThigh[k].position).normalized;
                _bhUpper[k] = B(k == 0 ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm); _bhFore[k] = B(k == 0 ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm); _bhHand[k] = B(k == 0 ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
            }
            void Turn(Transform b, float deg, Vector3 about) { if (b != null && Mathf.Abs(deg) > 0.01f) b.rotation = Quaternion.AngleAxis(deg, about) * b.rotation; }

            float t = _bhT, half = Mathf.Max(0.1f, _cal.BatLengthM) * 0.5f, z = _bhSize; var axis0 = axis; var grip0 = center - axis0 * (half - BhGripUpM);
            var wrist0 = new[] { _bhHand[0].position - grip0, _bhHand[1].position - grip0 };
            Vector3 grip = grip0, shift = Vector3.zero, look = Vector3.zero; float lean = 0f, turn = 0f, lookW = 0f, hang = 0f;   // hang=腕を下ろしてバットに添える度合い（0=構えの腕のまま）
            var toe = B(HumanBodyBones.RightToes);

            if (_bhKind == BatterHabitKind.Waggle)
            {
                // 手首で先を小さく2回まわす。体は先の動きに少し遅れて揺れる
                float e = Ssr(0f, 0.30f, t) * (1f - Ssr(1.12f, 1.50f, t)) * z, a = 2f * Mathf.PI * (t - 0.05f) / 0.66f, b = a - 0.7f;
                axis = (axis0 + mound * (e * (0.12f + 0.18f * Mathf.Sin(a))) + plate * (0.25f * e * Mathf.Cos(a))).normalized;   // 投手側へ少し寄せて回す（捕手側へ倒すと前腕と一直線になり、手がバットの周りをくるっと回る）
                grip += (-mound * (0.014f * Mathf.Sin(a)) - plate * (0.010f * Mathf.Cos(a)) + up * (0.008f * Mathf.Sin(b))) * e;
                shift = mound * (0.016f * e * Mathf.Sin(b)) - up * (0.010f * e * (0.5f - 0.5f * Mathf.Cos(b)));
            }
            else if (_bhKind == BatterHabitKind.DigIn && toe != null)
            {
                // 投手側の足に乗り、バットを下ろして足元を見る → 2回かく → かかとをぐりぐり → 構えへ
                float on = Ssr(0f, 0.30f, t) * (1f - Ssr(1.62f, 2.02f, t)), late = Ssr(0.06f, 0.38f, t) * (1f - Ssr(1.68f, 2.15f, t));
                float f = 0f, u = 0f, heel = 0f;
                for (int i = 0; i < 2; i++)
                {
                    float s = 0.26f + 0.44f * i, swing = Ssr(s, s + 0.17f, t), drag = Ssr(s + 0.17f, s + 0.41f, t);
                    f = Mathf.Lerp(Mathf.Lerp(f, 0.13f * z, swing), -0.13f * z, drag); u += 0.05f * WpBump(s, s + 0.20f, t); heel = Mathf.Lerp(Mathf.Lerp(heel, 4f, swing), 22f, drag) + 10f * WpBump(s, s + 0.17f, t);
                }
                float plant = Ssr(1.14f, 1.34f, t); f = Mathf.Lerp(f, 0f, plant); heel = Mathf.Lerp(heel, 12f, plant) * (1f - Ssr(1.62f, 1.82f, t)); u += 0.03f * WpBump(1.12f, 1.34f, t);
                float twist = 15f * Mathf.Sin(2f * Mathf.PI * (t - 1.30f) / 0.32f) * Ssr(1.30f, 1.38f, t) * (1f - Ssr(1.60f, 1.70f, t));
                var q = Quaternion.AngleAxis(twist, up) * Quaternion.AngleAxis(heel, Vector3.Cross(up, plate)); var tp = toe.position;
                _bhAnkle[1] = tp + plate * f + up * u + q * (_bhAnkle[1] - tp); _bhFootRot[1] = q * _bhFootRot[1];
                float over = Vector3.Dot(_bhAnkle[0] - hips.position, mound);
                shift = mound * (over * 0.55f * on) - up * (0.012f * on + 0.018f * WpBump(1.70f, 2.20f, t)); lean = 5f * late; look = plate * 0.66f + mound * 0.34f - up * 0.62f; lookW = late;
                // 両手をお腹の前へ下ろし、バットを本塁の側へ寝かせる（オーナー決定 2026-12-29）。捕手の側へ寝かせると、試合の画面では体に隠れて先だけがヘルメットの上に出る。かくのに合わせて少し揺れる
                float down = Ssr(0.02f, 0.52f, t) * (1f - Ssr(1.56f, 2.20f, t));   // 足より少しゆっくり
                axis = Vector3.Slerp(axis0, (up * 0.42f + plate * 0.66f - mound * 0.34f).normalized, down).normalized; hang = 0.85f * down;
                grip += (-up * 0.30f - plate * 0.06f + mound * 0.05f + plate * (0.10f * f) - up * (0.015f * WpBump(1.14f, 1.45f, t))) * down;
            }
            else if (_bhKind == BatterHabitKind.PlateTap)
            {
                // 先を本塁に2回当て、投手のほうへ回して担ぐ
                float raise = Ssr(0.86f, 1.66f, t), low = 1f - Ssr(0.80f, 1.45f, t), lift = t < 0.24f ? 1f - (t / 0.24f) * (t / 0.24f) : WpBump(0.26f, 0.60f, t);
                var tip = home - plate * 0.15f + mound * 0.02f + up * (0.035f + 0.10f * lift * z);
                var d = (-plate * 0.66f + up * 0.75f - mound * 0.10f).normalized; var gripLow = tip + d * (half * 2f - BhGripUpM);
                var mid = (mound * 0.72f + up * 0.55f + plate * 0.30f).normalized; var gripMid = Vector3.Lerp(gripLow, grip0, 0.55f) + plate * 0.14f + mound * 0.05f;
                axis = Vector3.Slerp(Vector3.Slerp(-d, mid, raise), Vector3.Slerp(mid, axis0, raise), raise).normalized;
                grip = Vector3.Lerp(Vector3.Lerp(gripLow, gripMid, raise), Vector3.Lerp(gripMid, grip0, raise), raise);
                shift = -up * (0.065f * low + 0.022f * WpBump(1.55f, 2.10f, t)) - plate * (0.05f * low); lean = 29f * low; look = plate * 0.66f + mound * 0.36f - up * 0.80f; lookW = (1f - Ssr(0.72f, 1.15f, t));
                float high = Mathf.Clamp01((grip0.y - neck.position.y) / 0.10f); hang = 1f - Ssr(Mathf.Lerp(0.70f, 0.35f, high), Mathf.Lerp(1f, 0.90f, high), raise);   // 手を高く構える打者は、腕が上がり切る前にひじを構えの向きへ返す（後からだと、ひじが裏返る）
            }

            // 腰と背骨。前かがみは本塁の側へ
            hips.position += shift * w; var fwd = Vector3.Cross(up, plate);
            Turn(hips, lean * 0.30f * w, fwd); Turn(spine, lean * 0.40f * w, fwd); Turn(chest, lean * 0.30f * w, fwd); Turn(chest, turn * w, up);
            // 脚: 届く高さまで腰を下げてから、足を行き先へ
            float Short(int k) => Vector3.Distance(_bhThigh[k].position, _bhAnkle[k]) - 0.996f * (Vector3.Distance(_bhThigh[k].position, _bhShin[k].position) + Vector3.Distance(_bhShin[k].position, _bhFoot[k].position));
            for (int i = 0; i < 4; i++) for (int k = 0; k < 2; k++) { float far = Short(k); if (far > 0f) hips.position -= up * far; }
            float all = BatterHabitSeconds(_bhKind), kneeW = w * Ssr(0f, 0.25f, t) * (1f - Ssr(all - 0.30f, all, t));   // ひざの向きも少しずつ変える（始まりと終わりの1コマで、ひざが7〜10cm跳ぶ）
            for (int k = 0; k < 2; k++) { DuelIk.TwoBoneIk(_bhThigh[k], _bhShin[k], _bhFoot[k], _bhAnkle[k], 0f, Vector3.Slerp(_bhKnee[k], (_bhKnee[k] * 0.6f + plate * 0.4f).normalized, kneeW)); _bhFoot[k].rotation = _bhFootRot[k]; }
            // 顔: 足元や本塁を見るときは、体の正面（本塁の側）へ向けてから下げる。投手のほうを向いたまま深くうつむくと、画面にはヘルメットの
            // てっぺんだけが映り、顔がヘルメットに見える（オーナー指摘 2026-12-29）
            if (lookW > 0.001f)
            {
                var to = Quaternion.FromToRotation(head.TransformDirection(_batter.HeadFwdLocal), look.normalized);
                neck.rotation = Quaternion.Slerp(Quaternion.identity, to, 0.4f * lookW * w) * neck.rotation; head.rotation = Quaternion.Slerp(Quaternion.identity, to, 0.6f * lookW * w) * head.rotation;
            }

            // バットと腕
            axis = Vector3.Slerp(axis0, axis, w).normalized; grip = Vector3.Lerp(grip0, grip, w); center = grip + axis * (half - BhGripUpM); hang *= w;
            var roll = Quaternion.FromToRotation(axis0, axis);
            for (int k = 0; k < 2; k++)
            {
                var on = grip + axis * (k == 0 ? -0.04f : 0.04f); on -= (on - _bhUpper[k].position).normalized * 0.07f;   // 手首は、こぶしより肩に近い
                var goal = Vector3.Lerp(grip + (hang > 0.999f ? Vector3.zero : roll * wrist0[k]), on, hang);
                var elbow = (_bhFore[k].position - _bhUpper[k].position).normalized; var down = (-up * 0.35f - plate * 0.35f + mound * (k == 0 ? 0.8f : -0.8f)).normalized;
                DuelIk.TwoBoneIk(_bhUpper[k], _bhFore[k], _bhHand[k], goal, 0f, Vector3.Slerp(elbow, down, hang));
            }
        }

        // ── 構えの繰り返しの継ぎ目 ──
        // 構えの収録は頭と終わりの形が違い、頭へ戻すだけだと約1.7秒ごとにバットの先が1コマで16cm跳んでいた。
        private const float SeamSeconds = 0.45f;
        private float _seamT = -1f;
        /// <summary>見比べ・検査用: 継ぎ目をつながない。</summary>
        internal static bool IdleSeamOff;
        private Quaternion[] _seamPose, _seamLast; private Vector3 _seamHips, _seamHipsLast, _seamBatP, _seamBatPLast; private Quaternion _seamHipsR, _seamHipsRLast, _seamBatR, _seamBatRLast; private bool _seamHave;

        /// <summary>継ぎ目を越えたら、最後に描いた形から0.45秒かけて新しい繰り返しへ移す。バットを組んだ後・しぐさを重ねる前に呼ぶ。</summary>
        private void SmoothIdleSeam()
        {
            if (_batter?.Animator == null || _bat == null || !_batter.PoseAdvanced || !_batter.Go.activeSelf || _standingPreview) return;
            bool idle = _batter.Clip == _batter.IdleClip && !_batterBunting;
            if (!idle && _batter.Clip != _swingMissClip) { _seamT = -1f; _seamHave = false; return; }
            var an = _batter.Animator; var root = _root.transform; var hips = an.GetBoneTransform(HumanBodyBones.Hips); var back = Quaternion.Inverse(root.rotation);
            _seamPose ??= new Quaternion[(int)HumanBodyBones.LastBone]; _seamLast ??= new Quaternion[(int)HumanBodyBones.LastBone];
            if (_seamT >= 0f && _seamHave && !IdleSeamOff)
            {
                if (_seamT == 0f) { System.Array.Copy(_seamLast, _seamPose, _seamPose.Length); _seamHips = _seamHipsLast; _seamHipsR = _seamHipsRLast; _seamBatP = _seamBatPLast; _seamBatR = _seamBatRLast; }
                _seamT += _lastQuantumSteps / PoseFps; float k = 1f - Smooth(Mathf.Clamp01(_seamT / SeamSeconds));
                var turned = Quaternion.Slerp(hips.rotation, root.rotation * _seamHipsR, k);
                for (int i = 0; i < _seamPose.Length; i++) { var b = an.GetBoneTransform((HumanBodyBones)i); if (b != null) b.localRotation = Quaternion.Slerp(b.localRotation, _seamPose[i], k); }
                hips.rotation = turned; hips.position = Vector3.Lerp(hips.position, root.TransformPoint(_seamHips), k);
                _bat.transform.SetPositionAndRotation(Vector3.Lerp(_bat.transform.position, root.TransformPoint(_seamBatP), k), Quaternion.Slerp(_bat.transform.rotation, root.rotation * _seamBatR, k));
                if (_seamT >= SeamSeconds) _seamT = -1f;
            }
            if (!idle) { _seamHave &= _seamT >= 0f; return; }
            for (int i = 0; i < _seamLast.Length; i++) { var b = an.GetBoneTransform((HumanBodyBones)i); if (b != null) _seamLast[i] = b.localRotation; }
            _seamHipsLast = root.InverseTransformPoint(hips.position); _seamHipsRLast = back * hips.rotation; _seamBatPLast = root.InverseTransformPoint(_bat.transform.position); _seamBatRLast = back * _bat.transform.rotation; _seamHave = true;
        }

        internal Transform BatterRootForTest => _root.transform;
        internal BatterHabitKind BatterHabitForTest => _bhKind;
        internal bool BatterIdlingForTest => _batter.Clip == _batter.IdleClip;
        /// <summary>検査用: 顔の向き（ステージの座標。投手の側が +z）。</summary>
        internal Vector3 BatterFaceForTest => _root.transform.InverseTransformDirection(_batter.Animator.GetBoneTransform(HumanBodyBones.Head).TransformDirection(_batter.HeadFwdLocal)).normalized;

        private readonly Transform[] _bhThigh = new Transform[2], _bhShin = new Transform[2], _bhFoot = new Transform[2], _bhUpper = new Transform[2], _bhFore = new Transform[2], _bhHand = new Transform[2];
        private readonly Vector3[] _bhAnkle = new Vector3[2], _bhKnee = new Vector3[2];
        private readonly Quaternion[] _bhFootRot = new Quaternion[2];
    }
}
