using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 打者の構えの形（design-18 §4.5-㊼）。どの選手がどの形かは <see cref="BatterStances"/> が決める（見た目だけの個性で、試合の結果には使わない）。
    ///
    /// <para>構えの収録（全員同じ1本）の上に、足・腰・背骨・手・バットを重ねて別の構えにする。バットを組んだ後・構え直すしぐさの前に呼ぶ＝
    /// しぐさは、その選手の構えから始まってそこへ戻る。</para>
    ///
    /// <para>足を上げてからトップへ入るまでに消える。前足のずらしは宙にある間に消すので、足は滑らない。
    /// トップの形とそこへの入り方も構えごとに違う（<c>DuelStageRig.BatterLoad.cs</c>）が、当たる瞬間の手とバットはどの構えでも同じ。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>構えの形の数字。向きと場所は（本塁側, 上, 投手側）で書く。左打者は鏡写しになる。</summary>
        internal struct StancePose
        {
            /// <summary>首から見た握りの場所[m]と、バットの先の向き。</summary>
            public Vector3 Grip, Bat;
            /// <summary>前足をずらす量[m]（本塁側が負＝開く）・つま先を投手へ向ける角度・かかとを上げる角度[度]。</summary>
            public Vector3 Foot; public float FootYaw, Heel;
            /// <summary>腰をずらす量[m]・骨盤と胸を投手へ開く角度・本塁側へ倒す角度[度]。</summary>
            public Vector3 Hips; public float PelvisYaw, ChestYaw, Lean;
            /// <summary>前と後ろのひじを向ける先。0なら収録のまま。前腕とバットが一直線に近いと、手がバットの周りをくるっと回る（30度は開ける）。</summary>
            public Vector3 ElbowL, ElbowR;
            /// <summary>構えている間、バットの先をゆっくり揺らす角度[度]。0なら揺らさない。</summary>
            public float Sway;
            /// <summary>前ひざを外（投手側）へ開く量。</summary>
            public float KneeOut;
        }

        private static Vector3 V(float plate, float up, float mound) => new(plate, up, mound);

        /// <summary>形ごとの数字（オーナーが見本から選んだもの・2026-12-30）。ふつうの構えは null。</summary>
        internal static StancePose? StancePoseOf(BatterStanceKind kind) => kind switch
        {
            BatterStanceKind.PointOverHead => new StancePose { Grip = V(0.25f, 0.15f, -0.22f), Bat = V(-0.10f, 0.45f, 0.88f), Hips = V(0f, 0.03f, 0f), ElbowL = V(0.6f, -0.7f, 0.4f), ElbowR = V(-0.2f, -0.1f, -0.9f) },
            BatterStanceKind.PointInFront => new StancePose { Grip = V(0.38f, -0.04f, -0.05f), Bat = V(-0.05f, 0.58f, 0.81f), Hips = V(0f, 0.04f, 0f), ElbowL = V(0.3f, -0.8f, 0.5f), ElbowR = V(0.1f, -0.7f, -0.7f) },
            BatterStanceKind.Open => new StancePose { Grip = V(0.35f, -0.04f, -0.26f), Bat = V(0.04f, 0.91f, -0.42f), Foot = V(-0.30f, 0f, 0.02f), FootYaw = 40f, PelvisYaw = 22f, ChestYaw = 14f, KneeOut = 0.5f, ElbowL = V(0.3f, -0.8f, 0.4f), ElbowR = V(0f, -0.5f, -0.85f) },
            BatterStanceKind.OnShoulder => new StancePose { Grip = V(0.30f, -0.09f, -0.05f), Bat = V(-0.90f, 0.20f, -0.30f), Hips = V(0f, 0.06f, 0f), ElbowL = V(0.05f, -1f, 0.10f), ElbowR = V(0.05f, -1f, -0.05f) },
            BatterStanceKind.Kannushi => new StancePose { Grip = V(0.43f, -0.22f, 0f), Bat = V(0.50f, 0.85f, 0.10f), Sway = 9f, Foot = V(-0.12f, 0f, -0.10f), FootYaw = 30f, Hips = V(0f, 0.08f, 0f), PelvisYaw = 14f, ChestYaw = 10f, Lean = -4f, ElbowL = V(0.2f, -0.8f, 0.5f), ElbowR = V(0.2f, -0.8f, -0.5f) },
            BatterStanceKind.HighHands => new StancePose { Grip = V(0.24f, 0.16f, -0.30f), Bat = V(0f, 0.97f, 0.22f), Hips = V(0f, 0.08f, 0f), ElbowL = V(0.6f, -0.7f, 0.4f), ElbowR = V(-0.3f, 0.3f, -0.9f) },
            BatterStanceKind.Crouch => new StancePose { Grip = V(0.27f, 0.02f, -0.30f), Bat = V(-0.40f, 0.65f, -0.70f), Foot = V(0f, 0f, 0.10f), Hips = V(-0.04f, -0.12f, -0.03f), Lean = 16f, ElbowL = V(-0.3f, -0.9f, 0.2f) },
            BatterStanceKind.Closed => new StancePose { Grip = V(0.25f, -0.03f, -0.34f), Bat = V(0f, 1f, -0.40f), Foot = V(0.16f, 0f, 0f), FootYaw = -10f, PelvisYaw = -12f, ChestYaw = -22f, ElbowL = V(0.9f, -0.4f, 0f) },
            BatterStanceKind.TipToe => new StancePose { Grip = V(0.35f, 0.06f, -0.26f), Bat = V(-0.25f, 0.90f, -0.50f), Foot = V(0f, 0f, -0.24f), Heel = 35f, Hips = V(0f, 0.05f, -0.06f), ElbowL = V(0.6f, -0.6f, 0.5f) },
            BatterStanceKind.KneesOut => new StancePose { Grip = V(0.42f, -0.10f, -0.08f), Bat = V(-0.05f, 0.90f, -0.42f), Foot = V(-0.24f, 0f, 0.06f), FootYaw = 55f, PelvisYaw = 30f, ChestYaw = 16f, KneeOut = 1.6f, Hips = V(0f, -0.07f, 0f) },
            _ => null,
        };

        /// <summary>かついだ打者が構え直すしぐさの間、バットを肩から離して持つ所と向き（かついだまま回すと、バットが頭と肩へ入る）。</summary>
        private static readonly Vector3 StanceOffShoulderGrip = V(0.35f, -0.06f, -0.20f), StanceOffShoulderBat = V(-0.10f, 0.90f, -0.42f);
        private const float StanceHabitInSec = 0.30f, StanceHabitOutSec = 0.45f;

        /// <summary>ゆらゆらの1往復の長さ[秒]と、手・腰の付いていく量[m]。</summary>
        private const float StanceSwaySeconds = 2.6f, StanceSwayHandM = 0.022f, StanceSwayHipM = 0.012f;

        /// <summary>バットをゆらゆら揺らす（神主打法。オーナー依頼 2026-12-30）。先が本塁側と体の側をゆっくり行き来し、手と腰は少し遅れて付いていく。前後にも回るので、行きと帰りで通り道が違う。</summary>
        private StancePose StanceSwaying(StancePose p)
        {
            if (p.Sway <= 0f) return p;
            float a = 2f * Mathf.PI * _bsSwayT / StanceSwaySeconds, side = Mathf.Sin(a), deep = Mathf.Cos(a), late = Mathf.Sin(a - 0.6f), size = p.Sway * (0.85f + 0.15f * Mathf.Sin(a * 0.37f));
            p.Bat = Quaternion.AngleAxis(-size * side, Vector3.forward) * Quaternion.AngleAxis(size * 0.6f * deep, Vector3.right) * p.Bat.normalized;
            p.Grip += new Vector3(StanceSwayHandM * late, 0.4f * StanceSwayHandM * Mathf.Cos(2f * a), 0.5f * StanceSwayHandM * Mathf.Cos(a - 0.6f));
            p.Hips += new Vector3(0f, -0.4f * StanceSwayHipM * (1f + Mathf.Cos(2f * a - 1f)), StanceSwayHipM * Mathf.Sin(a - 0.9f));
            return p;
        }

        /// <summary>構え直すしぐさの間だけ、形を少し変える。</summary>
        private StancePose StanceForHabit(StancePose p)
        {
            if (_bhKind == BatterHabitKind.None) return StanceSwaying(p);
            float all = BatterHabitSeconds(_bhKind), on = Ssr(0f, StanceHabitInSec, _bhT) * (1f - Ssr(all - StanceHabitOutSec, all, _bhT)) * _bhW;
            if (_stance == BatterStanceKind.OnShoulder) { p.Grip = Vector3.Lerp(p.Grip, StanceOffShoulderGrip, on); p.Bat = Vector3.Slerp(p.Bat.normalized, StanceOffShoulderBat.normalized, on); }
            p.Sway *= 1f - on; p = StanceSwaying(p);
            // 背すじを伸ばしたまま足を出すと、脚が届かず腰が急に下がる
            if (_bhKind == BatterHabitKind.DigIn && p.Hips.y > 0f) p.Hips.y *= 1f - on;
            return p;
        }

        /// <summary>構えの収録での、首から見た握りの場所の平均[m]。ここからの揺れを、形を変えても残す（<see cref="StanceSwayShare"/>）。</summary>
        private static readonly Vector3 StanceSwayCenter = new(0.35f, -0.04f, -0.26f);
        private const float StanceSwayShare = 0.6f;
        /// <summary>構えの形が消える区間と、前足のずらしが消える区間（足を上げ始めてから着く手前まで）[クリップ秒]。</summary>
        private const float StanceFadeFrom = 0.04f, StanceFadeTo = 0.50f, StanceFootFrom = 0.15f, StanceFootTo = 0.80f;
        /// <summary>効き具合が0から1まで変わる最短の時間[秒]。バントや死球へ急に切り替わっても跳ばせない。</summary>
        private const float StanceBlendSeconds = 0.18f;
        /// <summary>見逃し・空振りから戻るとき、体と手が構えの形へ入る区間（戻り始めてから[秒]）。すぐに重ねると、振り終わりの腕と混ざってひじが跳ぶ。</summary>
        private const float StanceReturnFrom = 0.16f, StanceReturnTo = 0.70f;

        private BatterStanceKind _stance; private StancePose? _stancePose; private float _bsBody, _bsLead, _bsReturnT = -1f, _bsSwayT;   // _bsReturnT=構えへ戻り始めてからの時間（負=戻っていない）

        /// <summary>いまの打者の構え。打席の頭で画面側が入れる。</summary>
        public BatterStanceKind Stance { get => _stance; set { _stance = value; _stancePose = StancePoseOf(value); Load = BatterStances.LoadOf(value); } }

        /// <summary>試作・見比べ用: 数字を直に入れる（<see cref="Stance"/> を入れ直すまで）。</summary>
        internal void SetStancePoseForTest(StancePose? pose) => _stancePose = pose;
        /// <summary>検査用: 構えの形の効き具合（0..1）。</summary>
        internal float StanceWeightForTest => _bsBody;

        /// <summary>構えの形の効き具合の行き先（体, 前足）と、途中をなめらかにつなぐか。</summary>
        private (float Body, float Lead, bool Ease) StanceTarget(bool fresh)
        {
            bool fading = _batter.FadeRemaining > 0f && _batter.FadeDuration > 1e-4f;
            if (_batter.Clip != _batter.IdleClip || (fresh && !fading)) _bsReturnT = -1f;
            if (_batterBunting || TimeoutSceneActive || (_hbOn && _hbStage >= 1)) return (0f, 0f, fading);
            if (BatterOnOwnIdle && _batter.Clip == _batter.IdleClip)
            {
                bool back = fading && (_batter.FadeFromClip == _swingMissClip || BuntReturning); if (back && _bsReturnT < 0f) _bsReturnT = 0f;
                float lead = back ? 1f - Smooth(Mathf.Clamp01(_batter.FadeRemaining / _batter.FadeDuration)) : 1f;
                if (_bsReturnT >= StanceReturnTo) _bsReturnT = -1f;
                return _bsReturnT >= 0f ? (Ssr(StanceReturnFrom, StanceReturnTo, _bsReturnT), lead, true) : (1f, 1f, fading);
            }
            if (_batter.Clip != _swingMissClip) return (0f, 0f, fading);
            float t = _batter.Time; return (1f - Ssr(StanceFadeFrom, StanceFadeTo, t), 1f - Ssr(StanceFootFrom, StanceFootTo, t), true);
        }

        /// <summary>骨を書き直したコマでだけ重ねる。<paramref name="fresh"/> は、頭出しやフェードの開始で骨を書き直した直後（時計は進めない）。</summary>
        private void PoseBatterStance(bool fresh = false)
        {
            if (_batter?.Animator == null || !_batter.Go.activeSelf || (!fresh && !_batter.PoseAdvanced)) { _loadShift = Vector3.zero; return; }
            CarryHandsWithLoad();
            float dt = fresh ? 0f : _lastQuantumSteps / (float)PoseFps; _bsSwayT += dt; if (_bsReturnT >= 0f) _bsReturnT += dt;
            var (body, lead, ease) = StanceTarget(fresh); float step = ease ? dt / StanceBlendSeconds : 1f;
            _bsBody = Mathf.MoveTowards(_bsBody, body, step); _bsLead = Mathf.MoveTowards(_bsLead, lead, step);
            if (_stancePose == null || _bat == null || !_bat.activeSelf || _standingPreview || (_bsBody <= 0.001f && _bsLead <= 0.001f)) return;
            // 左打者は鏡を外した空間で組み、バットだけ写し戻す（PoseBatterHabit と同じ）
            var node = _batter.Mirrored ? _batter.MirrorNode : null; var plain = Matrix4x4.identity; var scale = Vector3.one;
            if (node != null) { var seen = node.localToWorldMatrix; scale = node.localScale; node.localScale = Vector3.one; plain = node.localToWorldMatrix * seen.inverse; }
            Vector3 center = plain.MultiplyPoint3x4(_bat.transform.position), axis = plain.MultiplyVector(_bat.transform.up).normalized;
            try { StanceBody(StanceForHabit(_stancePose.Value), ref center, ref axis, _bsBody, _bsLead); }
            finally { if (node != null) node.localScale = scale; }
            var back = plain.inverse; axis = back.MultiplyVector(axis).normalized;
            _bat.transform.SetPositionAndRotation(back.MultiplyPoint3x4(center), Quaternion.FromToRotation(Vector3.up, axis));
        }

        private void StanceBody(in StancePose p, ref Vector3 center, ref Vector3 axis, float w, float wf)
        {
            var an = _batter.Animator; Transform B(HumanBodyBones b) => an.GetBoneTransform(b);
            Transform hips = B(HumanBodyBones.Hips), spine = B(HumanBodyBones.Spine), chest = B(HumanBodyBones.Chest), neck = B(HumanBodyBones.Neck), head = B(HumanBodyBones.Head);
            var root = _root.transform; float side = -Mathf.Sign(root.InverseTransformPoint(_batter.Go.transform.position).x);   // 鏡を外した空間では、左打者も右打席に立っている
            Vector3 up = Vector3.up, plate = root.right * side, mound = root.forward; Vector3 W(Vector3 v) => plate * v.x + up * v.y + mound * v.z;
            for (int k = 0; k < 2; k++)
            {
                _bsThigh[k] = B(k == 0 ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg); _bsShin[k] = B(k == 0 ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg);
                _bsFoot[k] = B(k == 0 ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot); _bsAnkle[k] = _bsFoot[k].position; _bsFootRot[k] = _bsFoot[k].rotation; _bsKnee[k] = (_bsShin[k].position - _bsThigh[k].position).normalized;
                _bsUpper[k] = B(k == 0 ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm); _bsFore[k] = B(k == 0 ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm); _bsHand[k] = B(k == 0 ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
            }
            void Turn(Transform b, float deg, Vector3 about) { if (b != null && Mathf.Abs(deg) > 0.01f) b.rotation = Quaternion.AngleAxis(deg, about) * b.rotation; }
            float half = Mathf.Max(0.1f, _cal.BatLengthM) * 0.5f; var axis0 = axis; var grip0 = center - axis0 * (half - BhGripUpM);
            Vector3 neck0 = neck.position, fwd = Vector3.Cross(up, plate); Quaternion neckRot = neck.rotation, headRot = head.rotation;
            var sway = grip0 - neck0 - W(StanceSwayCenter); Vector3 wristL = _bsHand[0].position - grip0, wristR = _bsHand[1].position - grip0;

            // 前足: つま先を支点に、向きとかかとを変える。後ろの足は動かさない（足を上げる間、そこに留まる軸足）
            var toe = B(HumanBodyBones.LeftToes); var tp = toe != null ? toe.position : _bsAnkle[0];
            var q = Quaternion.AngleAxis(p.Heel * wf, fwd) * Quaternion.AngleAxis(-p.FootYaw * wf * side, up);
            _bsAnkle[0] = tp + W(p.Foot) * wf + q * (_bsAnkle[0] - tp); _bsFootRot[0] = q * _bsFootRot[0];

            // 腰と背骨。脚が届く高さまで腰を下げてから、足を行き先へ
            hips.position += W(p.Hips) * w;
            Turn(hips, -p.PelvisYaw * w * side, up); Turn(spine, -p.ChestYaw * 0.5f * w * side, up); Turn(chest, -p.ChestYaw * 0.5f * w * side, up);
            Turn(hips, p.Lean * 0.30f * w, fwd); Turn(spine, p.Lean * 0.40f * w, fwd); Turn(chest, p.Lean * 0.30f * w, fwd);
            float Short(int k) => Vector3.Distance(_bsThigh[k].position, _bsAnkle[k]) - 0.996f * (Vector3.Distance(_bsThigh[k].position, _bsShin[k].position) + Vector3.Distance(_bsShin[k].position, _bsFoot[k].position));
            for (int i = 0; i < 4; i++) for (int k = 0; k < 2; k++) { float far = Short(k); if (far > 0f) hips.position -= up * far; }
            for (int k = 0; k < 2; k++)
            {
                var pole = Vector3.Slerp(_bsKnee[k], (_bsKnee[k] * 0.6f + plate * 0.4f).normalized, Mathf.Max(w, wf)); if (k == 0 && p.KneeOut > 0f) pole = Vector3.Slerp(pole, (pole + mound * p.KneeOut).normalized, Mathf.Max(w, wf));
                DuelIk.TwoBoneIk(_bsThigh[k], _bsShin[k], _bsFoot[k], _bsAnkle[k], 0f, pole); _bsFoot[k].rotation = _bsFootRot[k];
            }
            // 顔は投手を見たまま
            neck.rotation = Quaternion.Slerp(neck.rotation, neckRot, 0.6f); head.rotation = headRot;

            // バットと腕。途中は真上を回す（まっすぐつなぐと、先が頭を通る）
            Vector3 to = W(p.Bat).normalized, over = Vector3.Slerp(Vector3.Slerp(axis0, to, 0.5f), up, 0.8f).normalized;
            axis = Vector3.Slerp(Vector3.Slerp(axis0, over, w), Vector3.Slerp(over, to, w), w).normalized;
            var grip = Vector3.Lerp(grip0 + (neck.position - neck0), neck.position + W(p.Grip) + sway * StanceSwayShare, w) + plate * (StanceArcM * 4f * w * (1f - w));
            center = grip + axis * (half - BhGripUpM); var roll = Quaternion.FromToRotation(axis0, axis);
            for (int k = 0; k < 2; k++)
            {
                var on = grip + axis * (k == 0 ? -0.04f : 0.04f); on -= (on - _bsUpper[k].position).normalized * 0.07f;   // 手首は、こぶしより肩に近い
                var goal = Vector3.Lerp(grip + roll * (k == 0 ? wristL : wristR), on, w); var elbow = (_bsFore[k].position - _bsUpper[k].position).normalized;
                var aim = k == 0 ? p.ElbowL : p.ElbowR; if (aim.sqrMagnitude > 0f) elbow = Vector3.Slerp(elbow, W(aim).normalized, w);
                DuelIk.TwoBoneIk(_bsUpper[k], _bsFore[k], _bsHand[k], goal, 0f, elbow);
            }
        }

        /// <summary>構えとトップを行き来する途中で、握りを頭から離す量[m]。</summary>
        private const float StanceArcM = 0.07f;

        private readonly Transform[] _bsThigh = new Transform[2], _bsShin = new Transform[2], _bsFoot = new Transform[2], _bsUpper = new Transform[2], _bsFore = new Transform[2], _bsHand = new Transform[2];
        private readonly Vector3[] _bsAnkle = new Vector3[2], _bsKnee = new Vector3[2];
        private readonly Quaternion[] _bsFootRot = new Quaternion[2];
    }
}
