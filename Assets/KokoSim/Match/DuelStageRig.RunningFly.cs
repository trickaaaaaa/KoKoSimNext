using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline.Playback;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 外野手が走りながら捕るフライ。走りの収録をそのまま流し（体の速さに合った歩数で進む）、その上で次を手で付ける:
    /// <list type="bullet">
    /// <item>体は球の真下でなく、走る先の半歩手前を通る＝球を、走る先の目の高さで捕る</item>
    /// <item>腕を振って走り、グラブは最後の0.4秒で出す。面は球の来る方、指は上</item>
    /// <item>顔は球を追い、グラブに入る所まで見る</item>
    /// <item>捕ったら胸の前へ引き寄せ、そのまま数歩進む</item>
    /// </list>
    /// 捕球の収録を体ごと流すと、収録の脚は秒速2〜3mでしか進まないのに体は6〜7mで進み、足が滑った。上半身だけ重ねると、走る後ろ側・
    /// 頭の横で捕る取りにくい姿勢になった（どちらもオーナー指摘 2027-01-02）。対象は engine が捕る瞬間まで減速しない形にした打球だけ。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        private struct RunFlyPlan
        {
            public bool On; public FieldPosition Who; public float TCatch;
            /// <summary>捕る点（stage）・走る向き・球を見る側（走る向きに直角）・球が来た方（単位・上向きを含む）・体をずらす量。</summary>
            public Vector3 Ball; public Vector2 Dir, Side; public Vector3 Come; public Vector2 Shift;
        }

        private RunFlyPlan _rf;
        private Vector3 _rfPosedHips;
        private Quaternion _rfPosedSpine;

        /// <summary>捕る点の、体の中心からの前（走る先）・横（球を見る側）[m]と高さ[m]（走って沈んだ目の高さ。正面から来る球は少し低い）。</summary>
        private const float RfAheadM = 0.50f, RfAsideM = 0.26f, RfHeightM = 1.55f, RfFrontHeightM = 1.42f;
        /// <summary>グラブと反対の側から来る球は、体が球の側へ傾くぶん、さらに横で捕る[m]（足さないと頭の逆側に出て、球から目を切っていた）。</summary>
        private const float RfBackhandM = 0.30f;
        /// <summary>体を寄せ始める・寄せ切る、元の道へ戻し始める・戻し切る（捕る瞬間からの秒）。</summary>
        private const float RfShiftFrom = -1.30f, RfShiftTo = -0.10f, RfShiftBack = 0.20f, RfShiftEnd = 1.30f;
        /// <summary>目を球からグラブへ移し始める・移し切る（最後の0.2秒は球が頭の横を大きく回るので、先回りしないと首が追いつかない）。</summary>
        private const float RfWatchGloveFrom = -0.30f, RfWatchGloveTo = -0.06f;
        /// <summary>球を見始める・見切る、目を切り始める・切る。</summary>
        private const float RfLookFrom = -1.20f, RfLookFull = -0.85f, RfLookOff = 0.22f, RfLookEnd = 0.60f;
        /// <summary>グラブを出し始める・出し切る。捕ってから胸へ引き始める・引き切る、走る腕へ戻し始める・戻し切る。</summary>
        private const float RfReachFrom = -0.42f, RfReachTo = -0.08f, RfPullFrom = 0.04f, RfPullTo = 0.34f, RfFreeFrom = 0.80f, RfFreeTo = 1.25f;
        /// <summary>胸を球の側へ開く角[度]。</summary>
        private const float RfOpenDeg = 30f;

        /// <summary>予定を立てる。<paramref name="come"/>＝球が来た方（捕る点から見て）。</summary>
        private void PlanRunningFly(PlaybackPlay play, FieldPosition who, float tc, ref Vector3 point, Vector3 come)
        {
            _rf = default; var q0 = PlaybackEvaluator.FielderAt(play, who, tc - 0.12f).Pos; var q1 = PlaybackEvaluator.FielderAt(play, who, tc - 0.02f).Pos; var at = PlaybackEvaluator.FielderAt(play, who, tc).Pos;
            var dir = new Vector2((float)(q1.X - q0.X), (float)(q1.Y - q0.Y)); var flat = new Vector2(come.x, come.z); if (dir.magnitude < 0.05f || flat.magnitude < 1e-3f) return;
            dir.Normalize(); flat.Normalize(); var left = new Vector2(-dir.y, dir.x); float s = Vector2.Dot(flat, left);
            // 真後ろ・真正面から来る球は、グラブの側で見る。横から来る球は、その側で見る
            float glove = MirrorSign(FielderActor(who)) < 0f ? -1f : 1f; float side = Mathf.Abs(s) < 0.2f ? glove : Mathf.Sign(s);
            point.y = Mathf.Lerp(RfHeightM, RfFrontHeightM, Mathf.InverseLerp(0.5f, 0.9f, Vector2.Dot(flat, dir)));
            float across = side != glove ? RfBackhandM * Mathf.InverseLerp(0.2f, 0.7f, Mathf.Abs(s)) : 0f;
            var want = dir * RfAheadM + left * side * (RfAsideM * (Vector2.Dot(flat, dir) > 0.8f ? 0.4f : 1f) + across);   // 正面から来る球は、ほぼ顔の前
            _rf = new RunFlyPlan
            {
                On = true, Who = who, TCatch = tc, Ball = point, Dir = dir, Side = left * side, Come = come.normalized,
                Shift = new Vector2(point.x - (float)at.X, point.z - (float)at.Y) - want,
            };
        }

        private Vector2 RunFlyShift(float t)
            => _rf.Shift * (t < _rf.TCatch + RfShiftBack ? Ease01(RfShiftFrom, RfShiftTo, t - _rf.TCatch) : 1f - Ease01(RfShiftBack, RfShiftEnd, t - _rf.TCatch));

        private void RunFlyPlace(Actor a, ref float x, ref float z)
        {
            if (!_rf.On || a != FielderActor(_rf.Who)) return; var s = RunFlyShift(_fieldT); x += s.x; z += s.y;
        }

        private Vector2 RunFlyBodyAt(float t) { var q = PlaybackEvaluator.FielderAt(_fieldPlay, _rf.Who, t).Pos; return new Vector2((float)q.X, (float)q.Y) + RunFlyShift(t); }
        private Vector3 RunFlyDir(Vector3 v, Actor a) => _root.transform.TransformDirection(new Vector3(v.x * MirrorSign(a), v.y, v.z));

        /// <summary>走りの収録の上から、捕る形を付ける。骨が前に付けた形のままなら何もしない。左投げは鏡を外した空間で骨を回す（<see cref="PoseStepOnBag"/> と同じ）。</summary>
        private void PoseRunningFly(float t)
        {
            if (!_rf.On || _root == null) return; float u = t - _rf.TCatch; if (u < RfLookFrom || u > RfFreeTo) return;
            for (int i = 0; i < _throwEvents.Count; i++) if (_throwEvents[i].From == _rf.Who && _throwEvents[i].Fired) return;   // 投げる収録に任せる
            var a = FielderActor(_rf.Who); if (a?.Animator == null) return;
            var hips = a.Animator.GetBoneTransform(HumanBodyBones.Hips); var spine = a.Animator.GetBoneTransform(HumanBodyBones.Spine); if (hips == null || spine == null) return;
            if (hips.localPosition == _rfPosedHips && Mathf.Abs(Quaternion.Dot(spine.localRotation, _rfPosedSpine)) > 0.9999999f) return;
            var node = a.Mirrored ? a.MirrorNode : null; var mirrored = node != null ? node.localScale : Vector3.one; if (node != null) node.localScale = Vector3.one;
            try { PoseRunFlyBody(a, t, u); RunFlyWatchBall(a, t, u); }
            finally { if (node != null) node.localScale = mirrored; }
            _rfPosedHips = hips.localPosition; _rfPosedSpine = spine.localRotation;
        }

        private static float RunFlyLook(float u) => Ease01(RfLookFrom, RfLookFull, u) * (1f - Ease01(RfLookOff, RfLookEnd, u));

        private void PoseRunFlyBody(Actor a, float t, float u)
        {
            Transform B(HumanBodyBones b) => a.Animator.GetBoneTransform(b); var up = _root.transform.up; Vector3 dir = RunFlyDir(new Vector3(_rf.Dir.x, 0f, _rf.Dir.y), a), side = RunFlyDir(new Vector3(_rf.Side.x, 0f, _rf.Side.y), a), come = RunFlyDir(_rf.Come, a);
            float open = RunFlyLook(u) * RfOpenDeg * Mathf.Sign(Vector3.SignedAngle(dir, side, up)); RotateBone(a, HumanBodyBones.Spine, up, open * 0.4f); RotateBone(a, HumanBodyBones.Chest, up, open * 0.6f);

            Transform la = B(HumanBodyBones.LeftUpperArm), le = B(HumanBodyBones.LeftLowerArm), lh = B(HumanBodyBones.LeftHand), lm = B(HumanBodyBones.LeftMiddleProximal), li = B(HumanBodyBones.LeftIndexProximal), ll = B(HumanBodyBones.LeftLittleProximal), spine = B(HumanBodyBones.Spine), chest = B(HumanBodyBones.Chest);
            if (la == null || le == null || lh == null || lm == null || li == null || ll == null || chest == null) return;
            float w = Ease01(RfReachFrom, RfReachTo, u) * (1f - Ease01(RfFreeFrom, RfFreeTo, u)); if (w <= 0f) return; float pull = Ease01(RfPullFrom, RfPullTo, u);

            // 捕る瞬間に球の所へ来る位置を、体と一緒に運ぶ。捕ったら胸の前へ
            var body = RunFlyBodyAt(t) - RunFlyBodyAt(_rf.TCatch); var goal = _root.transform.TransformPoint(new Vector3((_rf.Ball.x + body.x) * MirrorSign(a), a.GroundY + _rf.Ball.y, _rf.Ball.z + body.y));
            goal = Vector3.Lerp(goal, chest.position + dir * 0.30f + side * 0.04f + up * 0.02f, pull);
            var palm = Vector3.Slerp(come, (-dir + up * 0.4f).normalized, pull).normalized; var fingers = Vector3.ProjectOnPlane(Vector3.Slerp(up + dir * 0.35f, up * 0.5f + side * 0.6f, pull), palm).normalized;
            var elbow = (-up * 0.8f + side * 0.25f - dir * 0.2f).normalized;
            var was = lh.rotation; float len = Vector3.Distance(la.position, le.position) + Vector3.Distance(le.position, lh.position);
            TurnHand(lh, lm, li, ll, fingers, palm, 1f); var rot = lh.rotation;
            for (int pass = 0; pass < 3; pass++)
            {
                lh.rotation = rot; var wrist = goal - (lm.position - lh.position) * 0.5f; float lack = (wrist - la.position).magnitude - len * 0.97f; if (lack <= 0f) break;
                var arm = la.position - spine.position; var q = Quaternion.FromToRotation(arm, arm + (wrist - la.position).normalized * (lack * w)); spine.rotation = Quaternion.RotateTowards(Quaternion.identity, q, 20f) * spine.rotation;
            }
            lh.rotation = rot; var to = goal - (lm.position - lh.position) * 0.5f;
            DuelIk.TwoBoneIk(la, le, lh, Vector3.Lerp(lh.position, to, w), 0f, elbow); lh.rotation = Quaternion.Slerp(was, rot, w);
        }

        /// <summary>顔: 捕るまで球を追い、グラブに入る所を見て、行く先へ戻す（<see cref="StepWatchBall"/> と同じ回し方）。</summary>
        private void RunFlyWatchBall(Actor a, float t, float u)
        {
            float w = RunFlyLook(u); if (w <= 0f) return; Transform B(HumanBodyBones b) => a.Animator.GetBoneTransform(b);
            Transform head = B(HumanBodyBones.Head), neck = B(HumanBodyBones.Neck), la = B(HumanBodyBones.LeftUpperArm), ra = B(HumanBodyBones.RightUpperArm); if (head == null || neck == null || la == null || ra == null) return;
            var b = PlaybackEvaluator.BallAt(_fieldPlay, Mathf.Min(t, _rf.TCatch - 0.01f)); if (!b.HasValue) return; var up = _root.transform.up;
            var ball = _root.transform.TransformPoint(new Vector3((float)b.Value.X * MirrorSign(a), a.GroundY + Mathf.Max(_rf.Ball.y, (float)b.Value.H), (float)b.Value.Y));
            var look = Vector3.Lerp(ball, DuelCatcherPose.MittCenter(a.Animator), Ease01(RfWatchGloveFrom, RfWatchGloveTo, u)) - head.position; var flat = Vector3.ProjectOnPlane(look, up); if (flat.sqrMagnitude < 1e-4f) return;
            var front = Vector3.ProjectOnPlane(Vector3.Cross(ra.position - la.position, up), up); float off = Vector3.SignedAngle(front, flat, up);
            // 真後ろから来る球は、見る側の肩越しに（首の回る範囲まで）
            if (front.sqrMagnitude > 1e-4f && Mathf.Abs(off) > SbNeckMaxDeg)
            {
                float sideSign = Mathf.Sign(Vector3.SignedAngle(front, RunFlyDir(new Vector3(_rf.Side.x, 0f, _rf.Side.y), a), up)); flat = Quaternion.AngleAxis((Mathf.Abs(off) > 140f ? sideSign : Mathf.Sign(off)) * SbNeckMaxDeg, up) * front.normalized * flat.magnitude;
            }
            float pitch = Mathf.Clamp(Mathf.Atan2(-Vector3.Dot(look, up), flat.magnitude) * Mathf.Rad2Deg, -50f, SbFaceDownDeg); var to = Quaternion.AngleAxis(pitch, Vector3.Cross(up, flat.normalized)) * flat.normalized;
            var goal = Quaternion.LookRotation(to, up) * Quaternion.Inverse(Quaternion.LookRotation(a.HeadFwdLocal, a.HeadUpLocal)); var from = head.rotation;
            neck.rotation = Quaternion.Slerp(Quaternion.identity, goal * Quaternion.Inverse(from), 0.5f * w) * neck.rotation; head.rotation = Quaternion.Slerp(from, goal, w);
        }

        // ── 検査用 ──

        /// <summary>【テスト用】走りながら捕る予定。無ければ false。</summary>
        internal bool RunningFlyForTest(out FieldPosition who, out float tCatch) { who = _rf.Who; tCatch = _rf.TCatch; return _rf.On; }

        /// <summary>【テスト用】いま描かれている姿（stage）: 腰・両足・グラブの中心・グラブが腰より走る先に何m出ているか・顔とグラブの向きの差[度]。</summary>
        internal (Vector3 Hips, Vector3 LeftFoot, Vector3 RightFoot, Vector3 Glove, float AheadM, float FaceOffDeg) RunningFlyPoseForTest()
        {
            var a = FielderActor(_rf.Who); Vector3 P(HumanBodyBones b) => _root.transform.InverseTransformPoint(a.Animator.GetBoneTransform(b).position); var head = a.Animator.GetBoneTransform(HumanBodyBones.Head);
            var hips = P(HumanBodyBones.Hips); var glove = _root.transform.InverseTransformPoint(DuelCatcherPose.MittCenter(a.Animator));
            var face = _root.transform.InverseTransformDirection(head.TransformVector(a.HeadFwdLocal)).normalized;   // 鏡映（左投げ）の反転も通す
            return (hips, P(HumanBodyBones.LeftFoot), P(HumanBodyBones.RightFoot), glove, Vector2.Dot(new Vector2(glove.x - hips.x, glove.z - hips.z), _rf.Dir), Vector3.Angle(face, glove - P(HumanBodyBones.Head)));
        }
    }
}
