using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// スイング中のバットの向き（design-18 §4.5-㉛）。収録はバットを持たずに振った動きで、手首の回転にバットの向きの情報が無い。
    /// そのため向きは幾何で描く。長さは<b>実時間</b>で持つ（旧はポーズのコマ数で持ち、コマを細かくすると振り抜きが2倍以上速くなった）。
    ///
    ///  1. 構え〜トップ: 焼いた向きから、頭の上へ寝かせる（<c>DuelStageRig.SwingTop.cs</c>）
    ///  2. 振り下ろし: トップ → 立てて残す → 寝かせた向き → 球 の順に回る。当たる瞬間に一番速く、芯はやや上向きに球へ向かう
    ///  3. 振り抜き: 同じ面のまま回り続けて緩み、球の高さ・コースによらず同じ形で終わる。両腕は一度前へ伸びる
    /// 判定・指紋には関与しない。左打者は体が鏡映なので、ステージの座標で書く所だけ x の符号を返す。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>当たる瞬間にバットが回る速さ[度/秒]と、そこへ向けた加速のしかた（道のりが時間の何乗か）。</summary>
        private const float SwingPeakDegPerSec = 1850f, SwingAccelPow = 1.9f;
        /// <summary>振り下ろしの長さの範囲[秒]。回る量と速さから決まるが、極端な球でもこの間に収める。</summary>
        private const float SwingDownMinSec = 0.11f, SwingDownMaxSec = 0.22f;
        /// <summary>当たる瞬間に芯が進む向きの、水平からの角度[度]（正＝上向き）と、寝かせた向きを面の上で何度手前に置くか。</summary>
        private const float SwingAttackDeg = 6f, SwingLagBackDeg = 80f;
        /// <summary>振り抜きで回る角度[度]と、振り終わりのバットの向き（本塁側を0度・投手側を90度とした回り方と、上下の角度）。</summary>
        private const float SwingWrapDeg = 225f, SwingFinishYawDeg = 246f, SwingFinishElevDeg = 22f;
        /// <summary>振り終わりへ向けて再生を緩め始める時刻[クリップ秒]と、止まる直前の再生の速さ。</summary>
        private const float SwingEaseFromSec = 1.28f, SwingEaseToSpeed = 0.7f;
        /// <summary>当たった後に両腕を前へ伸ばす強さ・腕の伸び（1で伸び切り）・手首から握りまで[m]。</summary>
        private const float SwingExtendWeight = 0.95f, SwingExtendReach = 0.94f, SwingExtendHandM = 0.03f;
        /// <summary>同: 伸ばし始めるまでの間[クリップ秒]・投手側へ向ける割合・肩からの下がり[m]。</summary>
        private const float SwingExtendAfterSec = 0.03f, SwingExtendForward = 0.5f, SwingExtendDropM = 0.05f;
        /// <summary>手が下りてくる間のバットの仰角[度]（立てたまま残し、最後に寝かせる）と、球の手前で振る面に乗り始める所（寝かせた向き→球の割合。小さいほど早く面に乗る）。</summary>
        private const float SwingLagElevDeg = 78f, SwingOnPlane = 0.15f;

        /// <summary>
        /// 振り下ろしで後ろのひじを脇腹へ落とす向き（下・捕手側）と、落とし終える所（振り下ろしの進みの割合）、当たった後に収録へ返す長さ[クリップ秒]。
        /// 収録のひじは当たる直前まで肩の高さに残り、バットだけが先に寝て窮屈に見えた（オーナー指摘 2026-12-29）。
        /// </summary>
        private const float SwingSlotDown = 1f, SwingSlotBack = 0.25f, SwingSlotBy = 0.55f, SwingSlotReleaseSec = 0.12f;

        // 当たる瞬間の握りの位置（ステージの座標。右打者・立ち位置 x=-0.75, z=0.06 のとき）と動く速さ[m/秒]の実測。
        // 収録は毎回同じなので一定。いまの手から狙うと、手が前へ20cm動くにつれて狙いが回り、当たる直前に回転が鈍る
        private static readonly Vector3 SwingGripAtMiss = new(-0.461f, 0.886f, -0.159f), SwingGripAtHit = new(-0.439f, 0.866f, 0.170f);
        private static readonly Vector3 SwingGripSpeedAtMiss = new(2.15f, -0.14f, 4.14f), SwingGripSpeedAtHit = new(-3.13f, -0.09f, 8.91f);
        private const float SwingGripMeasuredX = -0.75f, SwingGripMeasuredZ = 0.06f;

        private bool _swingPathSet;              // 振る面と当たる時刻が決まっているか
        private Vector3 _swingFrom, _swingNormal; // 当たる瞬間の向きと、振る面の法線
        private float _swingContact;             // 絵の上で当たる時刻[クリップ秒]（当たる時刻に一番近いコマ）
        private float _swingEase = 1.2f;         // 振り抜きの緩み方
        private float _swingSlot;                // 後ろのひじを落とす強さ（0..1）
        private float _swingReach, _swingReachAtContact;   // 芯を球へ合わせるための、握りの出し入れ[m]

        /// <summary>当たる瞬間の握りの位置（ステージの座標）。絵のコマは当たる時刻ちょうどに来ないので、描かれる時刻 drawn までに手が動くぶんも足す。</summary>
        private Vector3 SwingContactGrip(float contact, float drawn, out float vy)
        {
            float k = Mathf.InverseLerp(SwingMissPlane, SwingHitContact, contact);
            var v = Vector3.Lerp(SwingGripSpeedAtMiss, SwingGripSpeedAtHit, k); vy = v.y;
            var g = Vector3.Lerp(SwingGripAtMiss, SwingGripAtHit, k) + v * ((drawn - contact) / Mathf.Max(0.1f, _batter.SpeedSwitchAt > 0f ? _batter.SpeedAfterSwitch : _batter.Speed));
            return new Vector3((g.x - SwingGripMeasuredX + _batter.BasePos.x) * (_batter.Mirrored ? -1f : 1f) + (BatterLegsOff ? 0f : StepInNow(drawn).Hips), g.y, g.z - SwingGripMeasuredZ + _batter.BasePos.z) + LungeGripShift();
        }

        private float SwingEndSec => _batter.EndAt > 0f ? _batter.EndAt : SwingFinishSec;

        /// <summary>いまのコマのバットの向き（ワールド）。</summary>
        private Vector3 SwingPathAxis()
        {
            _swingReach = 0f; _swingSlot = 0f;
            float t = _batter.Time, contact = _swingAnchorClip;
            if (contact <= 0f) return SwingTopAxis(SwingTopWeight(t));
            float half = 0.5f * _batter.Speed / PoseFps;
            if (t <= contact + half && !(_swingPathSet && t > _swingContact + 1e-4f)) return SwingDownAxis(t, contact);
            if (!_swingPathSet) SwingDownAxis(contact, contact);   // 当たる時刻より後から始まった（頭出しが遅い）ときも、面だけは決める

            float u = Mathf.InverseLerp(_swingContact, SwingEndSec, t), w = 1f - Mathf.Pow(1f - u, _swingEase);
            _swingSlot = 1f - Ssr(_swingContact, _swingContact + SwingSlotReleaseSec, t);
            _swingReach = _swingReachAtContact * (1f - Ssr(_swingContact, _swingContact + 0.16f, t));
            float yaw = FnYaw * Mathf.Deg2Rad, el = FnElev * Mathf.Deg2Rad;   // 引っ張り／流しで変わる（issue #3473）
            var finish = _root.transform.TransformDirection(new Vector3(Mathf.Cos(yaw) * Mathf.Cos(el) * (_batter.Mirrored ? -1f : 1f), Mathf.Sin(el), Mathf.Sin(yaw) * Mathf.Cos(el)));
            var full = Quaternion.AngleAxis(FnWrap, _swingNormal) * _swingFrom;
            return SwingFinishAxis((Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(full, finish), Smooth(w))
                * Quaternion.AngleAxis(FnWrap * w, _swingNormal) * _swingFrom).normalized);
        }

        private Vector3 SwingDownAxis(float t, float contact)
        {
            var root = _root.transform;
            // 当たる時刻に一番近い1枚で、必ず芯を球に乗せる（コマの刻みが当たる時刻に乗るかは毎球違う）
            bool loading = _batter.SpeedSwitchAt > 0f && t < _batter.SpeedSwitchAt;
            float frame = _batter.Speed / PoseFps;
            _swingContact = loading ? contact : LungeSwing ? LungeContact(contact) : t + Mathf.Round((contact - t) / frame) * frame;

            // 狙いは判定に使われた実着弾位置（design-18 §4.5-③）。空振りは球の下を通す
            var target = _ballT < 0f ? new Vector3(0f, BatMissSweepHeightM, 0f)
                : _batAimsBall ? BallPointAt(_ballArrival) : LungeMissPoint(BallPointAt(_ballFlight) + Vector3.down * BatMissUnderM);
            var toBall = root.TransformPoint(target) - root.TransformPoint(SwingContactGrip(contact, _swingContact, out float gripVy));
            var held = SwingTopAxis(SwingTopWeight(t)); var aim = toBall.magnitude > 1e-3f ? toBall.normalized : held;

            float left = SwingSecondsLeft(t, _swingContact);

            // 振る面: 当たる瞬間に芯が SwingAttackDeg の向きへ進むように傾ける（手の上下の動きぶんも見込む）
            var ahead = Vector3.Cross(Vector3.up, aim).normalized; if (Vector3.Dot(ahead, root.forward) < 0f) ahead = -ahead;
            var rise = Vector3.Cross(aim, ahead).normalized; if (rise.y < 0f) rise = -rise;
            float tip = SwingPeakDegPerSec * Mathf.Deg2Rad * BatLeverM();
            float tilt = Mathf.Asin(Mathf.Clamp((Mathf.Tan(SwingAttackDeg * Mathf.Deg2Rad) * tip - gripVy) / Mathf.Max(0.3f, tip * rise.y), -0.35f, 0.45f));
            var forward = ahead * Mathf.Cos(tilt) + rise * Mathf.Sin(tilt); float back = SwingLagBackDeg * Mathf.Deg2Rad;
            var lag = (aim * Mathf.Cos(back) - forward * Mathf.Sin(back)).normalized;
            _swingFrom = aim; _swingNormal = Vector3.Cross(lag, aim).normalized; _swingPathSet = true;
            _swingReachAtContact = _swingReach = Mathf.Clamp(toBall.magnitude - BatLeverM(), -0.16f, 0.10f) * Smooth(Mathf.Clamp01(1f - left / 0.10f));

            // 進みは回った角度で測る（向きの曲がり方が球の高さで変わっても、速さが途中で鈍らない）
            float le = SwingLagElevDeg * Mathf.Deg2Rad;
            var upright = root.TransformDirection(new Vector3(BatterBack * 0.35f * Mathf.Cos(le), Mathf.Sin(le), -0.94f * Mathf.Cos(le))).normalized;
            const int n = 32; float total = 0f; var prev = held;
            for (int i = 1; i <= n; i++) { var a = Bend(i / (float)n); total += Vector3.Angle(prev, a); prev = a; }
            float seconds = Mathf.Clamp(SwingAccelPow * total / SwingPeakDegPerSec, SwingDownMinSec, SwingDownMaxSec);
            _swingEase = Mathf.Clamp(SwingAccelPow * total / seconds * ((SwingEndSec - _swingContact) / Mathf.Max(0.1f, loading ? _batter.SpeedAfterSwitch : _batter.Speed)) / FnWrap, 1f, 1.5f);
            float s = Mathf.Clamp01(1f - left / seconds);
            if (s <= 0f) return held;
            _swingSlot = Smooth(Mathf.Clamp01(s / SwingSlotBy));
            float want = total * Mathf.Pow(s, SwingAccelPow), sum = 0f; prev = held;
            for (int i = 1; i <= n; i++)
            {
                var a = Bend(i / (float)n); float d = Vector3.Angle(prev, a);
                if (sum + d >= want - 1e-3f) return Vector3.Slerp(prev, a, d < 1e-4f ? 1f : (want - sum) / d).normalized;
                sum += d; prev = a;
            }
            return aim;

            // トップ → 立てて残す → 寝かせる → 同じ面で球の手前 → 球 の球面4次ベジエ（両端は厳密に一致する）
            Vector3 Bend(float x)
            {
                Vector3 p0 = held, p1 = upright, p2 = lag, p3 = Vector3.Slerp(lag, aim, SwingOnPlane), p4 = aim;
                p0 = Vector3.Slerp(p0, p1, x); p1 = Vector3.Slerp(p1, p2, x); p2 = Vector3.Slerp(p2, p3, x); p3 = Vector3.Slerp(p3, p4, x);
                p0 = Vector3.Slerp(p0, p1, x); p1 = Vector3.Slerp(p1, p2, x); p2 = Vector3.Slerp(p2, p3, x);
                p0 = Vector3.Slerp(p0, p1, x); p1 = Vector3.Slerp(p1, p2, x);
                return Vector3.Slerp(p0, p1, x).normalized;
            }
        }

        /// <summary>振り下ろしの間、後ろの腕（骨の右）のひじを脇腹へ落とす。手の位置は動かさない。</summary>
        private void DropRearElbow()
        {
            if (_swingSlot <= 0.001f || _batter.Clip != _swingMissClip || _swingAnchorClip <= 0f) return;
            var an = _batter.Animator;
            var shoulder = an.GetBoneTransform(HumanBodyBones.RightUpperArm); var elbow = an.GetBoneTransform(HumanBodyBones.RightLowerArm); var hand = an.GetBoneTransform(HumanBodyBones.RightHand);
            var slot = (-Vector3.up * SwingSlotDown - _root.transform.forward * SwingSlotBack).normalized; var turned = hand.rotation;
            DuelIk.TwoBoneIk(shoulder, elbow, hand, hand.position, 0f, Vector3.Slerp((elbow.position - shoulder.position).normalized, slot, _swingSlot));
            hand.rotation = turned;
        }

        /// <summary>当たった後、握りを肩の正面へ寄せて遠くへ出す＝両腕が前へ伸びる。収録は胸の前へたたむので、そのままだと窮屈に見える。</summary>
        private Vector3 SwingExtendGrip(Vector3 grip)
        {
            float t = _batter.Time, c = _swingAnchorClip;
            if (c <= 0f || t <= c) return SwingTopGrip(grip);
            c += SwingExtendAfterSec; if (t <= c) return grip;   // 当たる瞬間の1枚（当たる時刻より半コマまで後）では動かさない
            float k = SwingExtendWeight * Ssr(c, c + 0.10f, t) * (1f - Ssr(c + 0.14f, c + 0.26f, t));
            if (k <= 0f) return SwingFinishGrip(grip);
            var an = _batter.Animator;
            var l = an.GetBoneTransform(HumanBodyBones.LeftUpperArm).position; var r = an.GetBoneTransform(HumanBodyBones.RightUpperArm).position; var mid = (l + r) * 0.5f;
            var elbow = an.GetBoneTransform(HumanBodyBones.LeftLowerArm).position; var hand = an.GetBoneTransform(HumanBodyBones.LeftHand).position;
            var front = Vector3.Cross(Vector3.ProjectOnPlane(r - l, Vector3.up), Vector3.up).normalized; if (Vector3.Dot(front, grip - mid) < 0f) front = -front;
            front = Vector3.Slerp(front, _root.transform.forward, SwingExtendForward).normalized;
            float arm = (Vector3.Distance(l, elbow) + Vector3.Distance(elbow, hand)) * SwingExtendReach + SwingExtendHandM, dy = Mathf.Lerp(grip.y - mid.y, -SwingExtendDropM, Ssr(c, c + 0.12f, t)), halfWidth = Vector3.Distance(l, r) * 0.5f;
            float d = Mathf.Sqrt(Mathf.Max(0.05f, arm * arm - halfWidth * halfWidth - dy * dy));
            return SwingFinishGrip(Vector3.Lerp(grip, mid + front * d + Vector3.up * dy, k));
        }

        /// <summary>検査用: 打撃の収録の時刻・絵の上で当たる時刻・いまの握りと、当たる瞬間の握りの実測値・狙う点（ステージの座標）。</summary>
        internal (float Clip, float Contact, Vector3 Grip, Vector3 GripAtContact, Vector3 Target, bool Swinging) SwingForTest
            => (_batter.Time, _swingContact, _root.transform.InverseTransformPoint(BatGripWorld()), SwingContactGrip(_swingAnchorClip, _swingContact, out _),
                _batAimsBall ? BallPointAt(_ballArrival) : LungeMissPoint(BallPointAt(_ballFlight) + Vector3.down * BatMissUnderM), _swingPathSet && _batter.Clip == _swingMissClip);
        /// <summary>検査用: バットの芯の位置と向き（ステージの座標）。</summary>
        internal (Vector3 Sweet, Vector3 Axis) BatSweetForTest
        {
            get
            {
                var up = _root.transform.InverseTransformDirection(_bat.transform.rotation * Vector3.up).normalized;
                return (_root.transform.InverseTransformPoint(_bat.transform.position) + up * (_cal.BatLengthM * 0.5f - BatSweetInsetM), up);
            }
        }

        /// <summary>検査用: 後ろの腕の、肩から見たひじの高さ[m]と、手首の折れ[度]。</summary>
        internal (float ElbowUp, float WristDeg) RearArmForTest
        {
            get
            {
                Vector3 P(HumanBodyBones b) => _batter.Animator.GetBoneTransform(b).position;
                var e = P(HumanBodyBones.RightLowerArm); var h = P(HumanBodyBones.RightHand);
                return (e.y - P(HumanBodyBones.RightUpperArm).y, Vector3.Angle(h - e, P(HumanBodyBones.RightMiddleProximal) - h));
            }
        }

        /// <summary>振り終わりへ向けて再生を緩める。急に止まると、振り切った勢いが見えない。</summary>
        private float SwingFollowStep(Actor a, float step, float adv)
        {
            if (LungeStep(a, out float waited)) return waited;
            if (SwingFinishStep(a, step, out float styled)) return styled;
            if (a.Clip != _swingMissClip || _swingAnchorClip <= 0f || a.HoldSeconds <= 0f || a.Time <= SwingEaseFromSec) return adv;
            float u = Smooth(Mathf.InverseLerp(SwingEaseFromSec, a.EndAt, a.Time));
            return step * Mathf.Lerp(a.Speed, Mathf.Min(a.Speed, SwingEaseToSpeed), u);
        }
    }
}
