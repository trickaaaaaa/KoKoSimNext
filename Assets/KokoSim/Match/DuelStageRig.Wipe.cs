using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 動揺した投手が、打席の頭で帽子を脱ぎ、投げる腕の袖・グラブの腕の袖の順に額の汗をぬぐって、かぶり直してからセットに入る（issue #3312）。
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

        // 段取り（ぬぐい始めからの秒）。右の袖までは了承をもらった動画の値（オーナー承認 2026-12-26）、
        // 続けて左の袖でもぬぐってから帽子をかぶる（オーナー指示 2026-12-29）
        private const float WpCapOffAt = 0.41f, WpCapOnAt = 2.88f;   // かぶり終えた形（2.79秒〜）のコマが、必ず1つ入ってから頭へ戻す
        /// <summary>ぬぐう動き（手を下ろし切るまで）の長さ[秒]。</summary>
        internal const float WipeSeconds = 3.55f;
        private const float WpTurnAt = 3.52f;          // 横を向き始める
        private const float WpSetAt = 4.25f;           // セットの形へ
        /// <summary>ぬぐい始めから、セットで約0.4秒止まり終わるまで[秒]。ここまで1球目を待たせる。</summary>
        public const float PitcherWipeTotalSeconds = 4.65f;

        private bool _wpOn, _wpRun, _wpRake;           // _wpRake=ぬぐう代わりにマウンドをならす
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
            return WpFindCap() && WpBegin(rake: false);
        }

        /// <summary>正面を向いて立つ。この後にぬぐう（マウンドをならす＝<c>DuelStageRig.MoundRake.cs</c>）。</summary>
        private bool WpBegin(bool rake)
        {
            var front = LoadClip(PitcherFrontClipName);
            if (front == null || LoadClip(PitcherTurnClipName) == null) return false;
            _wpOn = true; _wpRun = false; _wpT = 0f; _wpStage = 0; _wpRake = rake;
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
            float late = _wpRake ? RkTurnAt - WpTurnAt : 0f;   // 横を向いてからの段取りは同じ
            if (_wpStage == 0 && _wpT >= WpTurnAt + late) { _wpStage = 1; WpSwitch(LoadClip(PitcherTurnClipName), WpTurnSeek, WpTurnSpeed, WpClipYaw); }
            if (_wpStage == 1 && _wpT >= WpSetAt + late) { _wpStage = 2; WpPutCapBack(); WpRollHome(); WpToSet(blend: true); }
            if (_wpT >= PitcherWipeTotalSeconds + late) { _wpOn = false; _wpBlend = null; }
        }

        /// <summary>骨を動かした後（ポーズを書き直したコマだけ）。</summary>
        private void WpAfter()
        {
            if (!_wpOn) return;
            if (_wpBlend != null) HbApplyBlend(_wpBlend);
            if (_wpRake) { if (_wpStage < 2) PoseMoundRake(_wpT); }
            else if (_wpStage < 2) { WpLegs(_wpT); WpPose(_wpT); }   // 足腰が先（腕の行き先は胸と頭から測る）
        }

        // ── 腕・頭・帽子 ────────────────────────────────────────────

        // つばの右前の角＝右手でつまむ点（頭から見た右・上・前[m]。購入素体の帽子の頂点から測った）。
        // 前からでなく横からつまむ＝手が顔の前を通らない
        private static readonly Vector3 WpBrim = new Vector3(0.064f, 0.064f, 0.115f);
        // ぬぐう間の手首の置き場所（頭から見た右・上・前[m]）。左上から右へ引く
        private static readonly Vector3 WpWipeFrom = new Vector3(-0.12f, 0.135f, 0.140f), WpWipeTo = new Vector3(-0.03f, 0.125f, 0.135f);
        // 帽子を横へ下ろす途中と、グラブを額へ上げる途中に通る所（頭から見た右・上・前[m]）
        private static readonly Vector3 WpCapAway = new Vector3(0.36f, 0.24f, 0.34f), WpGloveWay = new Vector3(-0.52f, 0.22f, 0.26f);
        private const float WpClavicleDeg = 30f;       // 腕を上げるぶん鎖骨も上げる（袖の付け根がつぶれない）

        private void WpPose(float t)
        {
            WpRollHome();
            if (t <= 0f || t >= WipeSeconds) { WpPutCapBack(); return; }
            var an = _pitcher.Animator; Transform B(HumanBodyBones x) => an.GetBoneTransform(x); float m = MirrorSign(_pitcher);
            WpArm ar = WpArmOf(false), al = WpArmOf(true);
            var ru = ar.Upper; var rl = ar.Fore; var rh = ar.Hand; var lh = al.Hand;
            var head = B(HumanBodyBones.Head); var neck = B(HumanBodyBones.Neck); var chest = B(HumanBodyBones.Chest); var spine = B(HumanBodyBones.Spine);
            var right = Vector3.ProjectOnPlane(ru.position - al.Upper.position, Vector3.up).normalized; var fwd = Vector3.Cross(right, Vector3.up) * m;
            void Turn(Transform b, float deg, Vector3 axis) { if (Mathf.Abs(deg) > 0.01f) b.rotation = Quaternion.AngleAxis(deg * m, axis) * b.rotation; }

            // 右手: つばへ → 脱いで左上へ → ぬぐう → 帽子を体の横へ下ろす → かぶり直す → 下ろす
            float reach = Ssr(0f, 0.38f, t), off = Ssr(0.42f, 0.74f, t), wipe = Ssr(0.76f, 1.26f, t), aside = Ssr(1.28f, 1.64f, t), back = Ssr(2.32f, 2.79f, t), down = Ssr(2.96f, 3.36f, t);
            // 左手（グラブ）: 右手が顔の前からどくのを待って上がり、ぬぐって、胸の前へ戻る
            float gUp = Ssr(1.38f, 1.74f, t) * (1f - Ssr(2.28f, 2.62f, t)), gWipe = Ssr(1.76f, 2.26f, t);
            float up = off * (1f - aside), hold = aside * (1f - back);            // 右の前腕が額の高さにある度合い・帽子を体の横に持つ度合い
            float bare = off * (1f - Ssr(2.28f, 2.68f, t));                       // 顔を上げている度合い（両方ぬぐい終わるまで）
            float inhale = Ssr(0.80f, 1.10f, t) * (1f - Ssr(1.95f, 2.30f, t)), exhale = Ssr(1.95f, 2.30f, t) * (1f - Ssr(2.8f, 3.3f, t));
            float lift = Mathf.Max(0.45f * reach * (1f - down) * (1f - hold), up);
            float dip = reach * (1f - off) + back * (1f - Ssr(2.89f, 3.12f, t));  // かぶる・脱ぐときは少しうつむく

            // 胴と肩
            Turn(spine, -4f * (up - gUp), fwd); Turn(spine, -4f * bare - 2f * inhale + 4f * exhale, right); Turn(chest, 4f * dip - 4f * inhale + 4f * exhale, right);
            float breath = -9f * inhale + 5f * exhale;
            Turn(al.Clavicle, breath - WpClavicleDeg * gUp, fwd); Turn(ar.Clavicle, WpClavicleDeg * lift - breath, fwd);
            // 顔: ぬぐう間は少し上を向き、ぬぐう腕の側へ傾ける
            Turn(neck, 7f * dip - 6f * bare, right); Turn(head, 6f * dip - 7f * bare, right); Turn(head, -13f * (up - gUp), fwd);
            Turn(head, Mathf.Lerp(8f, -8f, wipe) * up - Mathf.Lerp(8f, -8f, gWipe) * gUp, Vector3.up);

            var hf = head.TransformDirection(_pitcher.HeadFwdLocal).normalized; var hu = head.TransformDirection(_pitcher.HeadUpLocal).normalized; var hr = Vector3.Cross(hu, hf) * m;
            Vector3 H(Vector3 p) => head.position + hr * p.x + hu * p.y + hf * p.z;
            static Vector3 Arc(Vector3 a, Vector3 mid, Vector3 b, float w) => Vector3.Lerp(Vector3.Lerp(a, mid, w), Vector3.Lerp(mid, b, w), w);
            // 指の並び（手首→中指の付け根、小指→人差し指の付け根）を、この向きへ合わせる手の向き
            Quaternion Aim(WpArm a, Vector3 fingers, Vector3 thumbSide) => Quaternion.LookRotation(fingers, thumbSide)
                * Quaternion.Inverse(Quaternion.LookRotation(a.Middle.position - a.Hand.position, a.Index.position - a.Little.position)) * a.Hand.rotation;

            // グラブは胸の前へ。ぬぐうときは、外を回して額の前へ上げる
            {
                float gw = Ssr(0.05f, 0.5f, t) * (1f - Ssr(3.05f, WipeSeconds, t)); var keep = lh.rotation;
                var qWipe = Aim(al, hr * 0.86f + hu * 0.42f + hf * 0.12f, hu * 0.8f - hr * 0.25f - hf * 0.1f);
                var atChest = Vector3.Lerp(lh.position, chest.position + fwd * 0.21f - right * 0.04f + Vector3.up * 0.10f, gw);
                var atBrow = H(Vector3.Scale(Vector3.Lerp(WpWipeFrom, WpWipeTo, gWipe), new Vector3(-1f, 1f, 1f)));
                DuelIk.TwoBoneIk(al.Upper, al.Fore, lh, Arc(atChest, H(WpGloveWay), atBrow, gUp), 0f,
                    Vector3.Lerp(-right * 0.8f - Vector3.up * 0.6f, -hr + hu * 0.15f + hf * 0.10f, gUp));
                lh.rotation = keep; var fingers = (al.Middle.position - lh.position).normalized;
                var qChest = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(fingers, (Vector3.up * 0.85f + right * 0.35f + fwd * 0.25f).normalized), gw * 0.8f) * keep;
                lh.rotation = Quaternion.Slerp(qChest, qWipe, gUp);
                WpUntwistArm(al, gUp);
            }

            var qBrim = Aim(ar, -hr * 0.95f + hu * 0.20f - hf * 0.05f, hf * 0.75f + hu * 0.55f);
            var qHigh = Aim(ar, -hr * 0.86f + hu * 0.42f + hf * 0.12f, hu * 0.8f + hr * 0.25f - hf * 0.1f);
            var qSide = Aim(ar, fwd * 0.75f - right * 0.35f - Vector3.up * 0.25f, Vector3.up * 0.9f + fwd * 0.3f);
            HbHand(an, false, HbMix(HandShapes.Rest, HandShapes.Pinch, reach * (1f - down)), 1f);
            var pinch = Quaternion.Inverse(rh.rotation) * ((B(HumanBodyBones.RightIndexDistal).position + B(HumanBodyBones.RightThumbDistal).position) * 0.5f - rh.position);
            var wBrim = H(WpBrim) - qBrim * pinch;
            // 脱ぐときは、いったん持ち上げてから左上へ運ぶ（顔の前を横切らない）
            var goal = Vector3.Lerp(wBrim, H(Vector3.Lerp(WpWipeFrom, WpWipeTo, wipe)), off) + (hu * 0.11f + hf * 0.04f) * (4f * off * (1f - off));
            var rot = Quaternion.Slerp(qBrim, qHigh, off);
            var rest = rh.position; var front = chest.position + fwd * 0.32f + right * 0.27f;
            var side = chest.position + fwd * 0.28f + right * 0.32f - Vector3.up * 0.14f;
            if (reach < 1f) { goal = Arc(rest, front, wBrim, reach); rot = Quaternion.Slerp(rh.rotation, qBrim, reach); }
            // 帽子は顔から離して横へ下ろし、かぶるときは上から戻す
            if (aside > 0f) { goal = Arc(goal, H(WpCapAway), side, aside); rot = Quaternion.Slerp(rot, qSide, aside); }
            if (back > 0f) { goal = Arc(side, wBrim + hr * 0.24f + hu * 0.34f + hf * 0.08f, wBrim, back); rot = Quaternion.Slerp(qSide, qBrim, Mathf.Clamp01(back * 1.3f)); }
            if (down > 0f) { goal = Arc(wBrim, front, rest, down); rot = Quaternion.Slerp(qBrim, rh.rotation, down); }
            void Arm(Vector3 g, Quaternion q, float a)
            {
                var elbow = hr + hu * Mathf.Lerp(-0.45f, 0.15f, a) + hf * Mathf.Lerp(0.35f, 0.10f, a) - Vector3.up * (0.5f * Mathf.Max(1f - reach, down));
                DuelIk.TwoBoneIk(ru, rl, rh, g, 0f, Vector3.Lerp(elbow, right * 0.7f - Vector3.up * 0.9f - fwd * 0.2f, hold));
                rh.rotation = q; WpUntwistArm(ar, reach * (1f - down));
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

        /// <summary>片腕の骨と、素立ち（バインド）での鎖骨→二の腕・二の腕→前腕・前腕→手の向き、それぞれの骨の軸。</summary>
        private sealed class WpArm
        {
            public bool Left, Ready;
            public Transform Clavicle, Upper, Fore, Hand, Middle, Index, Little, Roll, SleeveRoll;
            public Quaternion ArmBind, ForearmBind, HandBind, RollHome, SleeveRollHome; public Vector3 ArmAxis, ForearmAxis;
        }

        private WpArm _wpArmR, _wpArmL;
        /// <summary>手のねじれのうち、前腕の骨と、その先のひねり用の骨が受け持つ割合。</summary>
        private const float WpForearmShare = 0.3f, WpRollShare = 0.4f;

        private WpArm WpArmOf(bool left) => left ? _wpArmL ??= WpFindArm(_pitcher, true) : _wpArmR ??= WpFindArm(_pitcher, false);

        private static WpArm WpFindArm(Actor who, bool left)
        {
            Transform B(HumanBodyBones r, HumanBodyBones l) => who.Animator.GetBoneTransform(left ? l : r);
            var a = new WpArm
            {
                Left = left,
                Clavicle = B(HumanBodyBones.RightShoulder, HumanBodyBones.LeftShoulder), Upper = B(HumanBodyBones.RightUpperArm, HumanBodyBones.LeftUpperArm),
                Fore = B(HumanBodyBones.RightLowerArm, HumanBodyBones.LeftLowerArm), Hand = B(HumanBodyBones.RightHand, HumanBodyBones.LeftHand),
                Middle = B(HumanBodyBones.RightMiddleProximal, HumanBodyBones.LeftMiddleProximal), Index = B(HumanBodyBones.RightIndexProximal, HumanBodyBones.LeftIndexProximal),
                Little = B(HumanBodyBones.RightLittleProximal, HumanBodyBones.LeftLittleProximal),
            };
            if (a.Clavicle == null || a.Upper == null || a.Fore == null || a.Hand == null) return a;
            foreach (Transform c in a.Fore) if (c != a.Hand && c.name.EndsWith("Roll")) { a.Roll = c; a.RollHome = c.localRotation; }
            foreach (Transform c in a.Upper) if (c != a.Fore && c.name.EndsWith("Roll")) { a.SleeveRoll = c; a.SleeveRollHome = c.localRotation; }
            bool arm = false, hand = false;
            foreach (var sk in who.Go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (sk.sharedMesh == null) continue;
                int At(Transform t) => System.Array.IndexOf(sk.bones, t); var bp = sk.sharedMesh.bindposes; Quaternion R(int b) => bp[b].inverse.rotation;
                int ic = At(a.Clavicle), iu = At(a.Upper), il = At(a.Fore), ih = At(a.Hand);
                if (!arm && ic >= 0 && iu >= 0 && il >= 0)
                {
                    a.ArmBind = Quaternion.Inverse(R(ic)) * R(iu); a.ForearmBind = Quaternion.Inverse(R(iu)) * R(il);
                    a.ArmAxis = bp[iu].MultiplyPoint3x4(bp[il].inverse.GetColumn(3)).normalized; arm = true;
                }
                if (!hand && il >= 0 && ih >= 0)
                {
                    a.HandBind = Quaternion.Inverse(R(il)) * R(ih); a.ForearmAxis = bp[il].MultiplyPoint3x4(bp[ih].inverse.GetColumn(3)).normalized; hand = true;
                }
            }
            a.Ready = arm && hand;
            return a;
        }

        /// <summary>鎖骨から二の腕の親までの向き（素体は間にひねり用の骨を挟んでいる）。</summary>
        private static Quaternion WpFromClavicle(WpArm a)
        {
            var q = Quaternion.identity;
            for (var t = a.Upper.parent; t != null && t != a.Clavicle; t = t.parent) q = t.localRotation * q;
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
        private static void WpUntwistArm(WpArm a, float w)
        {
            if (w <= 0f || !a.Ready) return;
            var wasU = a.Upper.localRotation; var pre = WpFromClavicle(a);
            float tw = WpTwistBack(a.ArmBind, pre * wasU, a.ArmAxis, out var axis);
            a.Upper.localRotation = Quaternion.Inverse(pre) * Quaternion.AngleAxis(tw * w, axis) * pre * wasU;
            var wasL = Quaternion.Inverse(a.Upper.localRotation) * wasU * a.Fore.localRotation; var handInArm = wasL * a.Hand.localRotation;
            tw = WpTwistBack(a.ForearmBind, wasL, a.ForearmAxis, out axis);
            a.Fore.localRotation = Quaternion.AngleAxis(tw * w, axis) * wasL;
            float hand = WpHandTwist(a, Quaternion.Inverse(a.Fore.localRotation) * handInArm);
            // 手のひらを返す向きは片方だけ（右腕と左腕で逆）。半回転の近くで右回りと左回りが入れ替わらないように
            if (!a.Left && hand > 90f) hand -= 360f; else if (a.Left && hand < -90f) hand += 360f;
            hand *= w;
            a.Fore.localRotation *= Quaternion.AngleAxis(hand * WpForearmShare, a.ForearmAxis);
            if (a.Roll != null) a.Roll.localRotation = Quaternion.AngleAxis(hand * WpRollShare, a.ForearmAxis) * a.RollHome;
            a.Hand.localRotation = Quaternion.Inverse(a.Fore.localRotation) * handInArm;
        }

        /// <summary>手のねじれ[度]＝素立ちとの差のうち、前腕の軸まわりの分。</summary>
        private static float WpHandTwist(WpArm a, Quaternion handLocal)
        {
            var d = handLocal * Quaternion.Inverse(a.HandBind);
            return Mathf.DeltaAngle(0f, 2f * Mathf.Atan2(Vector3.Dot(new Vector3(d.x, d.y, d.z), a.ForearmAxis), d.w) * Mathf.Rad2Deg);
        }

        /// <summary>ひねり用の骨は収録が書き直さないので、毎コマ自分で元へ戻す。</summary>
        private void WpRollHome()
        {
            if (_wpArmR?.Roll != null) _wpArmR.Roll.localRotation = _wpArmR.RollHome;
            if (_wpArmL?.Roll != null) _wpArmL.Roll.localRotation = _wpArmL.RollHome;
        }
    }
}
