using System.Collections.Generic;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline.Playback;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 誰が捕るか曖昧なフライ（右中間・左中間・内野と外野の間・内野どうし）で、捕る野手が両手を広げて「オーライ」と声をかけ、追ってきた
    /// もう1人が手前で止まって譲る（design-18 §4.5-㊹）。1人で捕るフライでは手を広げない（オーナー指摘 2026-12-30「複数の野手が集まるとこでされるイメージ」）。
    ///
    /// <para>engine の道は、滞空が何秒でも捕る約0.4秒前に着くよう野手をゆっくり動かし、ほかの野手は決まった場所へ数m動くだけ。ここでは、
    /// 捕る野手を普通の速さで走らせて先に着かせ、2人目には追ってこさせる（<b>絵だけ</b>。捕る野手・時刻・場所・判定は変えない）。</para>
    /// <para>落とす打球でも同じように手を広げる＝手を広げた時点では、捕れるかどうかが分からない。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        private const float FcRunMps = 6.2f, FcRunPadSeconds = 0.45f;          // 落下点へ走る速さと、走り出し・止まりのぶん
        private const float FcShareLate = 0.5f;                                // 2人目が、捕る時刻からこの秒数の遅れまでで落下点に着けるなら「曖昧なフライ」
        private const float FcWaitMin = 1.2f, FcWaitMax = 1.9f;                // 着いてから捕るまで: これより短ければ声をかけない・これより長くは待たない[s]
        private const float FcRaiseLead = 0.80f;                               // 捕る何秒前に、捕る構えへ移るか
        private const float FcFromBeforeArrive = 0.15f, FcSpread = 0.45f, FcFold = 0.38f;   // 手を広げ始め（着く前）・広げ切るまで・捕る構えへ溶かす[s]
        private const float FcTurnDegPerSec = 260f;                            // 球のほうへ向き直る速さ
        private const float FcWavePeriod = 0.62f;                              // 「オーライ」1回の長さ[s]
        private const float FcHearSeconds = 0.75f, FcGapM = 3.6f;              // 2人目が、声を聞いてから止まり切るまで・これより近くへは寄らない[m]
        private const float FcLookFrom = 1.2f;                                 // 声をかける何秒前から球を見上げるか

        private struct FlyCallPlan { public bool On; public FieldPosition Who, Second; public float TRun, T0, TFold, TCatch, TStop; }
        private FlyCallPlan _fc;
        private Vector3 _fcPosedHips; private Quaternion _fcPosedSpine;

        /// <summary>見比べ用: 声をかけない（engine の道のまま）。</summary>
        internal static bool FlyCallOff;

        /// <summary>捕球の予定から、2人とも捕りに行けるフライを選び、捕る野手を先に着かせ、2人目に追わせた道を返す。無ければ元のまま。</summary>
        private PlaybackPlay FlyCallPath(PlaybackPlay play)
        {
            _fc = default; if (FlyCallOff || play.Moves == null) return play;
            foreach (var e in _catchEvents)
            {
                if (!e.UnderFly.On || !play.Moves.TryGetValue(e.Pos, out var legs) || legs == null) continue;
                int k = -1; for (int i = 0; i < legs.Count; i++) if (legs[i].T0 < e.TCatch && (k < 0 || legs[i].T1 > legs[k].T1)) k = i;
                if (k < 0) continue;
                var leg = legs[k]; var land = new Vector2((float)leg.To.X, (float)leg.To.Y); float start = (float)leg.T0, run = (land - FcAt(play, e.Pos, start)).magnitude / FcRunMps + FcRunPadSeconds;
                // 近い打球は、見上げながらゆっくり寄る（早く着いて立ち止まらない）
                float arrive = Mathf.Max(Mathf.Min((float)leg.T1, start + run), e.TCatch - FcWaitMax); if (e.TCatch - arrive < FcWaitMin) return play;
                if (!FindSharer(play, e.Pos, land, start, e.TCatch, out var second)) return play;

                float call = Mathf.Max(0f, arrive - FcFromBeforeArrive), stop = Mathf.Min(call + FcHearSeconds, e.TCatch - 0.4f);
                var from = FcAt(play, second, start); var away = (from - land).sqrMagnitude < 0.25f ? -land.normalized : (from - land).normalized;
                float reach = FcRunMps * Mathf.Max(0f, stop - start - FcRunPadSeconds), gap = Mathf.Max(FcGapM, (from - land).magnitude - reach); var to = land + away * gap;
                var chase = new List<PlaybackMove> { new(start, stop, new PlaybackVec(to.x, to.y)) };
                if (play.Moves.TryGetValue(second, out var was) && was != null) foreach (var m in was) if (m.T0 >= e.TCatch) chase.Add(m);

                var moves = new Dictionary<FieldPosition, IReadOnlyList<PlaybackMove>>(); foreach (var kv in play.Moves) moves[kv.Key] = kv.Value;
                moves[e.Pos] = new List<PlaybackMove>(legs) { [k] = leg with { T1 = arrive } }; moves[second] = chase;
                _fc = new FlyCallPlan { On = true, Who = e.Pos, Second = second, TRun = start, T0 = call, TFold = e.TCatch - FcRaiseLead, TCatch = e.TCatch, TStop = stop };
                return play with { Moves = moves };
            }
            return play;
        }

        private static Vector2 FcAt(PlaybackPlay play, FieldPosition pos, float t) { var p = PlaybackEvaluator.FielderAt(play, pos, t).Pos; return new Vector2((float)p.X, (float)p.Y); }

        /// <summary>捕る野手のほかに、ほぼ同時に落下点へ着ける野手。このプレーで送球を受ける・投げる野手は、持ち場を離れさせない。</summary>
        private static bool FindSharer(PlaybackPlay play, FieldPosition who, Vector2 land, float start, float tc, out FieldPosition second)
        {
            second = who; float best = FcShareLate;
            foreach (var pos in AllFieldPositions)
            {
                if (pos == who) continue;
                bool busy = false; foreach (var b in play.Ball) if (b is EndpointBallSegment seg && (seg.ToRole == pos || seg.FromRole == pos || TakesUnnamedBall(play, seg, pos, tc))) { busy = true; break; }
                float late = start + (FcAt(play, pos, start) - land).magnitude / FcRunMps + FcRunPadSeconds - tc; if (busy || late > best) continue;
                best = late; second = pos;
            }
            return second != who;
        }

        /// <summary>捕った後に動く球で受け手の名前が無いものは、いちばん近い野手が受ける（<see cref="NearestFielder"/>）＝その野手も持ち場を離れさせない。</summary>
        private static bool TakesUnnamedBall(PlaybackPlay play, EndpointBallSegment seg, FieldPosition pos, float tc)
        {
            if (seg.ToRole != null || seg.T0 < tc - 0.05f) return false;
            var end = seg.At(seg.T1 - seg.T0); return NearestFielder(play, (float)seg.T1, end.X, end.Y) == pos;
        }

        /// <summary>落下点で待つ野手と、譲った野手は、立って見ている（守備の構えへしゃがまない）。</summary>
        private bool FlyCallStands(FieldPosition pos, float t) => _fc.On && t < _fc.TCatch + 1.5f && (pos == _fc.Who && t > _fc.TRun + 0.2f || pos == _fc.Second && t > _fc.TRun + 0.2f);

        /// <summary>声をかける直前は、止まりかけても立ち姿へ切り替えない（すぐ後に捕る収録へつなぐので、つなぎが2つ重なって手が跳ぶ）。</summary>
        private bool FlyCallKeepsStride(FieldPosition pos, float t) => _fc.On && pos == _fc.Who && t > _fc.T0 - 0.6f && t < _fc.T0 + 0.1f;

        /// <summary>走りと立ち姿の上から、両手を広げて見上げる形へ直す。骨が前に直した形のままなら何もしない。左投げは鏡を外した空間で組む。</summary>
        private void PoseFlyCall(float t)
        {
            if (!_fc.On || _root == null) return;
            FlyCallWatch(t);
            if (t < _fc.T0 - FcLookFrom || t > _fc.TFold + FcFold) return;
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
            float open = Ease01(_fc.T0, _fc.T0 + FcSpread, t), fold = Ease01(_fc.TFold, _fc.TFold + FcFold, t), w = open * (1f - fold), look = Ease01(_fc.T0 - FcLookFrom, _fc.T0 - FcLookFrom + 0.5f, t) * (1f - Ease01(_fc.TFold, _fc.TFold + 0.2f, t));
            var up = _root.transform.up; var right = Vector3.ProjectOnPlane(ra.position - la.position, up).normalized; var fwd = Vector3.Cross(right, up);
            float beat = 2f * Mathf.PI * (t - _fc.T0 - FcSpread) / FcWavePeriod, wave = Mathf.Sin(beat) * Ease01(_fc.T0 + 0.2f, _fc.T0 + FcSpread + 0.1f, t);

            // 胸を張って見上げる
            RotateBone(a, HumanBodyBones.Spine, right, -5f * w); RotateBone(a, HumanBodyBones.Chest, right, -5f * w);
            for (int k = 0; k < 2 && w > 0f; k++)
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

            FlyCallFace(a, t, look, fwd);
        }

        private Quaternion _fcWatchedHead;

        /// <summary>譲る野手は、追いながら・止まってからも球を見上げる。</summary>
        private void FlyCallWatch(float t)
        {
            var a = FielderActor(_fc.Second); var head = a?.Animator != null ? a.Animator.GetBoneTransform(HumanBodyBones.Head) : null; if (head == null || t < _fc.TStop - 0.6f || t > _fc.TCatch + 0.1f) return;
            if (Mathf.Abs(Quaternion.Dot(head.localRotation, _fcWatchedHead)) > 0.9999999f) return;
            var node = a.Mirrored ? a.MirrorNode : null; var mirrored = node != null ? node.localScale : Vector3.one; if (node != null) node.localScale = Vector3.one;
            try
            {
                Transform la = a.Animator.GetBoneTransform(HumanBodyBones.LeftUpperArm), ra = a.Animator.GetBoneTransform(HumanBodyBones.RightUpperArm); var up = _root.transform.up;
                FlyCallFace(a, t, 0.85f * Ease01(_fc.TStop - 0.6f, _fc.TStop - 0.1f, t) * (1f - Ease01(_fc.TCatch - 0.1f, _fc.TCatch + 0.1f, t)), Vector3.Cross(Vector3.ProjectOnPlane(ra.position - la.position, up).normalized, up));
            }
            finally { if (node != null) node.localScale = mirrored; }
            _fcWatchedHead = head.localRotation;
        }

        /// <summary>顔で球を追う。</summary>
        private void FlyCallFace(Actor a, float t, float look, Vector3 fwd)
        {
            var head = a.Animator.GetBoneTransform(HumanBodyBones.Head);
            var b = PlaybackEvaluator.BallAt(_fieldPlay, Mathf.Min(t, _fc.TCatch - 0.01f)); if (!b.HasValue || head == null) return;
            FaceToward(a, _root.transform.TransformPoint(new Vector3((float)b.Value.X * MirrorSign(a), a.GroundY + (float)b.Value.H, (float)b.Value.Y)) - head.position, look, fwd);
        }

        /// <summary>顔を向ける。首は胸の向きから左右60度・上へ55度まで。左投げは鏡を外した空間の向きで渡す。</summary>
        private void FaceToward(Actor a, Vector3 to, float look, Vector3 fwd)
        {
            Transform head = a.Animator.GetBoneTransform(HumanBodyBones.Head), neck = a.Animator.GetBoneTransform(HumanBodyBones.Neck); if (head == null || neck == null || look <= 0f) return;
            var up = _root.transform.up; var flat = Vector3.ProjectOnPlane(to, up); if (flat.sqrMagnitude < 1e-3f) flat = fwd;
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

        internal FieldPosition FlyCallSecondForTest => _fc.Second;

        /// <summary>検査・撮影用: 声をかける予定（野手・手を広げ始め・捕る構えへ移る・捕る時刻）。無ければ null。</summary>
        internal (FieldPosition Who, float From, float Fold, float Catch)? FlyCallForTest => _fc.On ? (_fc.Who, _fc.T0, _fc.TFold, _fc.TCatch) : null;
    }
}
