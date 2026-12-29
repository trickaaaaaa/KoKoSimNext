using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// セットで待つ投手の、投げる前の「ゆらっ」。待ちは収録の0秒で完全に止まっている（投げ終えて約1.5秒でセットへ戻り、次の足上げまで約0.8秒。
    /// 打席の頭と采配を待つ間はもっと長い）ので、その上から腰・脚・背骨・腕・頭を動かす。投球の時計・フォーム・球の行方には触らない。
    ///
    /// <para>足は着いた場所に留める。動き出しは 腰 → 背骨 → 腕 → 頭 の順に遅らせる（いっせいに動くと人形に見える）。顔は捕手を
    /// 見たまま。どの投手がどの球で見せるかは <see cref="PitcherSwayPlan"/>。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>1回のゆらっの長さ[秒]。次の足上げまでの残りが分かっている球では、その間に収まるよう縮める。</summary>
        private const float SwSeconds = 0.95f;
        private const float SwSpineLag = 0.05f, SwArmLag = 0.09f, SwHeadLag = 0.12f;
        private const float SwLegReach = 0.996f;

        private readonly PitcherSwayPlan _swPlan = new();
        /// <summary>セットに入ってからの秒・効き・足上げまでの長さ（0＝不明）。</summary>
        private float _swT = -1f, _swW, _swSpan;
        /// <summary>この回のゆらっ: 始まり（∞＝出さない）・長さ・大きさ。</summary>
        private float _swFrom = float.PositiveInfinity, _swLength = SwSeconds, _swSize = 1f;

        /// <summary>いま投げる投手を伝える（癖の種類と出やすさは名前から決まる）。</summary>
        public void SetPitcherHabit(string pitcherName, ulong gameSeed) => _swPlan.SetPitcher(pitcherName, gameSeed);

        private readonly Transform[] _swThigh = new Transform[2], _swShin = new Transform[2], _swFoot = new Transform[2], _swToe = new Transform[2];

        private struct SwayPose
        {
            /// <summary>腰の沈み・本塁の側への寄り・胸の向く側への寄り[m]。</summary>
            public float Sink, Home, Chest;
            /// <summary>上体の前傾（胸の向く側へ）・本塁側への傾き・ひねり（本塁側へ）[度]。</summary>
            public float Lean, Roll, Turn;
            /// <summary>両手の上げ下げ・前への出し入れ[m]と、うなずき[度]。</summary>
            public float HandsUp, HandsOut, Nod;
        }

        private bool PitcherSwaying => _swW > 0f && _swT >= 0f && _swPlan.Kind != PitcherSwayKind.None;

        /// <summary>時計を進める（Tick の頭で毎フレーム）。セットにいる間だけ効かせ、足上げへ入ったら 0.25秒で消す。</summary>
        private void AdvancePitcherSway(float dt)
        {
            bool on = PitcherAtSet && !_wpOn && !_hbOn && !_pwOn && !TimeoutSceneActive;
            if (on)
            {
                if (_swT < 0f || _swW <= 0f)
                {
                    _swT = 0f; _swSpan = _cutCountdown > 0f ? _cutCountdown : 0f;
                    bool sway = _swPlan.Draw(); StartSway(sway && !_wpRake ? 0f : float.PositiveInfinity);   // マウンドをならした直後は続けて出さない
                    _wpRake = false;
                }
                else _swT += dt;
                // 次の球がいつか分からない間（打席の頭・采配を待つ間）は、ときどき出す。遅れて動く腕と頭の余韻が消えてから次を決める
                if (_swSpan <= 0f && (float.IsPositiveInfinity(_swFrom) || _swT > _swFrom + 1.5f * _swLength)) StartSway(_swT + _swPlan.NextWaitSeconds());
                _swW = Mathf.MoveTowards(_swW, 1f, dt / 0.12f);
            }
            else if (_swT >= 0f)
            {
                _swT += dt;
                _swW = Mathf.MoveTowards(_swW, 0f, dt / CrossfadeSeconds);
                if (_swW <= 0f) _swT = -1f;
            }
        }

        private void StartSway(float from)
        {
            _swFrom = from; _swSize = _swPlan.NextSize();
            _swLength = SwSeconds * _swPlan.NextLength(); if (_swSpan > 0f) _swLength = Mathf.Min(_swLength, Mathf.Max(0.5f, _swSpan));
        }

        private static float SwHump(float a, float b, float c, float d, float t) => Ssr(a, b, t) * (1f - Ssr(c, d, t));

        /// <summary>1回のゆらっの t 秒目の形（0〜<see cref="SwSeconds"/>）。</summary>
        private static SwayPose SwayAt(PitcherSwayKind kind, float t)
        {
            var p = new SwayPose();
            float ts = t - SwSpineLag, ta = t - SwArmLag, th = t - SwHeadLag;
            if (kind == PitcherSwayKind.KneeDip)   // ひざを一度緩めて沈み、伸びて構え直す
            {
                p.Sink = 0.062f * SwHump(0f, 0.32f, 0.38f, 0.76f, t) - 0.008f * WpBump(0.66f, 1.02f, t);
                p.Lean = 6f * SwHump(0f, 0.32f, 0.38f, 0.76f, ts) - 1.5f * WpBump(0.66f, 1.02f, ts);
                p.HandsUp = -0.030f * SwHump(0f, 0.34f, 0.40f, 0.78f, ta) + 0.014f * WpBump(0.62f, 1.0f, ta);
                p.Nod = 3f * SwHump(0f, 0.34f, 0.40f, 0.78f, th);
            }
            else if (kind == PitcherSwayKind.Rock)   // 前の足へ寄り、軸足へ戻る
            {
                float K(float x) => Ssr(0f, 0.30f, x) - 1.9f * Ssr(0.30f, 0.70f, x) + 0.9f * Ssr(0.70f, 1.02f, x);
                float k = K(t), ks = K(ts), ka = K(ta);
                p.Home = 0.055f * k; p.Chest = 0.030f * k; p.Sink = 0.022f * Mathf.Abs(k);
                p.Roll = -3.5f * ks; p.Turn = 9f * ks; p.Lean = 2.5f * ks;
                p.HandsUp = 0.022f * ka; p.HandsOut = 0.030f * ka;
            }
            else if (kind == PitcherSwayKind.Breath)   // 肩で息を吸い、吐きながら構えへ落とす
            {
                float b = SwHump(0f, 0.36f, 0.44f, 0.80f, t), bs = SwHump(0f, 0.36f, 0.44f, 0.80f, ts), ba = SwHump(0f, 0.36f, 0.46f, 0.82f, ta);
                p.Sink = -0.014f * b + 0.026f * WpBump(0.50f, 1.05f, t);
                p.Lean = -7f * bs + 3f * WpBump(0.55f, 1.05f, ts);
                p.HandsUp = 0.085f * ba - 0.022f * WpBump(0.62f, 1.08f, ta); p.HandsOut = 0.012f * ba;
                p.Nod = -3f * b + 5f * WpBump(0.60f, 1.08f, th);
            }
            return p;
        }

        /// <summary>
        /// いまの形: 当たった球だけのゆらっ＋止まって見えない程度の呼吸（腰で4mm）＋足上げ直前に軸足へ乗る1cmの沈み。
        /// 毎球ゆらっとさせるとくどい（オーナー指摘 2026-12-29）ので、ふだんの球は呼吸と沈みだけ。
        /// </summary>
        private SwayPose SwayNow()
        {
            float t = _swT, at = (t - _swFrom) * SwSeconds / _swLength; var p = at >= 0f && at < SwSeconds + 0.4f ? Scale(SwayAt(_swPlan.Kind, at), _swSize) : default;
            float breath = Mathf.Sin(t * 2f * Mathf.PI / 3.3f), late = Mathf.Sin((t - 0.12f) * 2f * Mathf.PI / 3.3f), calm = Ssr(0f, 0.6f, t);
            p.Sink -= 0.004f * breath * calm; p.Lean -= 0.8f * late * calm; p.HandsUp += 0.006f * late * calm;
            if (_swSpan > 0f)
            {
                float load = Ssr(_swSpan - 0.22f, _swSpan + 0.10f, t);
                p.Sink += 0.010f * load; p.Home -= 0.010f * load; p.HandsUp += 0.006f * load;
            }
            return p;
        }

        private static SwayPose Scale(SwayPose p, float k)
        {
            p.Sink *= k; p.Home *= k; p.Chest *= k; p.Lean *= k; p.Roll *= k; p.Turn *= k; p.HandsUp *= k; p.HandsOut *= k; p.Nod *= k;
            return p;
        }

        /// <summary>セットの姿勢（グラブ・首の補正まで済んだ骨）へ重ねる。ポーズを書き直したコマだけ呼ぶ。左投げは鏡を外した空間で回す。</summary>
        private void PosePitcherSway()
        {
            if (!PitcherSwaying || _pitcher?.Animator == null) return;
            var node = _pitcher.Mirrored ? _pitcher.MirrorNode : null; var mirrored = node != null ? node.localScale : Vector3.one; if (node != null) node.localScale = Vector3.one;
            try { PosePitcherSway(SwayNow(), _swW * _swW * (3f - 2f * _swW)); }
            finally { if (node != null) node.localScale = mirrored; }
        }

        // ── 検査・撮影用 ──
        internal void ForcePitcherSway(PitcherSwayKind kind) => _swPlan.Force(kind);
        /// <summary>【テスト用】セットに入ってからの秒（負＝セットにいない）・いまゆらっとしているか・癖。</summary>
        internal (float Time, bool Swaying, PitcherSwayKind Kind) PitcherSwayForTest => (PitcherAtSet ? _swT : -1f, PitcherSwaying && _swT >= _swFrom && _swT < _swFrom + _swLength, _swPlan.Kind);

        /// <summary>【テスト用】投手のいまの姿（ステージの座標）。</summary>
        internal PitcherSwayPose PitcherSwayPoseForTest()
        {
            var an = _pitcher.Animator; var r = _root.transform; Vector3 P(HumanBodyBones b) => r.InverseTransformPoint(an.GetBoneTransform(b).position);
            return new PitcherSwayPose
            {
                Hips = P(HumanBodyBones.Hips), Glove = P(HumanBodyBones.LeftHand), LeftFoot = P(HumanBodyBones.LeftFoot), RightFoot = P(HumanBodyBones.RightFoot),
                HandGap = Vector3.Distance(P(HumanBodyBones.LeftHand), P(HumanBodyBones.RightHand)), Face = r.InverseTransformDirection(an.GetBoneTransform(HumanBodyBones.Head).TransformDirection(_pitcher.HeadFwdLocal)),
            };
        }

        private void PosePitcherSway(SwayPose p, float w)
        {
            var an = _pitcher.Animator; Transform B(HumanBodyBones b) => an.GetBoneTransform(b);
            Transform hips = B(HumanBodyBones.Hips), spine = B(HumanBodyBones.Spine), chest = B(HumanBodyBones.Chest), neck = B(HumanBodyBones.Neck), head = B(HumanBodyBones.Head);
            if (hips == null || spine == null || chest == null || neck == null || head == null) return;
            for (int k = 0; k < 2; k++)
            {
                _swThigh[k] = B(k == 0 ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg); _swShin[k] = B(k == 0 ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg);
                _swFoot[k] = B(k == 0 ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot); _swToe[k] = B(k == 0 ? HumanBodyBones.LeftToes : HumanBodyBones.RightToes);
                if (_swThigh[k] == null || _swShin[k] == null || _swFoot[k] == null) return;
            }
            Transform la = B(HumanBodyBones.LeftUpperArm), le = B(HumanBodyBones.LeftLowerArm), lh = B(HumanBodyBones.LeftHand), ra = B(HumanBodyBones.RightUpperArm), re = B(HumanBodyBones.RightLowerArm), rh = B(HumanBodyBones.RightHand);

            var up = _root.transform.up; var home = -_root.transform.forward;
            var front = Vector3.Cross(la.position - ra.position, up).normalized; front = Vector3.ProjectOnPlane(front, home).normalized;   // 胸の向く側（真横に立っている）
            if (Vector3.Dot(front, lh.position - chest.position) < 0f) front = -front;
            void Turn(Transform b, float deg, Vector3 axis) { if (Mathf.Abs(deg) > 0.005f) b.rotation = Quaternion.AngleAxis(deg, axis) * b.rotation; }

            var ankle = new[] { _swFoot[0].position, _swFoot[1].position }; var footRot = new[] { _swFoot[0].rotation, _swFoot[1].rotation };
            var knee = new[] { (_swShin[0].position - _swThigh[0].position).normalized, (_swShin[1].position - _swThigh[1].position).normalized };
            var look = head.rotation;

            // 腰と背骨
            hips.position += (-up * p.Sink + home * p.Home + front * p.Chest) * w;
            var leanAxis = Vector3.Cross(up, front); var rollAxis = Vector3.Cross(up, home); float turnSign = Mathf.Sign(Vector3.SignedAngle(front, home, up));
            Turn(hips, p.Turn * 0.35f * turnSign * w, up); Turn(hips, p.Lean * 0.25f * w, leanAxis);
            Turn(spine, p.Lean * 0.45f * w, leanAxis); Turn(spine, p.Roll * 0.6f * w, rollAxis); Turn(spine, p.Turn * 0.30f * turnSign * w, up);
            Turn(chest, p.Lean * 0.30f * w, leanAxis); Turn(chest, p.Roll * 0.4f * w, rollAxis); Turn(chest, p.Turn * 0.35f * turnSign * w, up);

            // 脚: 届く高さまで腰を下げてから、足を元の場所へ
            for (int i = 0; i < 3; i++) for (int k = 0; k < 2; k++)
            {
                float leg = (Vector3.Distance(_swThigh[k].position, _swShin[k].position) + Vector3.Distance(_swShin[k].position, _swFoot[k].position)) * SwLegReach;
                float over = Vector3.Distance(_swThigh[k].position, ankle[k]) - leg; if (over > 0f) hips.position -= up * over;
            }
            for (int k = 0; k < 2; k++) { DuelIk.TwoBoneIk(_swThigh[k], _swShin[k], _swFoot[k], ankle[k], 0f, knee[k] * 0.4f + front * 0.6f); _swFoot[k].rotation = footRot[k]; }

            // 両手はひとまとまりで動かす（グラブの中で握ったまま）
            var hands = (up * p.HandsUp + front * p.HandsOut) * w;
            if (hands.sqrMagnitude > 1e-8f)
            {
                Quaternion lr = lh.rotation, rr = rh.rotation; Vector3 lt = lh.position + hands, rt = rh.position + hands;
                DuelIk.TwoBoneIk(la, le, lh, lt, 0f, le.position - (la.position + lh.position) * 0.5f); lh.rotation = lr;
                DuelIk.TwoBoneIk(ra, re, rh, rt, 0f, re.position - (ra.position + rh.position) * 0.5f); rh.rotation = rr;
            }

            // 顔は捕手を見たまま。体の動きの2割だけ頭に残す
            var back = Quaternion.Slerp(Quaternion.identity, look * Quaternion.Inverse(head.rotation), 0.8f);
            neck.rotation = Quaternion.Slerp(Quaternion.identity, back, 0.5f) * neck.rotation;
            head.rotation = Quaternion.AngleAxis(p.Nod * w, Vector3.Cross(up, home)) * (Quaternion.Slerp(head.rotation, look, 0.6f));
        }
    }

    /// <summary>【テスト用】セットの投手の姿。</summary>
    internal struct PitcherSwayPose { public Vector3 Hips, Glove, LeftFoot, RightFoot, Face; public float HandGap; }
}
