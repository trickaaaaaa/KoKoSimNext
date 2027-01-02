using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 塁へ走ってきた内野手が、走り抜けながらゴロをすくい、そのまま自分でベースを踏む（design-18 §4.5-㊴）。
    ///
    /// <para>対象は engine が「捕る所で止めない」と決めた動き（捕りに行く移動が <see cref="MoveProfile.RunIn"/>・運びが
    /// 捕球の時刻から始まる <see cref="MoveProfile.Linear"/>）だけ＝画面側で別の条件を作らない。止まって捕る収録を流すと、体だけが進んで足が地面を滑るので使わない:
    /// 脚は走りの収録のまま、腰を落とし、上体を倒して、グラブだけを球の通り道へ出す。捕る・踏む時刻は engine のまま。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        // ── 時刻[秒]（捕る時刻から） ──
        /// <summary>腰を落とし始める・落とし切る・起き始める・起き切る。</summary>
        private const float SbDownFrom = -0.50f, SbDownTo = -0.04f, SbUpFrom = 0.02f, SbUpTo = 0.36f;
        /// <summary>グラブを出し始める・出し切る・引き始める・引き切る。</summary>
        private const float SbReachFrom = -0.42f, SbReachTo = -0.06f, SbPullFrom = 0.04f, SbPullTo = 0.34f;

        /// <summary>球を目で追い始める・追い切る（捕った後はグラブを見てから、行く先へ顔を上げる）。</summary>
        private const float SbLookFrom = -0.85f, SbLookFull = -0.60f, SbLookOff = 0.10f, SbLookEnd = 0.34f;

        // ── 形 ──
        /// <summary>球を見る間、胸を本塁側へ開く角度[度]と、胸の正面から顔が振れる上限・顔を下げる上限[度]。</summary>
        private const float SbOpenDeg = 38f, SbNeckMaxDeg = 75f, SbFaceDownDeg = 58f;
        /// <summary>地面の球をすくうときの腰の高さ（脚の長さに対する割合）と、膝を畳む下限。</summary>
        private const float SbHipsRatio = 0.68f, SbMinLegRatio = 0.5f;
        /// <summary>つま先の骨が地面より下がってよい量[m]（走りの収録でも同じくらい下がる）。</summary>
        private const float SbToeSinkM = 0.03f;
        /// <summary>この高さ[m]までの球は一番低い姿勢で、これより高い球は腰を落とさずに捕る。</summary>
        private const float SbLowBallM = 0.25f, SbHighBallM = 0.95f;
        /// <summary>上体を倒す角度[度]（腰・背骨・胸）。</summary>
        private const float SbHipsLeanDeg = 12f, SbSpineLeanDeg = 20f, SbChestLeanDeg = 12f;
        /// <summary>捕る瞬間、球が体の前・本塁側へどれだけ離れているか[m]。グラブが本塁側にあるときと、反対側にある（体の前を横切って出す）とき。</summary>
        private const float SbAheadM = 0.34f, SbSideM = 0.36f, SbAcrossAheadM = 0.50f, SbAcrossSideM = 0.22f;
        /// <summary>グラブの中心の高さの下限[m]（下の縁が地面に着く低さ）と、捕った後にグラブを収める高さの範囲[m]。</summary>
        private const float SbMinGloveM = 0.12f, SbCarryLowM = 0.67f, SbCarryHighM = 1.05f;
        /// <summary>この高さ[m]までの球は指を下へ、これより高い球は指を上へ向けて捕る（間は横へ回す）。</summary>
        private const float SbFingersDownM = 0.6f, SbFingersUpM = 1.1f;

        private struct StepOnPlan
        {
            /// <summary>Miss＝届かない球へグラブを出すだけ（<c>DuelStageRig.GloveReach.cs</c>）。伸ばしたまま少し残し、顔は抜けた球を追い続ける。</summary>
            public bool Active, Across, Miss;
            public FieldPosition Who;
            /// <summary>走り出し・捕る・踏む時刻。</summary>
            public float T0, TCatch, TBag, BallH;
            /// <summary>球の場所・体をずらす量・進む向き・本塁側（ステージの x,z）。</summary>
            public Vector2 Ball, Shift, Dir, Home;
            /// <summary>Miss のとき、球が抜けていく向き。</summary>
            public Vector2 Exit;
        }
        private StepOnPlan _step;
        private Vector3 _stepPosedHips;
        private Quaternion _stepPosedSpine;

        private bool IsStepOnCatch(FieldPosition who, float tCatch) => _step.Active && who == _step.Who && Mathf.Abs(tCatch - _step.TCatch) < 0.05f;

        /// <summary>走り抜けて踏む場面なら予定を立てる（捕球の予定より前）。</summary>
        private void PlanStepOnBag(PlaybackPlay play)
        {
            _step = default;
            if (play?.Ball == null || play.Moves == null || _rt.Active) return;
            EndpointBallSegment carry = null; PlaybackBallSegment before = null;
            foreach (var b in play.Ball)
            {
                if (b is EndpointBallSegment e && e.Kind == BallSegmentKind.Carry) { carry = e; break; }
                if (b is EndpointBallSegment { Kind: BallSegmentKind.Throw }) return;
                before = b;
            }
            if (carry?.FromRole is not { } who || carry.ToRole != who || before == null || IsOutfield(who) || who is FieldPosition.Pitcher or FieldPosition.Catcher) return;
            if (!play.Moves.TryGetValue(who, out var legs)) return;
            float tc = (float)before.T1; PlaybackMove run = null, on = null;
            foreach (var m in legs)
            {
                if (m.Profile == MoveProfile.RunIn && Mathf.Abs((float)m.T1 - tc) < 0.02f) run = m;
                if (m.Profile == MoveProfile.Linear && Mathf.Abs((float)m.T0 - tc) < 0.02f) on = m;
            }
            if (run == null || on == null) return;

            Vector2 At(float t) { var q = PlaybackEvaluator.FielderAt(play, who, Mathf.Max(0f, t)).Pos; return new Vector2((float)q.X, (float)q.Y); }
            var here = At(tc); var dir = (here - At(tc - 0.2f)).normalized; var end = before.At(before.T1 - before.T0); var ball = new Vector2((float)end.X, (float)end.Y);
            if (dir.sqrMagnitude < 0.5f || ball.sqrMagnitude < 1f) return;
            var home = -ball.normalized; home = (home - dir * Vector2.Dot(home, dir)).normalized;
            bool across = Vector2.Dot(new Vector2(-dir.y, dir.x) * (ThrowsLeftNow(who) ? -1f : 1f), home) < 0f;   // グラブの手は、進む向きの左（左投げは右）
            _step = new StepOnPlan
            {
                Active = true, Across = across, Who = who, T0 = (float)run.T0, TCatch = tc, TBag = (float)on.T1, BallH = Mathf.Max((float)end.H, SbMinGloveM), Ball = ball, Dir = dir, Home = home,
                Shift = ball - dir * (across ? SbAcrossAheadM : SbAheadM) - home * (across ? SbAcrossSideM : SbSideM) - here,
            };
        }

        /// <summary>体を球の少し外野側・手前に通す（球の真上を走り抜けない）。塁を踏むまでに engine の道へ戻す。</summary>
        private Vector2 StepShift(float t)
            => _step.Shift * (t < _step.TCatch ? Ease01(_step.T0, _step.TCatch, t) : 1f - Ease01(_step.TCatch, _step.TBag, t));

        private void StepPlace(Actor a, ref float x, ref float z)
        {
            if (!_step.Active || a != FielderActor(_step.Who)) return;
            var s = StepShift(_fieldT); x += s.x; z += s.y;
        }

        private Vector2 StepBodyAt(float t) { var q = PlaybackEvaluator.FielderAt(_fieldPlay, _step.Who, t).Pos; return new Vector2((float)q.X, (float)q.Y) + StepShift(t); }

        /// <summary>
        /// 走りの収録の上から、すくう形へ直す。骨が前に直した形のままなら何もしない（<see cref="PoseRunningThrow"/> と同じ）。
        /// 左投げは鏡を外した空間で骨を回す。
        /// </summary>
        private void PoseStepOnBag(float t)
        {
            if (!_step.Active || _root == null || _stepThrow.On && t >= _stepThrow.TFire) return; float u = t - _step.TCatch; if (u < SbLookFrom || u > (_step.Miss ? GrWatchS + 0.25f : SbUpTo)) return;
            if (_step.Miss && u > 0f) u = Mathf.Max(0f, u - GrHoldS);   // 出し切った形を少し残す（顔は下の StepLook が別に数える）
            var a = FielderActor(_step.Who); if (a?.Animator == null) return;
            var hips = a.Animator.GetBoneTransform(HumanBodyBones.Hips); var spine = a.Animator.GetBoneTransform(HumanBodyBones.Spine); if (hips == null || spine == null) return;
            if (hips.localPosition == _stepPosedHips && Mathf.Abs(Quaternion.Dot(spine.localRotation, _stepPosedSpine)) > 0.9999999f) return;
            var node = a.Mirrored ? a.MirrorNode : null; var mirrored = node != null ? node.localScale : Vector3.one; if (node != null) node.localScale = Vector3.one;
            try { if (!_step.Miss) GroundFix(a); PoseStepOnBody(a, u); PoseStepOnGlove(a, t, u); StepWatchBall(a, t, u); }
            finally { if (node != null) node.localScale = mirrored; }
            _stepPosedHips = hips.localPosition; _stepPosedSpine = spine.localRotation;
        }

        private Vector3 StepDir(Vector2 v, Actor a) => _root.transform.TransformDirection(new Vector3(v.x * MirrorSign(a), 0f, v.y));

        /// <summary>腰を落として上体を倒す。足は脚のIKで、走りの収録の置き場所に残す。</summary>
        private void PoseStepOnBody(Actor a, float u)
        {
            Transform B(HumanBodyBones b) => a.Animator.GetBoneTransform(b);
            var hips = B(HumanBodyBones.Hips); var ul = new[] { B(HumanBodyBones.LeftUpperLeg), B(HumanBodyBones.RightUpperLeg) }; var ll = new[] { B(HumanBodyBones.LeftLowerLeg), B(HumanBodyBones.RightLowerLeg) }; var ft = new[] { B(HumanBodyBones.LeftFoot), B(HumanBodyBones.RightFoot) }; var toe = new[] { B(HumanBodyBones.LeftToes), B(HumanBodyBones.RightToes) };
            for (int k = 0; k < 2; k++) if (ul[k] == null || ll[k] == null || ft[k] == null) return;
            var up = _root.transform.up; Vector3 dir = StepDir(_step.Dir, a), home = StepDir(_step.Home, a); float low = 1f - Mathf.InverseLerp(SbLowBallM, SbHighBallM, _step.BallH);
            float open = StepLook(u) * SbOpenDeg * Mathf.Sign(Vector3.SignedAngle(dir, home, up));
            if (_step.Miss) open = Mathf.Lerp(open, StepLook(u) * GrTurnDeg * Mathf.Sign(Vector3.SignedAngle(dir, StepDir(_step.Exit, a), up)), Ease01(GrSweepFrom, GrSweepTo, u));   // 抜けた後は、胸を球の行った方へ開く
            RotateBone(a, HumanBodyBones.Spine, up, open * 0.4f); RotateBone(a, HumanBodyBones.Chest, up, open * 0.6f);
            float down = Ease01(_step.Miss ? GrDownFrom : SbDownFrom, SbDownTo, u) * (1f - Ease01(_step.Miss ? GrUpFrom : SbUpFrom, _step.Miss ? GrUpTo : SbUpTo, u)) * low; if (down <= 0f) return;
            float ground = _root.transform.position.y + a.GroundY, ankle = ground + a.AnkleOffset, leg = Vector3.Distance(ul[0].position, ll[0].position) + Vector3.Distance(ll[0].position, ft[0].position);
            var fp = new[] { ft[0].position, ft[1].position }; var fr = new[] { ft[0].rotation, ft[1].rotation };

            float ratio = _step.Miss ? GrHipsRatio : SbHipsRatio, lean = _step.Miss ? 0f : 1f;
            float y = hips.position.y - ground, squat = Mathf.Lerp(1f, Mathf.Clamp01(leg * ratio / Mathf.Max(0.1f, y)), down); hips.position += up * (Mathf.Min(0f, leg * ratio - y) * down);
            var axis = Vector3.Cross(up, (dir * 0.8f + home * 0.6f).normalized);
            RotateBone(a, HumanBodyBones.Hips, axis, SbHipsLeanDeg * lean * down); RotateBone(a, HumanBodyBones.Spine, axis, SbSpineLeanDeg * lean * down); RotateBone(a, HumanBodyBones.Chest, axis, SbChestLeanDeg * lean * down);

            float lift = (Mathf.Min(fp[0].y, fp[1].y) - ankle) * down;   // 走りの宙に浮く間も、低い方の足は地面へ
            for (int k = 0; k < 2; k++)
            {
                fp[k] -= up * lift; fp[k].y = ankle + (fp[k].y - ankle) * squat * squat;   // 蹴り上げた足も、腰を落とした分だけ低く（腰より高く残すと脚が跳ね上がる）
                var v = fp[k] - ul[k].position; float min = leg * SbMinLegRatio;
                if (v.magnitude < min) fp[k] = ul[k].position + v.normalized * Mathf.Lerp(v.magnitude, min, down);
                fp[k].y = Mathf.Max(fp[k].y, ankle); v = fp[k] - ul[k].position; if (v.magnitude > leg * 0.985f) fp[k] = ul[k].position + v.normalized * leg * 0.985f;
                DuelIk.TwoBoneIk(ul[k], ll[k], ft[k], fp[k], 0f, dir + up * 0.15f); ft[k].rotation = fr[k];
                float sink = toe[k] == null ? 0f : ground - SbToeSinkM - toe[k].position.y;   // 蹴り足のつま先は下を向いている＝足首だけ見て下ろすと地面へ潜る
                if (sink > 0f) { DuelIk.TwoBoneIk(ul[k], ll[k], ft[k], fp[k] + up * sink, 0f, dir + up * 0.15f); ft[k].rotation = fr[k]; }
            }
            if (!_step.Miss) GroundFix(a);   // Miss は、宙に浮く間も走りのまま（沈む量に合わせて、上の lift が足を地面へ近づける）
        }

        /// <summary>グラブを球の通り道へ、面を本塁へ向けて出し、捕ったら胸の前へ引き上げる。届かない分は背中をさらに倒す。顔は球を追う。</summary>
        private void PoseStepOnGlove(Actor a, float t, float u)
        {
            Transform B(HumanBodyBones b) => a.Animator.GetBoneTransform(b);
            Transform la = B(HumanBodyBones.LeftUpperArm), le = B(HumanBodyBones.LeftLowerArm), lh = B(HumanBodyBones.LeftHand), lm = B(HumanBodyBones.LeftMiddleProximal), li = B(HumanBodyBones.LeftIndexProximal), ll = B(HumanBodyBones.LeftLittleProximal), spine = B(HumanBodyBones.Spine);
            if (la == null || le == null || lh == null || lm == null || li == null || ll == null || spine == null) return;
            float w = Ease01(SbReachFrom, SbReachTo, u) * (1f - Ease01(_step.Miss ? GrPullFrom : SbPullFrom, _step.Miss ? GrPullTo : SbPullTo, u)); if (w <= 0f) return;
            var up = _root.transform.up; Vector3 dir = StepDir(_step.Dir, a), home = StepDir(_step.Home, a);

            // 捕る瞬間に球の所へ来る位置を、体と一緒に運ぶ
            var rel = _step.Ball + StepBodyAt(t) - StepBodyAt(_step.TCatch); float height = Mathf.Lerp(_step.BallH, Mathf.Clamp(_step.BallH, SbCarryLowM, SbCarryHighM), _step.Miss ? Ease01(0.05f, GrPullTo, u) : Ease01(0f, SbPullTo, u));
            var goal = _root.transform.TransformPoint(new Vector3(rel.x * MirrorSign(a), a.GroundY + height, rel.y));
            if (_step.Miss)
            {
                // 抜けた後は、体のまわりにグラブを球の行った方へ振る（指・手のひらの向きも一緒に回す）
                var body = _root.transform.TransformPoint(new Vector3(StepBodyAt(t).x * MirrorSign(a), a.GroundY + height, StepBodyAt(t).y)); var arm = goal - body;
                var turn = Quaternion.AngleAxis(Mathf.Clamp(Vector3.SignedAngle(arm, StepDir(_step.Exit, a), up), -GrSweepMaxDeg, GrSweepMaxDeg) * Ease01(GrSweepFrom, GrSweepTo, u), up);
                goal = body + turn * arm; dir = turn * dir; home = turn * home;
            }
            var fingers = (dir * 0.45f + home * 0.25f + up * Mathf.Lerp(-1f, 1f, Mathf.InverseLerp(SbFingersDownM, SbFingersUpM, _step.BallH))).normalized;   // 高く弾んだ球は指を上へ
            var palm = (home + dir * 0.25f + up * 0.35f).normalized; var elbow = (up * 0.35f - dir * 0.5f + home * (_step.Across ? 0.2f : 0.6f)).normalized;
            var was = lh.rotation; float len = Vector3.Distance(la.position, le.position) + Vector3.Distance(le.position, lh.position);
            TurnHand(lh, lm, li, ll, fingers, palm, 1f); var rot = lh.rotation;
            for (int pass = 0; pass < 3; pass++)
            {
                lh.rotation = rot; var wrist = goal - (lm.position - lh.position) * 0.5f; float lack = (wrist - la.position).magnitude - len * 0.97f; if (lack <= 0f) break;
                var arm = la.position - spine.position; var q = Quaternion.FromToRotation(arm, arm + (wrist - la.position).normalized * (lack * w)); spine.rotation = Quaternion.RotateTowards(Quaternion.identity, q, _step.Miss ? GrSpineMaxDeg : 30f) * spine.rotation;
            }
            lh.rotation = rot; var to = goal - (lm.position - lh.position) * 0.5f;
            DuelIk.TwoBoneIk(la, le, lh, Vector3.Lerp(lh.position, to, w), 0f, elbow); lh.rotation = Quaternion.Slerp(was, rot, w);
        }

        private float StepLook(float u) => Ease01(SbLookFrom, SbLookFull, u) * (1f - (_step.Miss ? Ease01(GrWatchS - 0.2f, GrWatchS, u) : Ease01(SbLookOff, SbLookEnd, u)));

        /// <summary>
        /// 顔: 走り込む間から捕るまで球を追い、捕ったらグラブを見て、行く先へ上げる。頭はほぼ水平に保つ（上体の傾きのまま横へかしぐと、
        /// 目を切ったように見える・オーナー指摘 2026-12-29）。首と頭で半分ずつ回す。
        /// </summary>
        private void StepWatchBall(Actor a, float t, float u)
        {
            float w = StepLook(u); if (w <= 0f) return; Transform B(HumanBodyBones b) => a.Animator.GetBoneTransform(b);
            Transform head = B(HumanBodyBones.Head), neck = B(HumanBodyBones.Neck), hips = B(HumanBodyBones.Hips), la = B(HumanBodyBones.LeftUpperArm), ra = B(HumanBodyBones.RightUpperArm); if (head == null || neck == null || la == null || ra == null) return;
            var b = PlaybackEvaluator.BallAt(_fieldPlay, _step.Miss ? t : Mathf.Min(t, _step.TCatch - 0.01f)); if (!b.HasValue) return; var up = _root.transform.up;
            var ball = _root.transform.TransformPoint(new Vector3((float)b.Value.X * MirrorSign(a), a.GroundY + (float)b.Value.H, (float)b.Value.Y));
            var look = Vector3.Lerp(ball, DuelCatcherPose.MittCenter(a.Animator), _step.Miss ? 0f : Ease01(-0.05f, 0.03f, u)) - head.position; var flat = Vector3.ProjectOnPlane(look, up); if (flat.sqrMagnitude < 1e-4f) return;
            var chest = Vector3.ProjectOnPlane(Vector3.Cross(ra.position - la.position, up), up); float off = Vector3.SignedAngle(chest, flat, up);
            if (chest.sqrMagnitude > 1e-4f && Mathf.Abs(off) > SbNeckMaxDeg) flat = Quaternion.AngleAxis(Mathf.Sign(off) * SbNeckMaxDeg, up) * chest.normalized * flat.magnitude;
            float pitch = Mathf.Min(Mathf.Atan2(-Vector3.Dot(look, up), flat.magnitude) * Mathf.Rad2Deg, SbFaceDownDeg); var to = Quaternion.AngleAxis(pitch, Vector3.Cross(up, flat.normalized)) * flat.normalized;
            var goal = Quaternion.LookRotation(to, Vector3.Slerp(up, (head.position - hips.position).normalized, 0.2f)) * Quaternion.Inverse(Quaternion.LookRotation(a.HeadFwdLocal, a.HeadUpLocal)); var from = head.rotation;
            neck.rotation = Quaternion.Slerp(Quaternion.identity, goal * Quaternion.Inverse(from), 0.5f * w) * neck.rotation; head.rotation = Quaternion.Slerp(from, goal, w);
        }

        // ── 検査用 ──

        /// <summary>【テスト用】走り抜けて塁を踏む予定。無ければ false。</summary>
        public bool StepOnBagForTest(out FieldPosition who, out float tCatch, out float tBag, out float ballHeight)
        {
            who = _step.Who; tCatch = _step.TCatch; tBag = _step.TBag; ballHeight = _step.BallH;
            return _step.Active;
        }

        /// <summary>【テスト用】走り抜けて踏む野手の、いま描かれている姿（腰の場所・腰の高さ÷脚の長さ・グラブの中心と描かれた球の距離・顔と球のずれ・流している収録）。</summary>
        public (Vector3 Hips, float HipsRatio, float GloveBallM, float FaceOffDeg, string Clip) StepOnBagPoseForTest(float t)
        {
            var a = FielderActor(_step.Who); Vector3 W(HumanBodyBones b) => a.Animator.GetBoneTransform(b).position; var hips = W(HumanBodyBones.Hips);
            float leg = Vector3.Distance(W(HumanBodyBones.LeftUpperLeg), W(HumanBodyBones.LeftLowerLeg)) + Vector3.Distance(W(HumanBodyBones.LeftLowerLeg), W(HumanBodyBones.LeftFoot));
            var b = PlaybackEvaluator.BallAt(_fieldPlay, Mathf.Min(t, _step.TCatch - 0.001f)) ?? default; var ball = _root.transform.TransformPoint(new Vector3((float)b.X, a.GroundY + Mathf.Max((float)b.H, SbMinGloveM), (float)b.Y));
            var head = a.Animator.GetBoneTransform(HumanBodyBones.Head);
            return (_root.transform.InverseTransformPoint(hips), (_root.transform.InverseTransformPoint(hips).y - a.GroundY) / leg, Vector3.Distance(DuelCatcherPose.MittCenter(a.Animator), ball),
                Vector3.Angle(head.TransformDirection(a.HeadFwdLocal), ball - head.position), a.Clip != null ? a.Clip.name : "");
        }

        // ── 手の向き（滑り込み・走り抜けの両方が使う） ──

        /// <summary>手のひらの向き（指の向きと、人差し指→小指の並びから）。左手の並びで呼ぶ。右手は人差し指と小指を入れ替えて渡す。</summary>
        private static Vector3 PalmNormal(Transform hand, Transform middle, Transform index, Transform little)
            => Vector3.Cross((index.position - little.position).normalized, (middle.position - hand.position).normalized).normalized;

        private static void TurnHand(Transform hand, Transform middle, Transform index, Transform little, Vector3 fingers, Vector3 palm, float w)
        {
            var p = PalmNormal(hand, middle, index, little); if (p.sqrMagnitude < 0.5f || palm.sqrMagnitude < 0.5f) return;
            var goal = Quaternion.LookRotation(palm, Vector3.ProjectOnPlane(fingers, palm)); var now = Quaternion.LookRotation(p, (middle.position - hand.position).normalized);
            hand.rotation = Quaternion.Slerp(Quaternion.identity, goal * Quaternion.Inverse(now), w) * hand.rotation;
        }
    }
}
