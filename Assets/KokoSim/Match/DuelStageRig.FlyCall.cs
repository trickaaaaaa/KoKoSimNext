using System.Collections.Generic;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline.Playback;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 余裕のあるフライで、先に落下点へ入り、両手を広げて「オーライ」と声をかけてから捕る（design-18 §4.5-㊹）。
    ///
    /// <para>engine の道は、滞空が4秒でも6秒でも捕る約0.4秒前に着くよう、野手をゆっくり動かす。ここでは普通の速さで走らせて先に着かせる
    /// （<b>絵だけ</b>。捕る時刻・場所・判定は変えない）。走っても間に合うだけの打球は、engine の道のまま。</para>
    /// <para>落とす打球でも同じように手を広げる＝手を広げた時点では、捕れるかどうかが分からない。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        private const float FcRunMps = 6.2f, FcRunPadSeconds = 0.45f;          // 落下点へ走る速さと、走り出し・止まりのぶん
        private const float FcWaitMin = 1.4f, FcWaitMax = 2.1f;                // 着いてから捕るまで: これより短ければ声をかけない・これより長くは待たない[s]
        private const float FcRaiseLead = 0.95f;                               // 捕る何秒前に、捕る構えへ移るか
        private const float FcFromBeforeArrive = 0.45f, FcSpread = 0.42f, FcFold = 0.40f;   // 手を広げ始め（着く前）・広げ切るまで・捕る構えへ溶かす[s]
        private const float FcTurnDegPerSec = 260f;                            // 球のほうへ向き直る速さ
        private const float FcWavePeriod = 0.62f;                              // 「オーライ」1回の長さ[s]

        private struct FlyCallPlan { public bool On; public FieldPosition Who; public float T0, TFold, TCatch; }
        private FlyCallPlan _fc;
        private Vector3 _fcPosedHips; private Quaternion _fcPosedSpine;

        /// <summary>見比べ用: 声をかけない（engine の道のまま）。</summary>
        internal static bool FlyCallOff;

        /// <summary>捕球の予定から、声をかける余裕のある打球を選び、走りを先に終わらせた道を返す。余裕が無ければ元のまま。</summary>
        private PlaybackPlay FlyCallPath(PlaybackPlay play)
        {
            _fc = default; if (FlyCallOff || play.Moves == null) return play;
            foreach (var e in _catchEvents)
            {
                if (!e.UnderFly.On || !play.Moves.TryGetValue(e.Pos, out var legs) || legs == null) continue;
                int k = -1; for (int i = 0; i < legs.Count; i++) if (legs[i].T0 < e.TCatch && (k < 0 || legs[i].T1 > legs[k].T1)) k = i;
                if (k < 0) continue;
                var leg = legs[k]; var from = PlaybackEvaluator.FielderAt(play, e.Pos, leg.T0).Pos;
                float run = Mathf.Sqrt((float)((leg.To.X - from.X) * (leg.To.X - from.X) + (leg.To.Y - from.Y) * (leg.To.Y - from.Y))) / FcRunMps + FcRunPadSeconds;
                float arrive = Mathf.Min((float)leg.T1, Mathf.Max((float)leg.T0 + run, e.TCatch - FcWaitMax)); if (e.TCatch - arrive < FcWaitMin) return play;
                var path = new List<PlaybackMove>(legs) { [k] = leg with { T1 = arrive } };
                var moves = new Dictionary<FieldPosition, IReadOnlyList<PlaybackMove>>(); foreach (var kv in play.Moves) moves[kv.Key] = kv.Value; moves[e.Pos] = path;
                _fc = new FlyCallPlan { On = true, Who = e.Pos, T0 = Mathf.Max(0f, Mathf.Max(arrive, e.TCatch - FcWaitMax) - FcFromBeforeArrive), TFold = e.TCatch - FcRaiseLead, TCatch = e.TCatch };
                return play with { Moves = moves };
            }
            return play;
        }

        /// <summary>走りと立ち姿の上から、両手を広げて見上げる形へ直す。骨が前に直した形のままなら何もしない。左投げは鏡を外した空間で組む。</summary>
        private void PoseFlyCall(float t)
        {
            if (!_fc.On || _root == null || t < _fc.T0 || t > _fc.TFold + FcFold) return;
            var a = FielderActor(_fc.Who); if (a?.Animator == null) return;
            var hips = a.Animator.GetBoneTransform(HumanBodyBones.Hips); var spine = a.Animator.GetBoneTransform(HumanBodyBones.Spine); if (hips == null || spine == null) return;
            if (hips.localPosition == _fcPosedHips && Mathf.Abs(Quaternion.Dot(spine.localRotation, _fcPosedSpine)) > 0.9999999f) return;
            var node = a.Mirrored ? a.MirrorNode : null; var mirrored = node != null ? node.localScale : Vector3.one; if (node != null) node.localScale = Vector3.one;
            try { FlyCallBody(a, t); } finally { if (node != null) node.localScale = mirrored; }
            _fcPosedHips = hips.localPosition; _fcPosedSpine = spine.localRotation;
        }

        private void FlyCallBody(Actor a, float t)
        {
            Transform B(HumanBodyBones b) => a.Animator.GetBoneTransform(b);
            Transform la = B(HumanBodyBones.LeftUpperArm), ra = B(HumanBodyBones.RightUpperArm), chest = B(HumanBodyBones.Chest), head = B(HumanBodyBones.Head), neck = B(HumanBodyBones.Neck);
            if (la == null || ra == null || chest == null || head == null || neck == null) return;
            float open = Ease01(_fc.T0, _fc.T0 + FcSpread, t), fold = Ease01(_fc.TFold, _fc.TFold + FcFold, t), w = open * (1f - fold), look = open * (1f - Ease01(_fc.TFold, _fc.TFold + 0.2f, t));
            var up = _root.transform.up; var right = Vector3.ProjectOnPlane(ra.position - la.position, up).normalized; var fwd = Vector3.Cross(right, up);
            float beat = 2f * Mathf.PI * (t - _fc.T0 - FcSpread) / FcWavePeriod, wave = Mathf.Sin(beat) * Ease01(_fc.T0 + 0.2f, _fc.T0 + FcSpread + 0.1f, t);

            // 胸を張って見上げる
            RotateBone(a, HumanBodyBones.Spine, right, -5f * w); RotateBone(a, HumanBodyBones.Chest, right, -5f * w);
            for (int k = 0; k < 2; k++)
            {
                bool left = k == 0; float s = left ? -1f : 1f; var arm = left ? la : ra; var fore = B(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm); var hand = B(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
                var mid = B(left ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal); var index = B(left ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal); var little = B(left ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal);
                if (fore == null || hand == null) continue;
                RotateBone(a, left ? HumanBodyBones.LeftShoulder : HumanBodyBones.RightShoulder, fwd, (7f + 4f * wave) * s * w);
                float len = Vector3.Distance(arm.position, fore.position) + Vector3.Distance(fore.position, hand.position);
                var dir = (right * s * 0.94f + fwd * (0.22f + 0.06f * wave) + up * (0.10f + 0.20f * wave)).normalized;
                var goal = arm.position + dir * (len * 0.95f); var elbow = (-up * 0.7f - fwd * 0.5f).normalized; var was = hand.rotation;
                DuelIk.TwoBoneIk(arm, fore, hand, Vector3.Lerp(hand.position, goal, w), 0f, Vector3.Slerp((fore.position - arm.position).normalized, elbow, w));
                if (mid != null && index != null && little != null)
                {
                    var turned = hand.rotation; TurnHand(hand, mid, index, little, (dir + up * 0.12f).normalized, (fwd * 0.75f - up * 0.65f).normalized, 1f); hand.rotation = Quaternion.Slerp(turned, hand.rotation, w);
                }
            }

            // 顔は球を追う
            var b = PlaybackEvaluator.BallAt(_fieldPlay, Mathf.Min(t, _fc.TCatch - 0.01f)); if (!b.HasValue || look <= 0f) return;
            var to = _root.transform.TransformPoint(new Vector3((float)b.Value.X * MirrorSign(a), a.GroundY + (float)b.Value.H, (float)b.Value.Y)) - head.position; var flat = Vector3.ProjectOnPlane(to, up); if (flat.sqrMagnitude < 1e-3f) flat = fwd;
            float off = Mathf.Clamp(Vector3.SignedAngle(fwd, flat, up), -60f, 60f), rise = Mathf.Min(Mathf.Atan2(Vector3.Dot(to, up), flat.magnitude) * Mathf.Rad2Deg, 55f); var face = Quaternion.AngleAxis(off, up) * fwd;
            var want = Quaternion.AngleAxis(-rise, Vector3.Cross(up, face)) * face; var goalR = Quaternion.LookRotation(want, up) * Quaternion.Inverse(Quaternion.LookRotation(a.HeadFwdLocal, a.HeadUpLocal)); var had = head.rotation;
            neck.rotation = Quaternion.Slerp(Quaternion.identity, goalR * Quaternion.Inverse(had), 0.45f * look) * neck.rotation; head.rotation = Quaternion.Slerp(had, goalR, look);
        }

        /// <summary>検査用: 腰・頭・両手の位置（ステージ）、顔と胸の向きの球とのずれ[度]、グラブと球の距離[m]。</summary>
        internal (Vector3 Hips, Vector3 Head, Vector3 Left, Vector3 Right, float FaceOffDeg, float ChestOffDeg, float GloveToBall) FlyCallPoseForTest(FieldPosition pos)
        {
            var an = FielderActor(pos).Animator; var root = _root.transform; Vector3 P(HumanBodyBones b) => root.InverseTransformPoint(an.GetBoneTransform(b).position);
            Vector3 head = P(HumanBodyBones.Head), l = P(HumanBodyBones.LeftHand), r = P(HumanBodyBones.RightHand), ls = P(HumanBodyBones.LeftUpperArm), rs = P(HumanBodyBones.RightUpperArm); float mir = MirrorSign(FielderActor(pos));
            var b0 = PlaybackEvaluator.BallAt(_fieldPlay, _fieldT); var ball = b0.HasValue ? new Vector3((float)b0.Value.X, (float)b0.Value.H, (float)b0.Value.Y) : head;
            var face = root.InverseTransformDirection(an.GetBoneTransform(HumanBodyBones.Head).TransformDirection(FielderActor(pos).HeadFwdLocal)); var chest = Vector3.Cross(rs - ls, Vector3.up) * mir; var to = ball - head;
            return (P(HumanBodyBones.Hips), head, l, r, Vector3.Angle(face, to), Vector3.Angle(new Vector3(chest.x, 0f, chest.z), new Vector3(to.x, 0f, to.z)), Vector3.Distance(Vector3.Lerp(l, P(HumanBodyBones.LeftMiddleProximal), 0.8f), _ball != null ? root.InverseTransformPoint(_ball.transform.position) : ball));
        }

        internal Vector3 FielderHipsForTest(FieldPosition pos) { var a = FielderActor(pos); return a?.Animator == null ? Vector3.zero : _root.transform.InverseTransformPoint(a.Animator.GetBoneTransform(HumanBodyBones.Hips).position); }

        /// <summary>検査・撮影用: 声をかける予定（野手・手を広げ始め・捕る構えへ移る・捕る時刻）。無ければ null。</summary>
        internal (FieldPosition Who, float From, float Fold, float Catch)? FlyCallForTest => _fc.On ? (_fc.Who, _fc.T0, _fc.TFold, _fc.TCatch) : null;
    }
}
