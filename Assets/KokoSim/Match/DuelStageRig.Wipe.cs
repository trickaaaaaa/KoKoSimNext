using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 動揺した投手が、打席の頭で帽子を脱ぎ、前腕で額の汗をぬぐって、かぶり直してからセットに入る（issue #3312）。
    ///
    /// <para>収録に無い動きなので、正面を向いて立つ収録（返球を受けた後の形で止める）に、骨の後直しで腕・頭・帽子を重ねる。
    /// その後は横を向いてセットに入る収録へつなぎ、投球の収録の0秒（いつものセット）で終わる＝投球フォームは変わらない。</para>
    ///
    /// <para>帽子は複製を作らず、頭の帽子そのものを手に付けて動かす。やめるときは元の場所へ戻すだけで、色も形も合う。
    /// 位置と向きは体の中の座標（鏡映の内側）で持つので、左投げでも同じ式で動く。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>正面を向いて立つ収録（返球の受け取り）。<see cref="WpFrontClipTime"/> で止めて使う。</summary>
        public const string PitcherFrontClipName = "AA_Baseball_Pitcher_From_Catcher_Type01";
        /// <summary>正面から横を向いてセットに入る収録。</summary>
        public const string PitcherTurnClipName = "AA_Baseball_Pitcher_Idle_To_Idle2_type01";

        private const float WpFrontClipTime = 2.30f;   // グラブを胸の前へ下ろし終えた形
        private const float WpTurnSeek = 0.45f, WpTurnSpeed = 1.35f;
        private const float WpClipYaw = 180f;          // どちらの収録も素で本塁と逆を向いている

        // 段取り（ぬぐい始めからの秒。了承をもらった動画の値・オーナー承認 2026-12-26）
        private const float WpCapOffAt = 0.41f, WpCapOnAt = 1.71f;
        /// <summary>ぬぐう動き（手を下ろし切るまで）の長さ[秒]。</summary>
        internal const float WipeSeconds = 2.45f;
        private const float WpTurnAt = 2.42f;          // 横を向き始める
        private const float WpSetAt = 3.15f;           // セットの形へ
        /// <summary>ぬぐい始めから、セットで約0.4秒止まり終わるまで[秒]。ここまで1球目を待たせる。</summary>
        public const float PitcherWipeTotalSeconds = 3.55f;

        private bool _wpOn, _wpRun;
        private float _wpT;
        private int _wpStage;                          // 0=正面で立つ・ぬぐう ／ 1=横を向く ／ 2=セット
        private HbBlend _wpBlend;

        /// <summary>ぬぐう段取りの途中か（終わるまで、呼び出し側が1球目を待つ）。</summary>
        public bool PitcherWiping => _wpOn;

        /// <summary>
        /// 正面を向いた形で立たせる。動き出すのは <see cref="RunPitcherWipe"/> から（交代の帯などに隠れている間は始めない）。
        /// 打席の頭で <see cref="ResetForNewPlateAppearance"/> と左右の当て直しの後に呼ぶ。収録や帽子が無い端末では何もせず false。
        /// </summary>
        public bool PreparePitcherWipe()
        {
            if (!Available || _wpOn || !_pitcherRattled || _pitcher == null || _toActive || _otActive || _woActive || _fieldPlay != null) return false;
            var front = LoadClip(PitcherFrontClipName);
            if (front == null || LoadClip(PitcherTurnClipName) == null || !WpFindCap()) return false;
            _wpOn = true; _wpRun = false; _wpT = 0f; _wpStage = 0;
            WpSwitch(front, WpFrontClipTime, 0f, WpClipYaw);
            // 球はグラブの中（両手が合わさるセットで手に戻す）
            if (_ball != null && _ballHeld) _ball.SetActive(false);
            return true;
        }

        /// <summary>ぬぐう動きを進め始める（毎コマ呼んでよい）。</summary>
        public void RunPitcherWipe() { if (_wpOn) _wpRun = true; }

        /// <summary>
        /// 途中でやめる（伝令・交代・継投・左右の入れ替え・高速試合モード・動揺が解けた）。帽子を頭へ戻し、
        /// 投手をいつものセットへ戻す。ぬぐっていなければ何もしない。
        /// </summary>
        private void WpStop()
        {
            if (!_wpOn) return;
            _wpOn = false; _wpBlend = null;
            WpPutCapBack(); WpRollHome();
            WpToSet(blend: false);
            FixPitcherPoseFixes();
        }

        private void WpToSet(bool blend)
        {
            if (blend) WpSwitch(_pitchClip, 0f, 0f, null);
            else { SetActorClip(_pitcher, _pitchClip, 0f, _pitcher.DefaultEndAt); _pitcher.Speed = 0f; GroundFix(_pitcher); }
            _pitcher.EndAt = _pitcher.DefaultEndAt;
            HoldBallInHand(keepCatcherReturn: true);
        }

        private void WpSwitch(AnimationClip clip, float seek, float speed, float? yaw)
        {
            var from = HbCapture(_pitcher, 0.3f);
            var br = _pitcher.BaseRot;
            if (yaw is { } y) _pitcher.BaseRot = Quaternion.Euler(0f, y, 0f);
            SetActorClip(_pitcher, clip, seek, clip.length - 0.02f);
            _pitcher.BaseRot = br;
            _pitcher.Speed = speed;
            GroundFix(_pitcher);
            _wpBlend = from; HbApplyBlend(from);
        }

        /// <summary>骨を動かす前（時計と収録の切り替え）。</summary>
        private void WpBefore(float dt)
        {
            if (!_wpOn) return;
            if (_wpBlend != null && (_wpBlend.T += dt) >= _wpBlend.Dur) _wpBlend = null;
            if (!_wpRun) return;
            _wpT += dt;
            if (_wpStage == 0 && _wpT >= WpTurnAt) { _wpStage = 1; WpSwitch(LoadClip(PitcherTurnClipName), WpTurnSeek, WpTurnSpeed, WpClipYaw); }
            if (_wpStage == 1 && _wpT >= WpSetAt) { _wpStage = 2; WpPutCapBack(); WpRollHome(); WpToSet(blend: true); }
            if (_wpT >= PitcherWipeTotalSeconds) { _wpOn = false; _wpBlend = null; }
        }

        /// <summary>骨を動かした後（ポーズを書き直したコマだけ）。</summary>
        private void WpAfter()
        {
            if (!_wpOn) return;
            if (_wpBlend != null) HbApplyBlend(_wpBlend);
            if (_wpStage < 2) WpPose(_wpT);
        }

        // ── 腕・頭・帽子 ────────────────────────────────────────────

        // つばの右前の角＝右手でつまむ点（頭から見た右・上・前[m]。購入素体の帽子の頂点から測った）。
        // 前からでなく横からつまむ＝手が顔の前を通らない
        private static readonly Vector3 WpBrim = new Vector3(0.064f, 0.064f, 0.115f);
        // ぬぐう間の手首の置き場所（頭から見た右・上・前[m]）。左上から右へ引く
        private static readonly Vector3 WpWipeFrom = new Vector3(-0.12f, 0.135f, 0.140f), WpWipeTo = new Vector3(-0.03f, 0.125f, 0.135f);
        private const float WpClavicleDeg = 30f;       // 腕を上げるぶん鎖骨も上げる（袖の付け根がつぶれない）

        private void WpPose(float t)
        {
            WpRollHome();
            if (t <= 0f || t >= WipeSeconds) { WpPutCapBack(); return; }
            var an = _pitcher.Animator; Transform B(HumanBodyBones x) => an.GetBoneTransform(x); float m = MirrorSign(_pitcher);
            var lu = B(HumanBodyBones.LeftUpperArm); var ru = B(HumanBodyBones.RightUpperArm); var rl = B(HumanBodyBones.RightLowerArm); var rh = B(HumanBodyBones.RightHand);
            var head = B(HumanBodyBones.Head); var neck = B(HumanBodyBones.Neck); var chest = B(HumanBodyBones.Chest); var spine = B(HumanBodyBones.Spine);
            var right = Vector3.ProjectOnPlane(ru.position - lu.position, Vector3.up).normalized; var fwd = Vector3.Cross(right, Vector3.up) * m;
            void Turn(Transform b, float deg, Vector3 axis) { if (Mathf.Abs(deg) > 0.01f) b.rotation = Quaternion.AngleAxis(deg * m, axis) * b.rotation; }

            float reach = Ssr(0f, 0.38f, t), off = Ssr(0.42f, 0.74f, t), wipe = Ssr(0.76f, 1.26f, t), back = Ssr(1.30f, 1.70f, t), down = Ssr(1.84f, 2.24f, t);
            float up = off * (1f - back);                                        // 帽子を脱いでいる度合い
            float inhale = Ssr(0.80f, 1.10f, t) * (1f - Ssr(1.14f, 1.45f, t)), exhale = Ssr(1.14f, 1.45f, t) * (1f - Ssr(1.7f, 2.2f, t));
            float lift = Mathf.Max(0.45f * reach * (1f - down), up);
            float dip = reach * (1f - off) + back * (1f - Ssr(1.72f, 1.95f, t));  // かぶる・脱ぐときは少しうつむく

            // 胴と肩
            Turn(spine, -4f * up, fwd); Turn(spine, -4f * up - 2f * inhale + 4f * exhale, right); Turn(chest, 4f * dip - 4f * inhale + 4f * exhale, right);
            float breath = -9f * inhale + 5f * exhale;
            Turn(B(HumanBodyBones.LeftShoulder), breath, fwd); Turn(B(HumanBodyBones.RightShoulder), WpClavicleDeg * lift - breath, fwd);
            // 顔: ぬぐう間は少し上を向き、右へ傾ける
            Turn(neck, 7f * dip - 6f * up, right); Turn(head, 6f * dip - 7f * up, right); Turn(head, -13f * up, fwd); Turn(head, Mathf.Lerp(8f, -8f, wipe) * up, Vector3.up);

            var hf = head.TransformDirection(_pitcher.HeadFwdLocal).normalized; var hu = head.TransformDirection(_pitcher.HeadUpLocal).normalized; var hr = Vector3.Cross(hu, hf) * m;
            Vector3 H(Vector3 p) => head.position + hr * p.x + hu * p.y + hf * p.z;

            // グラブは胸の前へ
            {
                var lh = B(HumanBodyBones.LeftHand); float gw = Ssr(0.05f, 0.5f, t) * (1f - Ssr(1.95f, WipeSeconds, t)); var keep = lh.rotation;
                DuelIk.TwoBoneIk(lu, B(HumanBodyBones.LeftLowerArm), lh,
                    Vector3.Lerp(lh.position, chest.position + fwd * 0.21f - right * 0.04f + Vector3.up * 0.10f, gw), 0f, -right * 0.8f - Vector3.up * 0.6f);
                lh.rotation = keep; var fingers = (B(HumanBodyBones.LeftMiddleProximal).position - lh.position).normalized;
                lh.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(fingers, (Vector3.up * 0.85f + right * 0.35f + fwd * 0.25f).normalized), gw * 0.8f) * keep;
            }

            // 右手: つばをつまむ → 脱いで左上へ → 前腕でぬぐう → かぶり直す → 下ろす
            var mid = B(HumanBodyBones.RightMiddleProximal); var idx = B(HumanBodyBones.RightIndexProximal); var lit = B(HumanBodyBones.RightLittleProximal);
            var now = Quaternion.Inverse(Quaternion.LookRotation(mid.position - rh.position, idx.position - lit.position)) * rh.rotation;
            var qBrim = Quaternion.LookRotation(-hr * 0.95f + hu * 0.20f - hf * 0.05f, hf * 0.75f + hu * 0.55f) * now;
            var qHigh = Quaternion.LookRotation(-hr * 0.86f + hu * 0.42f + hf * 0.12f, hu * 0.8f + hr * 0.25f - hf * 0.1f) * now;
            HbHand(an, false, HbMix(HandShapes.Rest, HandShapes.Pinch, reach * (1f - down)), 1f);
            var pinch = Quaternion.Inverse(rh.rotation) * ((B(HumanBodyBones.RightIndexDistal).position + B(HumanBodyBones.RightThumbDistal).position) * 0.5f - rh.position);
            var wBrim = H(WpBrim) - qBrim * pinch;
            // 脱ぐときは、いったん持ち上げてから左上へ運ぶ（顔の前を横切らない）
            var goal = Vector3.Lerp(wBrim, H(Vector3.Lerp(WpWipeFrom, WpWipeTo, wipe)), up) + (hu * 0.11f + hf * 0.04f) * (4f * up * (1f - up));
            var rot = Quaternion.Slerp(qBrim, qHigh, up);
            var rest = rh.position; var front = chest.position + fwd * 0.32f + right * 0.27f;
            if (reach < 1f) { goal = Vector3.Lerp(Vector3.Lerp(rest, front, reach), Vector3.Lerp(front, wBrim, reach), reach); rot = Quaternion.Slerp(rh.rotation, qBrim, reach); }
            if (down > 0f) { goal = Vector3.Lerp(Vector3.Lerp(wBrim, front, down), Vector3.Lerp(front, rest, down), down); rot = Quaternion.Slerp(qBrim, rh.rotation, down); }
            void Arm(Vector3 g, Quaternion q, float a)
            {
                DuelIk.TwoBoneIk(ru, rl, rh, g, 0f, hr + hu * Mathf.Lerp(-0.45f, 0.15f, a) + hf * Mathf.Lerp(0.35f, 0.10f, a) - Vector3.up * (0.5f * Mathf.Max(1f - reach, down)));
                rh.rotation = q; WpUntwistArm(ru, rl, rh, reach * (1f - down));
            }

            // 帽子: つまんだ形での手と帽子の位置関係を控え、以後は手に付いて動く
            if (!_wpCapHeld && t >= WpCapOffAt && t < WpCapOnAt)
            {
                var (a0, a1, a2) = (ru.localRotation, rl.localRotation, rh.localRotation);
                Arm(wBrim, qBrim, 0f); _wpCapInHand = WpInBody(rh).inverse * WpInBody(_wpCap); _wpCapHeld = true;
                (ru.localRotation, rl.localRotation, rh.localRotation) = (a0, a1, a2);
            }
            Arm(goal, rot, up);
            if (_wpCapHeld && t >= WpCapOnAt) WpPutCapBack();
            if (_wpCapHeld)
            {
                var local = WpInBody(_wpCap.parent).inverse * WpInBody(rh) * _wpCapInHand;
                _wpCap.localPosition = local.GetColumn(3); _wpCap.localRotation = Quaternion.LookRotation(local.GetColumn(2), local.GetColumn(1));
            }
        }

        /// <summary>体の中の座標で見た位置・向き・大きさ（鏡映は外れる）。</summary>
        private Matrix4x4 WpInBody(Transform t) => _pitcher.Go.transform.worldToLocalMatrix * t.localToWorldMatrix;

        // ── 帽子 ──────────────────────────────────────────────────

        private Transform _wpCap;
        private Vector3 _wpCapHomeP; private Quaternion _wpCapHomeR;
        private Matrix4x4 _wpCapInHand;
        private bool _wpCapHeld;

        private bool WpFindCap()
        {
            if (_wpCap != null) return true;
            foreach (var r in _pitcher.Go.GetComponentsInChildren<MeshRenderer>(true))
                if (r.name == VendorCapMeshName) { _wpCap = r.transform; _wpCapHomeP = _wpCap.localPosition; _wpCapHomeR = _wpCap.localRotation; return true; }
            return false;
        }

        private void WpPutCapBack()
        {
            if (!_wpCapHeld) return;
            _wpCapHeld = false;
            _wpCap.localPosition = _wpCapHomeP; _wpCap.localRotation = _wpCapHomeR;
        }

        // ── 腕のねじれ ─────────────────────────────────────────────
        // 腕を収録と違う形へ曲げると、二の腕・前腕・手の軸まわりの向きが素立ちとずれたまま残る。二の腕のずれは袖の付け根を、
        // 手のずれは袖口の輪をつぶした（手首の肌が点になって突き出た）。どれも「素立ちから振っただけの向き」へ戻し、
        // 手に残った分だけを前腕の先へ分ける。親から見た向きで計算するので、左投げ（鏡映）でも同じ式。

        /// <summary>素立ち（バインド）での、鎖骨→二の腕・二の腕→前腕・前腕→手の向きと、それぞれの骨の軸。</summary>
        private Quaternion _wpArmBind, _wpForearmBind, _wpHandBind; private Vector3 _wpArmAxis, _wpForearmAxis;
        private Transform _wpClavicle, _wpRoll; private Quaternion _wpRollHome;
        private bool _wpBindTried, _wpBindReady;
        /// <summary>手のねじれのうち、前腕の骨と、その先のひねり用の骨が受け持つ割合。</summary>
        private const float WpForearmShare = 0.3f, WpRollShare = 0.4f;

        private bool WpBind(Transform ru, Transform rl, Transform rh)
        {
            if (_wpBindTried) return _wpBindReady;
            _wpBindTried = true;
            _wpClavicle = _pitcher.Animator.GetBoneTransform(HumanBodyBones.RightShoulder);
            foreach (Transform c in rl) if (c != rh && c.name.EndsWith("Roll")) { _wpRoll = c; _wpRollHome = c.localRotation; }
            bool arm = false, hand = false;
            foreach (var sk in _pitcher.Go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                int At(Transform t) => System.Array.IndexOf(sk.bones, t); var bp = sk.sharedMesh.bindposes; Quaternion R(int b) => bp[b].inverse.rotation;
                int ic = At(_wpClavicle), iu = At(ru), il = At(rl), ih = At(rh);
                if (!arm && ic >= 0 && iu >= 0 && il >= 0)
                {
                    _wpArmBind = Quaternion.Inverse(R(ic)) * R(iu); _wpForearmBind = Quaternion.Inverse(R(iu)) * R(il);
                    _wpArmAxis = bp[iu].MultiplyPoint3x4(bp[il].inverse.GetColumn(3)).normalized; arm = true;
                }
                if (!hand && il >= 0 && ih >= 0)
                {
                    _wpHandBind = Quaternion.Inverse(R(il)) * R(ih); _wpForearmAxis = bp[il].MultiplyPoint3x4(bp[ih].inverse.GetColumn(3)).normalized; hand = true;
                }
            }
            return _wpBindReady = arm && hand;
        }

        /// <summary>鎖骨から二の腕の親までの向き（素体は間にひねり用の骨を挟んでいる）。</summary>
        private Quaternion WpFromClavicle(Transform ru)
        {
            var q = Quaternion.identity;
            for (var t = ru.parent; t != null && t != _wpClavicle; t = t.parent) q = t.localRotation * q;
            return q;
        }

        /// <summary>素立ちから振っただけの向きへ戻すのに要る、骨の軸まわりの回転[度]。<paramref name="axis"/>＝親から見た今の軸。</summary>
        private static float WpTwistBack(Quaternion bind, Quaternion now, Vector3 boneAxis, out Vector3 axis)
        {
            axis = now * boneAxis;
            var d = Quaternion.FromToRotation(bind * boneAxis, axis) * bind * Quaternion.Inverse(now);
            return Mathf.DeltaAngle(0f, 2f * Mathf.Atan2(Vector3.Dot(new Vector3(d.x, d.y, d.z), axis), d.w) * Mathf.Rad2Deg);
        }

        /// <summary>二の腕・前腕のねじれを戻し、手に残ったねじれを前腕の先へ分ける。手首の位置と手の向きは変えない。</summary>
        private void WpUntwistArm(Transform ru, Transform rl, Transform rh, float w)
        {
            if (w <= 0f || !WpBind(ru, rl, rh)) return;
            var wasU = ru.localRotation; var pre = WpFromClavicle(ru);
            float tw = WpTwistBack(_wpArmBind, pre * wasU, _wpArmAxis, out var axis);
            ru.localRotation = Quaternion.Inverse(pre) * Quaternion.AngleAxis(tw * w, axis) * pre * wasU;
            var wasL = Quaternion.Inverse(ru.localRotation) * wasU * rl.localRotation; var handInArm = wasL * rh.localRotation;
            tw = WpTwistBack(_wpForearmBind, wasL, _wpForearmAxis, out axis);
            rl.localRotation = Quaternion.AngleAxis(tw * w, axis) * wasL;
            float hand = WpHandTwist(Quaternion.Inverse(rl.localRotation) * handInArm);
            if (hand > 90f) hand -= 360f;   // 手のひらを返す向きは片方だけ。半回転の近くで右回りと左回りが入れ替わらないように
            hand *= w;
            rl.localRotation *= Quaternion.AngleAxis(hand * WpForearmShare, _wpForearmAxis);
            if (_wpRoll != null) _wpRoll.localRotation = Quaternion.AngleAxis(hand * WpRollShare, _wpForearmAxis) * _wpRollHome;
            rh.localRotation = Quaternion.Inverse(rl.localRotation) * handInArm;
        }

        /// <summary>手のねじれ[度]＝素立ちとの差のうち、前腕の軸まわりの分。</summary>
        private float WpHandTwist(Quaternion handLocal)
        {
            var d = handLocal * Quaternion.Inverse(_wpHandBind);
            return Mathf.DeltaAngle(0f, 2f * Mathf.Atan2(Vector3.Dot(new Vector3(d.x, d.y, d.z), _wpForearmAxis), d.w) * Mathf.Rad2Deg);
        }

        /// <summary>ひねり用の骨は収録が書き直さないので、毎コマ自分で元へ戻す。</summary>
        private void WpRollHome() { if (_wpRoll != null) _wpRoll.localRotation = _wpRollHome; }
    }
}
