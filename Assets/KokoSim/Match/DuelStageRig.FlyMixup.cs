using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline.Playback;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// お見合い（design-18 §4.5-㊺）: 2人とも捕れるフライを譲り合い、間に落とす。起きるかどうか・誰と誰か・2人の足取りは engine が決める
    /// （<see cref="PlaybackPlay.MixupBy"/>）。ここは立ち姿と顔とグラブだけ: 見上げて寄る → 手前で止まってグラブを出しかける →
    /// 落ちる直前に顔を見合わせる → 落ちた球を見る。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        private const float MxLookFrom = 1.6f;                          // 落ちる何秒前から見上げるか
        private const float MxGlanceFrom = 0.55f, MxGlanceTurn = 0.22f; // 落ちる何秒前に顔を見合わせるか・首を回す長さ
        private const float MxDropLook = 0.18f;                         // 落ちてから球へ目を移すまで
        private const float MxFollowTo = 1.5f;                          // 拾わない方が、落ちた球を目で追う長さ
        private const float MxHandsFrom = 1.1f, MxHandsFull = 0.45f, MxHandsDown = 0.35f;   // グラブを出しかける・下ろす[s]
        private const float MxStandFrom = 0.6f, MxStandTo = 0.30f;      // 立ち姿で待つ区間（落ちる前・落ちた後）

        private readonly Quaternion[] _mxPosedHead = new Quaternion[2];

        /// <summary>お見合いで立ち止まっている野手か（守備の構えへしゃがまない）。</summary>
        private bool MixupStands(FieldPosition pos, float t)
            => _fieldPlay is { MixupLandAt: { } land } p && (pos == p.MixupBy || pos == p.MixupWith) && t > land - MxStandFrom && t < land + MxStandTo;

        /// <summary>
        /// お見合いの立ち姿。Type04（ショートと一塁手の割り当て）は額に手をかざす仕草が入っていて、落とした後もそのまま立ってしまうので使わない。
        /// 2人が同じ収録にならないよう分ける。お見合いの2人でなければ null。
        /// </summary>
        private AnimationClip MixupIdleClip(FieldPosition pos)
        {
            if (_fieldPlay is not { MixupLandAt: { } } p || (pos != p.MixupBy && pos != p.MixupWith)) return null;
            return LoadClip(PostHomeRunIdleClipNames[pos == p.MixupBy ? 0 : 1]);
        }

        /// <summary>2人の顔とグラブを、走りと立ち姿の上から直す。骨が前に直した形のままなら何もしない。</summary>
        private void PoseFlyMixup(float t)
        {
            if (_fieldPlay is not { MixupBy: { } by, MixupWith: { } with, MixupLandAt: { } land } || t < land - MxLookFrom || t > land + MxFollowTo + 0.3f) return;
            MixupBody(FielderActor(by), FielderActor(with), 0, MixupPicksUp(by, (float)land), (float)(t - land), t);
            MixupBody(FielderActor(with), FielderActor(by), 1, MixupPicksUp(with, (float)land), (float)(t - land), t);
        }

        /// <summary>止まっている間の体の向き＝落下点。間に落ちるので、2人は球をはさんで向かい合う。</summary>
        private bool TryMixupYaw(FieldPosition pos, float t, PlaybackVec here, out float yaw)
        {
            yaw = 0f;
            if (!MixupStands(pos, t) || PlaybackEvaluator.BallAt(_fieldPlay, _fieldPlay.MixupLandAt!.Value) is not { } b) return false;
            float dx = (float)(b.X - here.X), dz = (float)(b.Y - here.Y);
            if (dx * dx + dz * dz < 0.04f) return false;
            yaw = Mathf.Atan2(dx, dz) * Mathf.Rad2Deg;
            return true;
        }

        /// <summary>落ちた後に動く方か（engine の足取り。球を拾う、または塁に入る）。</summary>
        private bool MixupPicksUp(FieldPosition pos, float land)
        {
            if (!_fieldPlay.Moves.TryGetValue(pos, out var moves)) return false;
            foreach (var m in moves) if (m.T0 > land) return true;
            return false;
        }

        private void MixupBody(Actor a, Actor other, int k, bool picksUp, float u, float t)
        {
            if (a?.Animator == null || other?.Animator == null) return;
            Transform B(HumanBodyBones b) => a.Animator.GetBoneTransform(b);
            Transform head = B(HumanBodyBones.Head), la = B(HumanBodyBones.LeftUpperArm), ra = B(HumanBodyBones.RightUpperArm), chest = B(HumanBodyBones.Chest); if (head == null || la == null || ra == null || chest == null) return;
            if (Mathf.Abs(Quaternion.Dot(head.localRotation, _mxPosedHead[k])) > 0.9999999f) return;
            var him = _root.transform.InverseTransformPoint(other.Animator.GetBoneTransform(HumanBodyBones.Head).position);
            var node = a.Mirrored ? a.MirrorNode : null; var mirrored = node != null ? node.localScale : Vector3.one; if (node != null) node.localScale = Vector3.one;
            try
            {
                float mir = MirrorSign(a); var up = _root.transform.up; var right = Vector3.ProjectOnPlane(ra.position - la.position, up).normalized; var fwd = Vector3.Cross(right, up);
                // グラブを顔の前へ出しかけて、止める
                float hands = 0.75f * Ease01(-MxHandsFrom, -MxHandsFrom + MxHandsFull, u) * (1f - Ease01(-0.05f, -0.05f + MxHandsDown, u));
                if (hands > 0f)
                    for (int s = 0; s < 2; s++)
                    {
                        bool left = s == 0; var arm = left ? la : ra; var fore = B(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm); var hand = B(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand); if (fore == null || hand == null) continue;
                        var goal = chest.position + fwd * 0.34f + right * (left ? -0.10f : 0.12f) + up * (left ? 0.30f : 0.20f); var elbow = (-up * 0.8f + right * (left ? -0.5f : 0.5f)).normalized;
                        DuelIk.TwoBoneIk(arm, fore, hand, Vector3.Lerp(hand.position, goal, hands), 0f, Vector3.Slerp((fore.position - arm.position).normalized, elbow, hands));
                    }
                // 顔: 球 → 相手 → 落ちた球
                var b = PlaybackEvaluator.BallAt(_fieldPlay, t); if (!b.HasValue) return;
                Vector3 At(Vector3 p) => _root.transform.TransformPoint(new Vector3(p.x * mir, p.y, p.z));
                var ball = At(new Vector3((float)b.Value.X, a.GroundY + (float)b.Value.H, (float)b.Value.Y)) - head.position; var mate = At(him) - head.position;
                float lookTo = picksUp ? 0.4f : MxFollowTo;   // 拾う方は拾う収録へ顔を返す。拾わない方は球を目で追い続ける
                float glance = Ease01(-MxGlanceFrom, -MxGlanceFrom + MxGlanceTurn, u) * (1f - Ease01(MxDropLook, MxDropLook + 0.2f, u));
                FaceToward(a, Vector3.Slerp(ball.normalized, mate.normalized, glance), 0.9f * Ease01(-MxLookFrom, -MxLookFrom + 0.5f, u) * (1f - Ease01(lookTo, lookTo + 0.3f, u)), fwd);
            }
            finally { if (node != null) node.localScale = mirrored; }
            _mxPosedHead[k] = head.localRotation;
        }

        /// <summary>検査用: 2人の顔の向きと、相手・球へのずれ[度]。</summary>
        internal (float ToMateDeg, float ToBallDeg) MixupFaceForTest(FieldPosition who, FieldPosition mate)
        {
            var a = FielderActor(who); var root = _root.transform; Vector3 P(FieldPosition p) => root.InverseTransformPoint(FielderActor(p).Animator.GetBoneTransform(HumanBodyBones.Head).position);
            var face = root.InverseTransformDirection(a.Animator.GetBoneTransform(HumanBodyBones.Head).TransformDirection(a.HeadFwdLocal)); var b = PlaybackEvaluator.BallAt(_fieldPlay, _fieldT); var me = P(who);
            return (Vector3.Angle(face, P(mate) - me), b.HasValue ? Vector3.Angle(face, new Vector3((float)b.Value.X, (float)b.Value.H, (float)b.Value.Y) - me) : 180f);
        }
    }
}
