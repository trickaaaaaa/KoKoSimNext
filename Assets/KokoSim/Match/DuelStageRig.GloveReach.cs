using System.Collections.Generic;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 届かない内野手が、走りながら腰を落としてグラブを出し、抜けていく球を目で追う（オーナー指摘 2027-01-02「ただ悠然と見送ってるように見える。
    /// 取ろうとする姿勢はほしい」「走りながらグラブを出すモーションを入れるとか」）。
    ///
    /// <para>対象は engine が「最も惜しかった」と名指しした内野手（<see cref="PlaybackPlay.NearMissBy"/>）。あと一歩で滑り込み・横っ飛びが出る場面は
    /// そちらに任せる。形は走り抜けながらすくう動き（<c>DuelStageRig.StepOnBag.cs</c>）と同じ＝脚は走りの収録のまま。球・時刻・判定には触れない。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>検査・見比べ用: グラブを出さない。</summary>
        internal static bool GloveReachOff;

        /// <summary>体から球までがこれ[m]より遠いときは出さない（手を出しても届かないと一目で分かる距離）。抜けたゴロの約半分で出る。</summary>
        private const float GrMaxM = 4.5f;
        /// <summary>体からグラブを出す距離の上限[m]と、球の手前に空ける距離[m]。</summary>
        private const float GrReachM = 0.55f, GrGapM = 0.25f;
        /// <summary>
        /// 腰の高さ（脚の長さに対する割合）・グラブへ手を伸ばすために背中を倒す上限[度]・グラブの中心の高さ[m]（先が地面に触れるか触れないか）。
        /// すくう動きのように背中を倒し込まず、ひざを深く曲げて届かせる。倒し込むと上体が水平より下まで折れて見えた（オーナー指摘
        /// 2027-01-02「腰を曲げ過ぎかも。もっと自然に。グラブの先が地面につくかつかないかくらいで」）。
        /// </summary>
        private const float GrHipsRatio = 0.56f, GrSpineMaxDeg = 15f, GrGloveM = 0.18f;
        /// <summary>グラブを出すのは、この高さ[m]までの球。走り出してからこの秒数は出さない。</summary>
        private const float GrMaxBallM = 1.1f, GrAfterStartS = 0.25f;
        /// <summary>出し切ったまま伸ばしておく秒と、抜けた球を目で追い続ける秒。</summary>
        private const float GrHoldS = 0.10f, GrWatchS = 1.15f;
        /// <summary>腰を落とし始める・起き始める・起き切る時刻[秒]（深く沈むので、すくう動きより長く取る。短いと腰が1コマで7cm動く）。</summary>
        private const float GrDownFrom = -0.66f, GrUpFrom = 0.06f, GrUpTo = 0.74f;
        /// <summary>抜けた後、グラブを球の行った方へ振る間[秒]と角度の上限[度]・引き始める・引き切る時刻。胸も同じ向きへこの角度まで開く。</summary>
        private const float GrSweepFrom = -0.02f, GrSweepTo = 0.42f, GrSweepMaxDeg = 75f, GrPullFrom = 0.20f, GrPullTo = 0.78f, GrTurnDeg = 34f;

        // ── 走る道（オーナー指摘 2027-01-02「取れる！という気持ちで出すので、抜けた後も余韻、勢いがついているべき」） ──
        /// <summary>球が抜けるときの速さの目安・上限[m/秒]。engine の道は小走り（3.6〜5m/秒）で、抜けて0.2秒で止まる場面があった。</summary>
        private const float GrRunMps = 6.2f, GrRunMaxMps = 7.4f;
        /// <summary>道を球のほうへ伸ばす上限[m]・球まで必ず空ける距離[m]。</summary>
        private const float GrExtraMaxM = 1.0f, GrKeepM = 1.5f;
        /// <summary>抜けた後に流れて止まるまでの秒（長い順に試す）・球の行った方へ曲がる角度[度]・ほかの野手から離す距離[m]・次の持ち場へ走る速さ[m/秒]。</summary>
        private static readonly float[] GrCoastS = { 1.10f, 0.95f, 0.80f, 0.65f, 0.50f };
        private const float GrCurveDeg = 38f, GrClearM = 1.6f, GrNextMps = 6.5f, GrStepS = 0.05f;

        private (FieldPosition Who, float At, Vector2 Here, Vector2 Ball, float BallH, Vector2 Dir, Vector2 Exit)? _reachAt;

        private static Vector2 Turn2(Vector2 v, float deg) { float r = deg * Mathf.Deg2Rad, c = Mathf.Cos(r), s = Mathf.Sin(r); return new Vector2(v.x * c - v.y * s, v.x * s + v.y * c); }

        /// <summary>
        /// 届かない内野手の道を、全力で走り込んで、抜けた後も勢いのまま数歩流れて止まる形に差し替える（滑り込みの道の後）。
        /// 球・判定・送球の時刻は変えない。送球を受ける持ち場へ間に合わないときは、流れる秒を縮める。
        /// </summary>
        private PlaybackPlay GloveReachPath(PlaybackPlay play)
        {
            _reachAt = null;
            if (GloveReachOff || play?.Ball == null || play.NearMissBy is not { } who || IsOutfield(who) || who is FieldPosition.Pitcher or FieldPosition.Catcher) return play;
            if (_slMiss is { } slide && slide.Who == who) return play;
            if (play.Moves == null || !play.Moves.TryGetValue(who, out var legs) || legs.Count == 0) return play;
            Vector2 At(FieldPosition f, float t) { var q = PlaybackEvaluator.FielderAt(play, f, Mathf.Max(0f, t)).Pos; return new Vector2((float)q.X, (float)q.Y); }
            float t0 = (float)legs[0].T0, best = GrMaxM, at = -1f, h = 0f; var ball = default(Vector2);
            for (float t = t0 + GrAfterStartS; t <= (float)legs[0].T1 + 0.3f; t += 1f / 60f)
            {
                var b = PlaybackEvaluator.BallAt(play, t); if (!b.HasValue || b.Value.H > GrMaxBallM) continue;
                var p = new Vector2((float)b.Value.X, (float)b.Value.Y); float d = (p - At(who, t)).magnitude; if (d < best) { best = d; at = t; ball = p; h = (float)b.Value.H; }
            }
            if (at < 0f) return play;
            Vector2 from = At(who, t0), here = At(who, at); var later = PlaybackEvaluator.BallAt(play, at + 0.3f) ?? default; var exit = (new Vector2((float)later.X, (float)later.Y) - ball).normalized; if (exit.sqrMagnitude < 0.5f) exit = ball.normalized;
            float run = (here - from).magnitude; var dir = run > 0.3f ? (here - from) / run : (ball - here).normalized;
            _reachAt = (who, at, here, ball, h, dir, exit); if (run < 0.8f) return play;

            // 走り込み: ふつうの反応の速さですぐ動き出し、球が抜けるときに目安の速さまで上げる（読む間は細かく動く）。球の手前まで道を少し伸ばす
            float s = run + Mathf.Min(GrExtraMaxM, Mathf.Max(0f, Mathf.Min(best - GrKeepM, Vector2.Dot(ball - here, dir) - 0.6f))), start = t0 - (ReadStepsOff ? 0f : (float)play.SoftReadSeconds), T = at - start;
            float first = Mathf.Min(ReadStepMps(play, start, from, dir), 0.6f * s / T), v = Mathf.Max(GrRunMps, 1.25f * s / T), rise = (v - first) * T / Mathf.Max(0.05f, s - first * T) - 1f;
            if (v > GrRunMaxMps) { v = Mathf.Min(v, 9f); rise = (v - first) * T / Mathf.Max(0.05f, s - first * T) - 1f; }
            var path = new List<PlaybackMove>(); void Go(float a, float z, Vector2 p) => path.Add(new PlaybackMove(a, z, new PlaybackVec(p.x, p.y), MoveProfile.Linear));
            float last = start;
            while (last < at - 1e-3f) { float t = Mathf.Min(at, last + GrStepS), u = (t - start) / T; Go(last, t, from + dir * (first * T * u + (v - first) * T / (rise + 1f) * Mathf.Pow(u, rise + 1f))); last = t; }
            here = from + dir * s; int ran = path.Count;

            // 抜けた後: 球の行った方へ曲がりながら、勢いのまま流れて止まる
            float receive = float.MaxValue; foreach (var b in play.Ball) if (b is EndpointBallSegment { Kind: BallSegmentKind.Throw } th && th.ToRole == who && th.T1 > at) receive = Mathf.Min(receive, (float)th.T1);
            float bend = Mathf.Clamp(Vector2.SignedAngle(dir, exit), -GrCurveDeg, GrCurveDeg); bool fits = false;
            foreach (float coast in GrCoastS)
            {
                path.RemoveRange(ran, path.Count - ran); var p = here; last = at; fits = true;
                while (last < at + coast - 1e-3f)
                {
                    float t = Mathf.Min(at + coast, last + GrStepS), k = (0.5f * (last + t) - at) / coast; p += Turn2(dir, bend * Mathf.SmoothStep(0f, 1f, k)) * (v * (1f - k) * (t - last)); Go(last, t, p); last = t;
                    foreach (var other in AllFieldPositions) if (other != who && !IsOutfield(other) && (At(other, t) - p).magnitude < GrClearM) fits = false;
                }
                float free = last + 0.1f;
                for (int i = 1; i < legs.Count && fits; i++)
                {
                    var to = new Vector2((float)legs[i].To.X, (float)legs[i].To.Y); float a = Mathf.Max((float)legs[i].T0, free), z = Mathf.Max((float)legs[i].T1, a + (to - p).magnitude / GrNextMps);
                    if (z > receive - 0.1f && (float)legs[i].T0 < receive) fits = false;   // 送球を受ける持ち場には、遅れない
                    path.Add(legs[i] with { T0 = a, T1 = z }); free = z + 0.1f; p = to;
                }
                if (fits) break;
            }
            if (!fits) return play;
            _reachAt = (who, at, here, ball, h, dir, exit);
            var moves = new Dictionary<FieldPosition, IReadOnlyList<PlaybackMove>>(); foreach (var kv in play.Moves) moves[kv.Key] = kv.Value; moves[who] = path; return play with { Moves = moves };
        }

        private StepOnPlan _reach;

        /// <summary>姿勢の予定を立てる（滑り込みの予定の後）。球が体にいちばん近づく時刻に、グラブを出し切る。</summary>
        private void PlanGloveReach()
        {
            _reach = default; _reachWritten = _reachLegsWritten = false;
            if (_reachAt is not { } r) return;
            var home = -r.Ball.normalized; home = (home - r.Dir * Vector2.Dot(home, r.Dir)).normalized; var to = r.Ball - r.Here;
            _reach = new StepOnPlan
            {
                Active = true, Miss = true, Who = r.Who, TCatch = r.At, TBag = r.At + GrWatchS, BallH = Mathf.Clamp(r.BallH, GrGloveM, GrMaxBallM), Dir = r.Dir, Home = home, Exit = r.Exit,
                Across = Vector2.Dot(new Vector2(-r.Dir.y, r.Dir.x) * (ThrowsLeftNow(r.Who) ? -1f : 1f), home) < 0f,
                Ball = r.Here + to.normalized * Mathf.Min(GrReachM, Mathf.Max(0.3f, to.magnitude - GrGapM)),
            };
        }

        /// <summary>姿勢を重ねる骨。</summary>
        private static readonly HumanBodyBones[] GrBones =
        {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.Neck, HumanBodyBones.Head,
            HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot,
        };
        private readonly Quaternion[] _reachRaw = new Quaternion[GrBones.Length], _reachWrote = new Quaternion[GrBones.Length];
        private Vector3 _reachRawHips, _reachWroteHips;
        private bool _reachWritten;

        /// <summary>
        /// 前のコマで重ねた姿勢を外す（毎コマの頭）。収録が骨を書き直していれば、その骨は触らない。外さないと、走りから構えへ
        /// 収録が替わるコマで姿勢が二重に重なり、腰が1コマだけ6cm沈んだ。
        /// </summary>
        private void UndoGloveReach()
        {
            if (!_reachWritten) return;
            _reachWritten = false;
            var an = _reach.Active ? FielderActor(_reach.Who)?.Animator : null; if (an == null) return;
            var hips = an.GetBoneTransform(HumanBodyBones.Hips); if (hips != null && (hips.localPosition - _reachWroteHips).sqrMagnitude < 1e-10f) hips.localPosition = _reachRawHips;
            for (int i = 0; i < GrBones.Length; i++)
            {
                var b = an.GetBoneTransform(GrBones[i]);
                if (b != null && Same(b.localRotation, _reachWrote[i])) b.localRotation = _reachRaw[i];
            }
        }

        /// <summary>書いた向きのままか。内積で見ると、長さの丸めだけで「違う」になり、脚の骨が1本だけ戻らないコマが出た。</summary>
        private static bool Same(Quaternion p, Quaternion q)
            => Mathf.Abs(p.x - q.x) < 1e-5f && Mathf.Abs(p.y - q.y) < 1e-5f && Mathf.Abs(p.z - q.z) < 1e-5f && Mathf.Abs(p.w - q.w) < 1e-5f;

        /// <summary>姿勢を重ねる。計算は走り抜けてすくう動きのものを、この予定で呼ぶ。</summary>
        private void PoseGloveReach(float t)
        {
            if (!_reach.Active || _reachWritten || _sl != null && _sl.Who == _reach.Who) return;
            var an = FielderActor(_reach.Who)?.Animator; var hips = an != null ? an.GetBoneTransform(HumanBodyBones.Hips) : null; if (hips == null) return;
            for (int i = 0; i < GrBones.Length; i++) { var b = an.GetBoneTransform(GrBones[i]); if (b != null) _reachRaw[i] = b.localRotation; }
            _reachRawHips = hips.localPosition;
            var (step, posedHips, posedSpine) = (_step, _stepPosedHips, _stepPosedSpine);
            _step = _reach; _stepPosedHips = new Vector3(float.NaN, 0f, 0f);   // 「もう重ねてある」の見分けは使わない（毎コマ外してから重ねる）
            try { PoseStepOnBag(t); }
            finally { (_step, _stepPosedHips, _stepPosedSpine) = (step, posedHips, posedSpine); }
            for (int i = 0; i < GrBones.Length; i++) { var b = an.GetBoneTransform(GrBones[i]); if (b != null) _reachWrote[i] = b.localRotation; }
            _reachWroteHips = hips.localPosition; _reachWritten = true;
        }

        private static readonly HumanBodyBones[] GrLegs =
        {
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot,
        };
        private readonly Quaternion[] _reachLegRaw = new Quaternion[GrLegs.Length], _reachLegWrote = new Quaternion[GrLegs.Length];
        private bool _reachLegsWritten;

        /// <summary>足の直しを外す（毎コマの頭・姿勢のつなぎを外す前）。</summary>
        private void UndoReachFeet()
        {
            if (!_reachLegsWritten) return;
            _reachLegsWritten = false; var an = _reach.Active ? FielderActor(_reach.Who)?.Animator : null; if (an == null) return;
            for (int i = 0; i < GrLegs.Length; i++) { var b = an.GetBoneTransform(GrLegs[i]); if (b != null && Same(b.localRotation, _reachLegWrote[i])) b.localRotation = _reachLegRaw[i]; }
        }

        /// <summary>
        /// 腰を落としている間、地面に潜った足を地面の上へ戻し、足の裏を寝かせる。姿勢のつなぎ（<see cref="ApplyPoseBlend"/>）の後に呼ぶ＝
        /// 走りの収録が切り替わる所では、2つの足の形が混ざって、つま先が最大21cm 潜った。
        /// </summary>
        private void FixReachFeet(float t)
        {
            if (!_reach.Active || _reachLegsWritten || _sl != null && _sl.Who == _reach.Who || t < _reach.TCatch + GrDownFrom || t > _reach.TCatch + GrUpTo + GrHoldS) return;
            var a = FielderActor(_reach.Who); if (a?.Animator == null) return; var leg = new Transform[GrLegs.Length]; for (int i = 0; i < leg.Length; i++) { leg[i] = a.Animator.GetBoneTransform(GrLegs[i]); if (leg[i] == null) return; _reachLegRaw[i] = leg[i].localRotation; }
            var toe = new[] { a.Animator.GetBoneTransform(HumanBodyBones.LeftToes), a.Animator.GetBoneTransform(HumanBodyBones.RightToes) };
            var node = a.Mirrored ? a.MirrorNode : null; var mirrored = node != null ? node.localScale : Vector3.one; if (node != null) node.localScale = Vector3.one;
            try
            {
                var up = _root.transform.up; float ground = _root.transform.position.y + a.GroundY; var ahead = StepDir(_reach.Dir, a);
                for (int k = 0; k < 2; k++)
                {
                    Transform u = leg[k * 3], l = leg[k * 3 + 1], f = leg[k * 3 + 2]; float low = ground + a.AnkleOffset - f.position.y;
                    if (low > 0f) { var rot = f.rotation; DuelIk.TwoBoneIk(u, l, f, f.position + up * low, 0f, ahead + up * 0.15f); f.rotation = rot; }
                    if (toe[k] == null) continue; var v = toe[k].position - f.position; float drop = ground - SbToeSinkM - f.position.y; if (Vector3.Dot(v, up) >= drop) continue;
                    var flat = Vector3.ProjectOnPlane(v, up); if (flat.sqrMagnitude < 1e-6f) flat = ahead;
                    f.rotation = Quaternion.FromToRotation(v, flat.normalized * Mathf.Sqrt(Mathf.Max(0f, v.sqrMagnitude - drop * drop)) + up * drop) * f.rotation;
                }
            }
            finally { if (node != null) node.localScale = mirrored; }
            for (int i = 0; i < leg.Length; i++) _reachLegWrote[i] = leg[i].localRotation;
            _reachLegsWritten = true;
        }

        /// <summary>【テスト用】グラブを出す予定（だれが・出し切る時刻・グラブの行き先）。無ければ false。</summary>
        public bool GloveReachForTest(out FieldPosition who, out float t, out Vector2 glove)
        {
            who = _reach.Who; t = _reach.TCatch; glove = _reach.Ball;
            return _reach.Active;
        }

        /// <summary>【テスト用】滑り込み・横っ飛びの道になったか。</summary>
        internal bool SlideMissForTest => _slMiss != null;

        /// <summary>【テスト用】走る道を差し替えたプレー（グラブを出さない場面ではそのまま）。</summary>
        internal PlaybackPlay GloveReachPathForTest(PlaybackPlay play) { _slMiss = null; return GloveReachPath(SlideMissPath(play)); }

        /// <summary>【テスト用】上体の倒れ（腰→首が真上から何度か）と、グラブのいちばん低い所の高さ[m]。</summary>
        public (float TiltDeg, float GloveLowM) GloveReachShapeForTest(FieldPosition who)
        {
            var a = FielderActor(who); var up = _root.transform.up; var spine = a.Animator.GetBoneTransform(HumanBodyBones.Neck).position - a.Animator.GetBoneTransform(HumanBodyBones.Hips).position; float low = float.MaxValue;
            foreach (var f in a.GloveProp.GetComponentsInChildren<MeshFilter>()) foreach (var v in f.sharedMesh.vertices) low = Mathf.Min(low, f.transform.TransformPoint(v).y);
            return (Vector3.Angle(spine, up), low - _root.transform.position.y - a.GroundY);
        }

        /// <summary>【テスト用】グラブを出す野手の、いま描かれている姿（腰の場所・腰の高さ÷脚の長さ・グラブの中心・顔と球のずれ・足首の低いほうの高さ）。</summary>
        public (Vector3 Hips, float HipsRatio, Vector3 Glove, float FaceOffDeg, float FootY) GloveReachPoseForTest(FieldPosition who, float t)
        {
            var step = _step; _step = new StepOnPlan { Who = who, TCatch = t + 1f };
            try
            {
                var p = StepOnBagPoseForTest(t); var a = FielderActor(who); var b = PlaybackEvaluator.BallAt(_fieldPlay, t) ?? default;
                var ball = _root.transform.TransformPoint(new Vector3((float)b.X, a.GroundY + Mathf.Max((float)b.H, SbMinGloveM), (float)b.Y)); var head = a.Animator.GetBoneTransform(HumanBodyBones.Head);
                float foot = Mathf.Min(a.Animator.GetBoneTransform(HumanBodyBones.LeftToes).position.y, a.Animator.GetBoneTransform(HumanBodyBones.RightToes).position.y) - _root.transform.position.y - a.GroundY;
                return (p.Hips, p.HipsRatio, _root.transform.InverseTransformPoint(DuelCatcherPose.MittCenter(a.Animator)), Vector3.Angle(head.TransformDirection(a.HeadFwdLocal), ball - head.position), foot);
            }
            finally { _step = step; }
        }
    }
}
