using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 夏の最後の打者が三振で倒れたとき、対決ビューのまま、膝から崩れ落ちる（2026-12-30 オーナー決定）。球審のコールと投手・捕手は
    /// いつもの進み方のまま、カメラも動かさない。崩れたまま「ゲームセット」になる。
    ///
    /// <para>収録に無い動きなので、立ち姿勢の収録に骨の後直しを重ねる。つま先は動かさず、かかとが浮いて膝が前へ落ち、かかとへ腰を下ろして
    /// 両手を地面につく。左打者（鏡映）でも同じ式で動くよう、骨は向きの組（<see cref="RotateBoneWorld"/>）で回す。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>崩れ始め: 空振りは球が捕手に届いてから、見逃しは球審のコールから[s]。</summary>
        private const float BcAfterCatchSeconds = 0.20f, BcAfterCallSeconds = 0.20f;
        /// <summary>崩れ始めてから試合終了へ進むまで[s]。</summary>
        private const float BcTotalSeconds = 2.2f;
        // 段取り（崩れ始めからの秒）: 膝が着く・腰を下ろし始める・両手をついてうなだれる
        private const float BcKneesDown = 0.50f, BcSitAt = 0.58f, BcSitDone = 1.20f;
        private const float BcBlendSeconds = 0.30f, BcBatFallSeconds = 0.42f;

        private float _bcArm = -1f;      // 崩れ始めるまでの残り[s]（負＝予約なし）
        private bool _bcOn;
        private float _bcT;
        private HbBlend _bcBlend;        // 振り終わり（見逃しなら構え）の形からのつなぎ
        private DuelActorSnapshot _bcSnap;
        private Vector3 _bcBatFrom, _bcBatTo;
        private Quaternion _bcBatFromR, _bcBatToR;

        /// <summary>打者が崩れ落ちているか。</summary>
        public bool BatterCollapsing => _bcOn;

        /// <summary>負けて終わる三振の球を放した直後に呼ぶ。</summary>
        public void ArmBatterCollapse(bool calledStrike)
        {
            if (!Available || _bcOn || _woActive) return;
            _bcArm = calledStrike ? CallMomentSeconds + BcAfterCallSeconds : _ballArrival + BcAfterCatchSeconds;
            PendingResultHoldSeconds = Mathf.Max(PendingResultHoldSeconds, _bcArm + BcTotalSeconds - CallMomentSeconds);
        }

        /// <summary>予約と時計を進める（<see cref="Tick"/> の頭）。</summary>
        private void TickBatterCollapse(float dt)
        {
            if (_bcOn)
            {
                _bcT += dt;
                if (_bcBlend != null) _bcBlend.T += dt;
            }
            if (_bcArm < 0f) return;
            _bcArm -= dt;
            if (_bcArm < 0f) BeginBatterCollapse();
        }

        private void BeginBatterCollapse()
        {
            _bcArm = -1f;
            var stand = LoadClip(WoStandClipName);
            if (stand == null || _batter?.Animator == null) return;
            _bcSnap = Snapshot(_batter);
            _bcBlend = HbCapture(_batter, BcBlendSeconds);
            var feet = BcFeet();
            // いまの体の向きと、マウンドの向きの間を向いて崩れる（正面を向けると、うなだれた頭がカメラに見える）
            var toMound = new Vector3(-feet.x, 0f, 18.4f - feet.z).normalized;
            var face = Vector3.Slerp(_root.transform.InverseTransformDirection(FaceForward(_batter.Animator, _batter)), toMound, 0.6f);
            float want = Mathf.Atan2(face.x, face.z) * Mathf.Rad2Deg;

            _batter.HoldAtEnd = false;
            _batter.Holding = false;
            _batter.HoldSeconds = 0f;
            _batter.HoldRemaining = 0f;
            _batter.DefaultEndAt = 0f;
            _batter.IdleEndAt = 0f;
            _batter.SpeedSwitchAt = -1f;
            _swingCountdown = -1f;
            _preLoadCountdown = -1f;
            SetRootMotion(_batter, false);
            SetActorClip(_batter, stand, 0f, 0f);
            _batter.IdleClip = stand;
            _batter.Speed = 0.35f;
            // 足の真ん中と向きが、崩れ始めた所に合うように置く
            PlaceFielder(_batter, feet.x, feet.z, want);
            var now = _root.transform.InverseTransformDirection(FaceForward(_batter.Animator, _batter));
            float yaw = want + Mathf.DeltaAngle(Mathf.Atan2(now.x, now.z) * Mathf.Rad2Deg, want);
            PlaceFielder(_batter, feet.x, feet.z, yaw);
            var off = BcFeet() - feet;
            PlaceFielder(_batter, feet.x - off.x, feet.z - off.z, yaw);
            GroundFix(_batter);

            if (_bat != null)
            {
                _bcBatFrom = _bat.transform.position;
                _bcBatFromR = _bat.transform.rotation;
                var f = Quaternion.Euler(0f, want, 0f) * Vector3.forward;
                var side = Vector3.Cross(Vector3.up, f) * (feet.x < 0f ? -1f : 1f);   // 本塁と反対の側へ落とす
                _bcBatTo = _root.transform.TransformPoint(new Vector3(feet.x, GroundBatHeightM, feet.z) + side * 0.62f + f * 0.35f);
                _bcBatToR = Quaternion.FromToRotation(Vector3.up, _root.transform.TransformDirection((f * 0.8f + side * 0.6f).normalized));
            }
            _bcOn = true;
            _bcT = 0f;
            _batTrailKnob.Clear();   // 振った軌跡が空中に残らないように
            _batTrailTip.Clear();
            PoseBatterCollapse();
        }

        /// <summary>両足の真ん中（ステージ座標）。</summary>
        private Vector3 BcFeet()
        {
            var an = _batter.Animator;
            return _root.transform.InverseTransformPoint((an.GetBoneTransform(HumanBodyBones.LeftFoot).position + an.GetBoneTransform(HumanBodyBones.RightFoot).position) * 0.5f);
        }

        /// <summary>崩れる動きを畳んで、打者を元の構えへ戻せる形にする（次の打席の頭・写真を撮る前）。</summary>
        private void EndBatterCollapse()
        {
            _bcArm = -1f;
            if (!_bcOn) return;
            _bcOn = false;
            _bcBlend = null;
            Restore(_batter, _bcSnap);
        }

        /// <summary>ポーズを書き直したコマごとに、打者とバットを置く（いつもの打者の後直しとバットの整列の代わり）。</summary>
        private void PoseBatterCollapse()
        {
            if (_batter.PoseAdvanced || _bcT <= 0f)
            {
                var an = _batter.Animator;
                var fwd = FaceForward(an, _batter);
                var right = Vector3.Cross(Vector3.up, fwd).normalized;
                float drop = Mathf.Clamp01(_bcT / BcKneesDown);
                drop *= drop;                                     // 力が抜けて落ちる＝だんだん速く
                float sit = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(BcSitAt, BcSitDone, _bcT));
                KneelDown(an, fwd, right, drop, sit, 12f + 12f * drop + 40f * sit, 26f + 14f * sit);

                float ground = _root.transform.position.y;
                for (int s = 0; s < 2; s++)
                {
                    bool left = s == 0;
                    var outward = ArmOutward(an, left, right);
                    AimArm(an, left, fwd, right, 1f - sit, (Vector3.down + outward * 0.16f + fwd * 0.10f).normalized, (Vector3.down + outward * 0.05f + fwd * 0.22f).normalized, 0f);
                    var shoulder = an.GetBoneTransform(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm).position;
                    ReachArm(an, left, fwd, right, new Vector3(shoulder.x, ground + 0.075f, shoulder.z) + fwd * 0.16f + outward * 0.04f, -fwd + outward * 0.6f, sit);
                    HbHand(an, left, HandShapes.Protect, 0.5f);
                }
                if (_bcBlend != null)
                {
                    if (_bcBlend.T >= _bcBlend.Dur) _bcBlend = null;
                    else HbApplyBlend(_bcBlend);
                }
            }
            if (_bat == null) return;
            float k = Mathf.Clamp01(_bcT / BcBatFallSeconds);
            var p = Vector3.Lerp(_bcBatFrom, _bcBatTo, k);
            p.y = Mathf.Lerp(_bcBatFrom.y, _bcBatTo.y, k * k);
            _bat.transform.SetPositionAndRotation(p, Quaternion.Slerp(_bcBatFromR, _bcBatToR, k));
        }

        /// <summary>
        /// 膝をつく。つま先は立っていた所に残し、かかとが浮いて膝が前へ落ちる（<paramref name="drop"/>）。そのあと、かかとへ腰を下ろす
        /// （<paramref name="sit"/>）。上体を <paramref name="bow"/> 度・首と頭を <paramref name="headDeg"/> 度倒す。
        /// </summary>
        private void KneelDown(Animator an, Vector3 fwd, Vector3 right, float drop, float sit, float bow, float headDeg)
        {
            const float kneeY = 0.075f;
            var hips = an.GetBoneTransform(HumanBodyBones.Hips);
            float ground = _root.transform.position.y, thigh = 0f;
            Vector3 knees = Vector3.zero, stand = Vector3.zero;
            var ankles = new Vector3[2];
            var soles = new Vector3[2];
            var turn = Quaternion.AngleAxis(78f * drop, right);
            for (int s = 0; s < 2; s++)
            {
                var (up, lo, foot, toe) = LegBones(an, s == 0);
                float shin = Vector3.Distance(lo.position, foot.position);
                thigh = Mathf.Max(thigh, Vector3.Distance(up.position, lo.position));
                stand += up.position * 0.5f;
                soles[s] = turn * (toe.position - foot.position);
                ankles[s] = toe.position - soles[s];
                float h = ankles[s].y - ground - kneeY;
                knees += (new Vector3(ankles[s].x, ground + kneeY, ankles[s].z) + fwd * Mathf.Sqrt(Mathf.Max(0.01f, shin * shin - h * h))) * 0.5f;
            }
            var upright = new Vector3(knees.x, ground + kneeY + thigh * 0.985f, knees.z);
            var seated = upright - fwd * 0.30f + Vector3.down * 0.13f;
            hips.position += Vector3.Lerp(Vector3.Lerp(stand, upright, drop), seated, sit) - stand;
            Tilt(HumanBodyBones.Hips, bow * 0.62f);
            for (int s = 0; s < 2; s++)
            {
                var (up, lo, foot, toe) = LegBones(an, s == 0);
                var knee = TwoBoneJoint(up.position, lo.position, foot.position, ankles[s], fwd + Vector3.down * 0.15f, out var end);
                RotateBoneWorld(up, lo.position - up.position, knee - up.position);
                RotateBoneWorld(lo, foot.position - lo.position, end - lo.position);
                RotateBoneWorld(foot, toe.position - foot.position, soles[s]);
            }
            Tilt(HumanBodyBones.Spine, bow * 0.22f);
            Tilt(HumanBodyBones.Chest, bow * 0.16f);
            Tilt(HumanBodyBones.Neck, headDeg * 0.5f);
            Tilt(HumanBodyBones.Head, headDeg * 0.5f);

            void Tilt(HumanBodyBones bone, float deg)
            {
                var b = an.GetBoneTransform(bone);
                if (b != null) RotateBoneWorld(b, Vector3.up, Quaternion.AngleAxis(deg, right) * Vector3.up);
            }
        }

        private static (Transform Up, Transform Lo, Transform Foot, Transform Toe) LegBones(Animator an, bool left) => (
            an.GetBoneTransform(left ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg),
            an.GetBoneTransform(left ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg),
            an.GetBoneTransform(left ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot),
            an.GetBoneTransform(left ? HumanBodyBones.LeftToes : HumanBodyBones.RightToes));

        /// <summary>
        /// 付け根 <paramref name="a"/>・関節 <paramref name="b"/>・先 <paramref name="c"/> の長さのまま、先を <paramref name="target"/> へ持っていく
        /// ときの関節の場所。<paramref name="pole"/>＝曲げる向き・<paramref name="end"/>＝実際に届く先（遠すぎれば手前）。
        /// </summary>
        private static Vector3 TwoBoneJoint(Vector3 a, Vector3 b, Vector3 c, Vector3 target, Vector3 pole, out Vector3 end)
        {
            float l1 = Vector3.Distance(a, b), l2 = Vector3.Distance(b, c);
            var to = target - a;
            float d = Mathf.Clamp(to.magnitude, Mathf.Abs(l1 - l2) + 0.01f, l1 + l2 - 0.003f);
            var dir = to.normalized;
            float cos = Mathf.Clamp((l1 * l1 + d * d - l2 * l2) / (2f * l1 * d), -1f, 1f);
            end = a + dir * d;
            return a + dir * (l1 * cos) + Vector3.ProjectOnPlane(pole, dir).normalized * (l1 * Mathf.Sqrt(1f - cos * cos));
        }

        /// <summary>手首が <paramref name="wrist"/> に来るように、肘を <paramref name="pole"/> の側へ曲げる。</summary>
        private static void ReachArm(Animator an, bool left, Vector3 fwd, Vector3 right, Vector3 wrist, Vector3 pole, float w)
        {
            if (w <= 0f) return;
            var up = an.GetBoneTransform(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
            var lo = an.GetBoneTransform(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
            var hand = an.GetBoneTransform(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
            if (up == null || lo == null || hand == null) return;
            var elbow = TwoBoneJoint(up.position, lo.position, hand.position, wrist, pole, out var end);
            AimArm(an, left, fwd, right, w, (elbow - up.position).normalized, (end - elbow).normalized, 0f);
        }
    }
}
