using KokoSim.Engine.Match.Timeline.Playback;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// タイミングを外され、体が前へ出された振り（オーナー指示 2027-01-01）。前の足を大きく踏み出して体が投手のほうへ流れ、体から遠い所で
    /// バットを出す。当たる所を過ぎると後ろの手が離れ、前の手1本で振り切りながら、後ろの膝が地面に着く。
    ///
    /// <para>収録に無い動きなので、振りの収録に骨の後直しを重ねる。右打者で書き、左打者は同じ式の鏡写し（骨の左＝どちらの打席でも前の側）。
    /// 表示だけで、判定には関わらない。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>前の球よりこれだけ遅い球[km/h]・この速さまでの当たり[km/h]で出す（オーナー決定 2027-01-01: 空振り・ファウル・弱い当たり）。</summary>
        internal const float LgSlowerKmh = 12f, LgWeakKmh = 110f;
        /// <summary>低めとみなす高さ・外とみなす中心からの距離・これより高い球では出さない[m]。</summary>
        internal const float LgLowM = 0.65f, LgOutsideM = 0.10f, LgHighM = 0.95f;

        /// <summary>同じ打席の、1つ前の球の球速[km/h]（打席の頭・出さない球は0）。球を放す前に渡す。</summary>
        public float PreviousPitchKmh { get; set; }

        /// <summary>
        /// 前へ出される球か。前の球よりずっと遅い球を、低めか外で振ったとき（遅い球で泳ぐのは engine の緩急と同じ向き・issue #2047）。
        /// 空振り・ファウル・弱い当たりのどれでも出る＝体が前へ出たのを見ても、当たったかどうかは分からない。
        /// </summary>
        internal static bool LungesAt(DuelPitchOutcome outcome, float kmh, float previousKmh, float plateX, float plateY, bool leftBatter, float hitKmh)
        {
            if (kmh <= 0f || previousKmh <= 0f || previousKmh - kmh < LgSlowerKmh || plateY > LgHighM) return false;
            if (plateY >= LgLowM && (leftBatter ? -plateX : plateX) <= LgOutsideM) return false;
            return outcome == DuelPitchOutcome.SwingMiss || outcome == DuelPitchOutcome.FoulContact || (outcome == DuelPitchOutcome.InPlayContact && hitKmh > 0f && hitKmh <= LgWeakKmh);
        }

        /// <summary>打球の出だしの速さ[km/h]（打球が無ければ0）。</summary>
        internal static float HitKmh(PlaybackBallSegment batted)
        {
            if (batted == null) return 0f; double dt = System.Math.Min(0.05, batted.T1 - batted.T0); if (dt < 1e-3) return 0f;
            var a = batted.At(0.0); var b = batted.At(dt); double x = b.X - a.X, y = b.Y - a.Y, h = b.H - a.H; return (float)(System.Math.Sqrt(x * x + y * y + h * h) / dt * 3.6);
        }

        /// <summary>体の前でとらえる奥行き[m]（本塁から投手側へ）と、空振りでバットを通す奥行き。ふつうの振りは <see cref="ContactAheadM"/>。</summary>
        private const float LgAheadM = 0.62f, LgMissAheadM = 0.42f;
        /// <summary>空振りのとき、バットが球より先に通り過ぎる時間[秒]。</summary>
        private const float LgEarlySec = 0.07f;
        // 当たるまで: 前の足を余分に踏み出す量・腰が前へ流れる量・腰の沈み[m]と、流れる区間[クリップ秒]・上体の突っ込み[度]
        private const float LgStrideM = 0.17f, LgHipsM = 0.14f, LgSinkM = 0.06f, LgHipsFrom = 0.48f, LgHipsTo = 1.05f, LgLeanPre = 8f;
        // 当たった後[秒]: 膝が落ち始める・着く・そのあとの沈み込みの終わり
        private const float LgFallAt = 0.02f, LgKneeAt = 0.38f, LgSettleTo = 0.74f;
        private const float LgKneeY = 0.075f, LgThighFwdDeg = 14f, LgSettleM = 0.02f, LgDragM = 0.25f;   // 着いた膝の高さ・後ろの腿の傾き・着いた後の沈み・後ろのつま先を引きずる量
        private const float LgLean = 44f, LgLeanEnd = 52f, LgLeanPlate = 0.35f;          // 上体の倒れ[度]と、ホームベース側へ倒す割合
        private const float LgLetGoAt = 0.03f, LgLetGoBy = 0.13f;                          // 後ろの手が離れ始める・離れ切る
        // バット: 回る角度・終わりの向き・上下・かける秒数。前の手: 向き（投手側0・背中側が負）と、肩からの高さ
        private const float LgWrap = 200f, LgYaw = 226f, LgElev = 34f, LgElevEnd = 14f, LgSec = 0.40f;
        private const float LgHand0 = 12f, LgHand1 = -72f, LgHandUp = 0.13f, LgHandEnd = -0.02f, LgReach = 1.02f;
        private const float LgReturnSeconds = 1.10f;                                       // 立ち上がって構えへ戻る時間

        private Vector3 _lgFront, _lgToe, _lgAnkle; private Quaternion _lgFrontR, _lgRearR; private bool _lgSet;   // 当たった瞬間の足（ステージの座標）
        private Vector3 _lgToeEnd; private Quaternion _lgFrontREnd, _lgRearREnd;                                     // 膝をついた形の足（戻り始め）
        private bool _lgPosed;                                                                                       // 控えた形が、膝をついた形か

        /// <summary>この球が、前へ出された振りか。</summary>
        internal bool LungeSwing => _swingSide == SwingSide.Lunge;
        private bool LungeOn => LungeSwing && FnOn;

        /// <summary>当たるまでに、前の足と腰が投手側へ余分に出る量[m]と、腰の沈み[m]。</summary>
        private (float Foot, float Hips, float Sink) LungeNow(float t)
        {
            if (!LungeSwing) return (0f, 0f, 0f);
            float body = Ssr(LgHipsFrom, LgHipsTo, t);
            return (LgStrideM * Ssr(_stepInAt, Mathf.Max(StepInLand, _stepInAt + StepInMinSec), t), LgHipsM * body, -LgSinkM * body);
        }

        // 当たる瞬間の握りの実測値の、ふつうの振りからのずれ[m]（ステージの座標・右打者）。空振り・当てる球
        private static readonly Vector3 LgGripAtMiss = new(0.04f, -0.15f, 0.30f), LgGripAtHit = new(-0.03f, -0.16f, 0.28f);
        private Vector3 LungeGripShift(float k)
        {
            if (!LungeSwing) return Vector3.zero; var v = Vector3.Lerp(LgGripAtMiss, LgGripAtHit, k); return new Vector3(_batter.Mirrored ? -v.x : v.x, v.y, v.z);
        }

        /// <summary>空振りでバットを通す所。早く振り出しているので、体の前で球の下を通す。</summary>
        private Vector3 LungeMissPoint(Vector3 p) => LungeSwing ? new Vector3(p.x, p.y, LgMissAheadM) : p;

        /// <summary>当たるまでの、上体の突っ込み。</summary>
        private void LungeLeanIn()
        {
            if (!LungeSwing || FnOn || _batter.Clip != _swingMissClip || BatterOnOwnIdle) return;
            LungeLean(LgLeanPre * Ssr(LgHipsFrom, LgHipsTo, _batter.Time), 0f);
        }

        private void LungeLean(float deg, float headDeg)
        {
            var an = _batter.Animator; var root = _root.transform; var outward = root.right * (_batter.Mirrored ? 1f : -1f);
            var axis = Vector3.Cross(Vector3.up, (root.forward - outward * LgLeanPlate).normalized);
            void Tilt(HumanBodyBones bone, float d) { var b = an.GetBoneTransform(bone); if (b != null && d != 0f) b.rotation = Quaternion.AngleAxis(d, axis) * b.rotation; }
            var head = an.GetBoneTransform(HumanBodyBones.Head); var face = head.rotation;
            Tilt(HumanBodyBones.Spine, deg * 0.55f); Tilt(HumanBodyBones.Chest, deg * 0.45f);
            head.rotation = Quaternion.AngleAxis(headDeg, axis) * face;   // 顔は球を見たまま
        }

        /// <summary>当たった後の足腰: 前の足は踏んだまま、後ろの足はつま先を残して、膝から地面へ落ちる。</summary>
        private void LungeBody()
        {
            float t = _finT; var an = _batter.Animator; Transform B(HumanBodyBones b) => an.GetBoneTransform(b); var root = _root.transform; var up = Vector3.up;
            var hips = B(HumanBodyBones.Hips); var front = B(HumanBodyBones.LeftFoot); var rear = B(HumanBodyBones.RightFoot); var toe = B(HumanBodyBones.RightToes);
            var fThigh = B(HumanBodyBones.LeftUpperLeg); var fShin = B(HumanBodyBones.LeftLowerLeg); var rThigh = B(HumanBodyBones.RightUpperLeg); var rShin = B(HumanBodyBones.RightLowerLeg);
            if (!_lgSet)
            {
                _lgFront = root.InverseTransformPoint(front.position); _lgFrontR = Quaternion.Inverse(root.rotation) * front.rotation;
                _lgToe = root.InverseTransformPoint(toe.position); _lgAnkle = root.InverseTransformPoint(rear.position); _lgRearR = Quaternion.Inverse(root.rotation) * rear.rotation; _lgSet = true;
            }
            float fall = Mathf.Pow(Mathf.Clamp01((t - LgFallAt) / (LgKneeAt - LgFallAt)), 1.7f), settle = Ssr(LgKneeAt, LgSettleTo, t);   // 支えが抜けて落ちる＝だんだん速く
            float thigh = Vector3.Distance(rThigh.position, rShin.position), shin = Vector3.Distance(rShin.position, rear.position), footLen = Vector3.Distance(_lgAnkle, _lgToe);
            Vector3 fwd = root.forward, toe0 = root.TransformPoint(_lgToe), ankle0 = root.TransformPoint(_lgAnkle), toeW = toe0 + fwd * (LgDragM * Ssr(0f, LgKneeAt + 0.04f, t));

            // 後ろの足: 体に引かれてつま先が地面を擦り、かかとが上がり切る
            var stand = (ankle0 - toe0).normalized; var tucked = (up * 0.95f - fwd * 0.30f).normalized; var sole = Vector3.Slerp(stand, tucked, fall);
            var ankle = toeW + sole * footLen; var rearRot = Quaternion.FromToRotation(stand, sole) * (root.rotation * _lgRearR);
            // 膝が着く場所から、腰の置き場所を決める
            float ground = root.position.y, h = ankle.y - (ground + LgKneeY); var kneel = new Vector3(ankle.x, ground + LgKneeY, ankle.z) + fwd * Mathf.Sqrt(Mathf.Max(0.01f, shin * shin - h * h));
            var th = LgThighFwdDeg * Mathf.Deg2Rad; var seat = kneel + (up * Mathf.Cos(th) + fwd * Mathf.Sin(th)) * (thigh * 0.995f) - up * (LgSettleM * settle);
            hips.position += Vector3.Lerp(rThigh.position, seat, fall) - rThigh.position;
            var toFront = root.TransformPoint(_lgFront);
            float leg = Vector3.Distance(fThigh.position, fShin.position) + Vector3.Distance(fShin.position, front.position);
            for (int i = 0; i < 4; i++) { float over = Vector3.Distance(fThigh.position, toFront) - leg * WpLegReach; if (over > 0f) hips.position -= up * over; }

            float lean = Mathf.Lerp(Mathf.Lerp(LgLeanPre, LgLean, Ssr(0f, LgKneeAt, t)), LgLeanEnd, settle);
            LungeLean(lean, 16f * settle);

            var outward = root.right * (_batter.Mirrored ? 1f : -1f);
            DuelIk.TwoBoneIk(fThigh, fShin, front, toFront, 0f, (fwd + up * 0.6f - outward * 0.10f).normalized); front.rotation = root.rotation * _lgFrontR;
            DuelIk.TwoBoneIk(rThigh, rShin, rear, ankle, 0f, (fwd - up * 0.15f).normalized); rear.rotation = rearRot;
            _lgToeEnd = root.InverseTransformPoint(toe.position); _lgFrontREnd = _lgFrontR; _lgRearREnd = Quaternion.Inverse(root.rotation) * rearRot;
        }

        /// <summary>前の手1本で振り切る間の、握りの場所。前の肩から腕を伸ばしたまま、投手側から背中側へ回し、膝が着いた後に少し下がる。</summary>
        private Vector3 LungeGrip(Vector3 grip, float k)
        {
            float t = _finT; var an = _batter.Animator; Vector3 P(HumanBodyBones b) => an.GetBoneTransform(b).position; var root = _root.transform; var s = P(HumanBodyBones.LeftUpperArm);
            float arm = Vector3.Distance(s, P(HumanBodyBones.LeftLowerArm)) + Vector3.Distance(P(HumanBodyBones.LeftLowerArm), P(HumanBodyBones.LeftHand));
            float yaw = Mathf.Lerp(LgHand0, LgHand1, Ssr(0.02f, LgSec - 0.04f, t));
            float high = Mathf.Lerp(Mathf.Lerp(-0.20f, LgHandUp, Ssr(0.02f, 0.28f, t)), LgHandEnd, Ssr(LgKneeAt, LgSettleTo, t));
            var dir = root.TransformDirection(Quaternion.Euler(0f, yaw * (_batter.Mirrored ? -1f : 1f), 0f) * Vector3.forward); float flat = Mathf.Sqrt(Mathf.Max(0.05f, arm * arm * LgReach * LgReach - high * high));
            return Vector3.Lerp(grip, s + dir * flat + root.up * high, k);
        }

        /// <summary>後ろの手がバットに掛かっている割合（1=握っている 0=離れている）。構えへ戻る途中で握り直す。</summary>
        private float LungeRearOnBat => LungeOn ? 1f - Ssr(LgLetGoAt, LgLetGoBy, _finT) : LungeReturning ? Ssr(0.18f, 0.48f, 1f - FnReturn) : 1f;
        private bool LungeReturning => _lgPosed && !BuntReturning && FnReturn > 0f;

        /// <summary>離れた後ろの手: 体の前で下へ流れ、膝が着くころに体を支えるように低く出す。</summary>
        private void LungeFreeArm()
        {
            float t = _finT; var an = _batter.Animator; var root = _root.transform; var outward = root.right * (_batter.Mirrored ? 1f : -1f);
            var ua = an.GetBoneTransform(HumanBodyBones.RightUpperArm); var la = an.GetBoneTransform(HumanBodyBones.RightLowerArm); var hd = an.GetBoneTransform(HumanBodyBones.RightHand);
            Vector3 fwd = root.forward, up = Vector3.up, plate = -outward; float low = Ssr(0.10f, LgKneeAt, t), rest = Ssr(LgKneeAt, LgSettleTo, t);
            var open = fwd * 0.40f + plate * 0.16f - up * 0.18f; var down = fwd * 0.22f + plate * 0.27f - up * 0.37f; var hang = fwd * 0.15f + plate * 0.25f - up * 0.42f;
            var to = ua.position + Vector3.Lerp(Vector3.Lerp(open, down, low), hang, rest);
            DuelIk.TwoBoneIk(ua, la, hd, to, 0f, (plate * 0.8f - up * 0.5f - fwd * 0.35f).normalized);
            var mid = an.GetBoneTransform(HumanBodyBones.RightMiddleProximal); hd.rotation = Quaternion.FromToRotation(mid.position - hd.position, hd.position - la.position) * hd.rotation;
            HbHand(an, false, HandShapes.Rest, 1f - LungeRearOnBat);
        }

        /// <summary>立ち上がって構えへ戻る間の足。その場で後ろの足の裏を着けて立ち、後ろの足・前の足の順に持ち上げて踏み直す（寄せるだけだと地面を滑る）。</summary>
        private void LungeFeetBack(Animator an, float k, Vector3 front1, Quaternion frontR1, Vector3 toe1, Quaternion rearR1)
        {
            float u = 1f - k; var root = _root.transform; Transform B(HumanBodyBones b) => an.GetBoneTransform(b);
            var rear = B(HumanBodyBones.RightFoot); var toe = B(HumanBodyBones.RightToes); var front = B(HumanBodyBones.LeftFoot);
            float flat = Ssr(0f, 0.45f, u), back = Ssr(0.30f, 0.70f, u), step = Ssr(0.55f, 0.98f, u);
            rear.rotation = Quaternion.Slerp(root.rotation * _lgRearREnd, rearR1, flat); var off = toe.position - rear.position; var rearRot = rear.rotation;
            var ankle = Vector3.Lerp(root.TransformPoint(_lgToeEnd), toe1, back) + Vector3.up * (Mathf.Sin(back * Mathf.PI) * 0.06f) - off;
            DuelIk.TwoBoneIk(B(HumanBodyBones.RightUpperLeg), B(HumanBodyBones.RightLowerLeg), rear, ankle, 0f); rear.rotation = rearRot;
            var from = root.TransformPoint(_finFeet[0]); var at = Vector3.Lerp(from, front1, step) + Vector3.up * (Mathf.Sin(step * Mathf.PI) * 0.09f);
            DuelIk.TwoBoneIk(B(HumanBodyBones.LeftUpperLeg), B(HumanBodyBones.LeftLowerLeg), front, at, 0f); front.rotation = Quaternion.Slerp(root.rotation * _lgFrontREnd, frontR1, step);
        }
    }
}
