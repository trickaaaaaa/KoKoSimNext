using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 6-6-3 の遊撃手・4-4-3 の二塁手が、二塁を踏みながらそのまま一塁へ投げる。投げる手の側の足でベースを踏み、その足を軸に反対の足を一塁へ
    /// 踏み出して投げる。脚も腕も上手投げの収録のまま＝収録で軸足が着く瞬間を、engine の「踏む時刻」に合わせる。
    ///
    /// <para>踏んだ足はベースの上に固定し、体のほうを動かす。走ってきた勢いは、踏んだ後に体が少し流れる量として残す
    /// （足は脚の IK でベースに留める）。踏み出した足が着いたら、以後はそちらを固定する。一塁と逆の向きへ走ってくる二塁手は、
    /// 足を体より前へ突き出して踏み、勢いを受け止めてから踏み出す。</para>
    ///
    /// <para>捕る・踏む・投げる・一塁に着く時刻は engine の値のまま（絵だけ）。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>軸足で着いて踏み出す脚の動きまで入っている、上手投げの収録（<see cref="FieldThrowAnchors"/> の3つ目）。</summary>
        private const int StepThrowAnchor = 2;
        // 収録の中の時刻[秒]（実測 2026-12-29）: 軸足が着く／踏み出した足が着く／軸足のつま先が離れる
        private const float StepPlantT = 0.83f, StepStrideT = 1.20f, StepToeOffT = 1.25f, StepReleaseT = 1.36f;
        /// <summary>踏む何秒前から投げる収録へ入るか（軸足がベースへ向かって出る所から）。</summary>
        private const float StepLeadSeconds = 0.21f;
        /// <summary>踏んでから投げるまでがこれより長いプレーは対象外[秒]（止まってから投げる従来の形）。</summary>
        private const float StepThrowMaxHoldSeconds = 0.60f;
        /// <summary>踏んだ後に、走ってきた向きへ体が流れる長さ[m]と、流れが収まる速さ（時定数[秒]）。</summary>
        private const float StepDriftM = 0.25f, StepDriftTau = 0.10f;
        /// <summary>走ってきた向きと投げる向きの余弦がこれより小さい（120度より開く）なら、一塁と逆へ走ってきたとみなす。
        /// そのとき、踏む瞬間に体を足の手前へ残す長さ[m]と、足の上へ乗る速さ（時定数[秒]）。</summary>
        private const float StepTurnBackCos = -0.5f, StepBrakeM = 0.52f, StepBrakeTau = 0.10f;
        /// <summary>踏む何秒前から、足をベースへ伸ばすか。</summary>
        private const float StepReachSeconds = 0.13f;
        /// <summary>踏む瞬間に、収録より体を的の側へ開いておく角度[度]（二塁の横を走ってきた体を、投げる直前まで回し続けないため）。</summary>
        private const float StepOpenDeg = 20f;
        /// <summary>反対の足が地面を離れる、収録の中の時刻[秒]。</summary>
        private const float StepPushOffT = 0.66f;
        /// <summary>踏む瞬間の上体の前傾[度]と、捕った姿勢から引き継ぐ前傾の上限[度]。</summary>
        private const float StepPlantLeanDeg = 26f, StepLeanMaxDeg = 60f;
        /// <summary>投げた後に軸足が跳ね上がる高さの上限[m]。</summary>
        private const float StepKickMaxM = 0.55f;
        /// <summary>投げた後、投げる収録を見せる長さ[秒]。収録の終わり＝軸足が前に着き、足をそろえて一塁を見届けるまで。</summary>
        private const float StepFollowSeconds = 1.74f;
        /// <summary>投げた後に軸足が前へ着く時刻と、反対の足をそろえ終える時刻（収録の中・秒）。</summary>
        private const float StepLandT = 2.00f, StepGatherT = 2.47f;
        /// <summary>投げる瞬間の体の位置を、踏んだ点から一塁の方へどれだけ先に見込むか[m]（送球の出発点）。</summary>
        private const float StepReleaseAheadM = 0.85f;
        /// <summary>的に対して胸を閉じる角の上限[度]（収録は約120度まで閉じる。素早い送球では閉じすぎで、顔も的へ向かない）。</summary>
        private const float StepChestClosedMaxDeg = 92f;
        /// <summary>着いている足のつま先の骨の高さ[m]。</summary>
        private const float StepToeRestM = 0.012f;
        /// <summary>ベースの厚み[m]と、踏む点をベースの中心から走ってきた側へ寄せる量[m]。</summary>
        private const float BagThickM = 0.08f, StepToeBackM = 0.08f;
        private static readonly Vector2 SecondBag = new Vector2(0f, 38.8f);
        /// <summary>軸足が着く瞬間の、体の位置から見たつま先（アクターのローカル・右/前[m]。実測）。</summary>
        private static readonly Vector2 StepToeLocal = new Vector2(-0.12f, 0.04f);
        /// <summary>収録の体の軸の向き（的から見て、閉じる側へ90度を引いた残り）。時刻と角度[度]。根の回転は再生では外れるので、こちらで足す。</summary>
        private static readonly AnimationCurve StepRootYaw = SmoothCurve(
            0.50f, -7f, 0.60f, 1f, 0.70f, 3f, 0.83f, 12f, 0.90f, 17f, 1.00f, 23f, 1.07f, 23f, 1.13f, 19f, 1.17f, 12f, 1.20f, 0f, 1.23f, -18f,
            1.27f, -42f, 1.30f, -68f, 1.33f, -91f, 1.37f, -111f, 1.40f, -119f, 1.47f, -132f, 1.53f, -140f, 1.60f, -138f, 1.73f, -148f, 1.80f, -151f, 1.93f, -156f, 2.00f, -165f, 2.07f, -166f, 2.20f, -162f, 2.33f, -152f, 2.47f, -132f, 2.60f, -113f, 2.73f, -99f, 2.87f, -92f, 3.13f, -90f);

        private struct StepThrowPlan
        {
            public bool On;
            /// <summary>外野からの送球を半身で受けた中継の内野手（issue #3642）。ベースは踏まず、その場に軸足を置いて投げる。</summary>
            public bool Relay;
            /// <summary>併殺で二塁に入った野手。ステップを踏みながら持ち替え、すぐトップを作る（<c>DuelStageRig.PivotSnap.cs</c>）。</summary>
            public bool Snap;
            /// <summary>軸足で踏むベースの厚み[m]（中継は地面なので0）。</summary>
            public float BagThick;
            public FieldPosition Who;
            public float TCatch, TStep, TRelease, TFire, TStart, Rate, TargetYaw;
            public Vector2 Toe, RunDir, ThrowDir;   // 踏む点・走ってきた向き・投げる向き（ステージ XZ）
            public bool TurnBack;            // 一塁と逆の向きへ走ってきた（二塁手）＝踏んだ足で勢いを受け止めてから踏み出す
            public Vector2 PreShift, Shift;  // 踏むまでの寄せ・いまの寄せ
            public bool Locked;
            public int Stance;               // 体を支えている足: 0=ベースの軸足 1=踏み出した足 2=前へ着いた軸足 3=そろえた足
            public Vector2 StanceAt;         // その足が着いた点
            public float YawAtFire, LeanAtFire;
            public bool HasLean, PushSet;
            public Vector2 PushAt;           // ベースへ跳ぶ前に蹴る足の位置
            public Vector3 Target;           // 送球の届く先
        }

        private StepThrowPlan _stepThrow;
        /// <summary>この動きで回す骨（右脚・左脚・背骨・胸・首・頭）。</summary>
        private static readonly HumanBodyBones[] StepThrowBones =
        {
            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot,
            HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.Neck, HumanBodyBones.Head,
        };
        private readonly Quaternion[] _stepThrowRaw = new Quaternion[StepThrowBones.Length], _stepThrowShown = new Quaternion[StepThrowBones.Length];
        private bool _stepThrowWritten;
        /// <summary>球をつかみに行く腕（右の上腕・前腕・手）。姿勢のつなぎの後に回すので、別に控える。</summary>
        private readonly Quaternion[] _stepArmRaw = new Quaternion[3], _stepArmShown = new Quaternion[3];
        private bool _stepArmWritten;

        private static AnimationCurve SmoothCurve(params float[] tv)
        {
            var c = new AnimationCurve();
            for (int i = 0; i + 1 < tv.Length; i += 2) c.AddKey(new Keyframe(tv[i], tv[i + 1]));
            for (int i = 0; i < c.length; i++) c.SmoothTangents(i, 0f);
            return c;
        }

        /// <summary>自分で二塁を踏んで、すぐ一塁へ投げる遊撃手・二塁手のプレーなら予定を組む。</summary>
        private StepThrowPlan PlanStepThrow(ref PlaybackPlay play)
        {
            if (play?.Ball == null) return default;
            EndpointBallSegment carry = null, thr = null;
            foreach (var s in play.Ball)
            {
                if (!(s is EndpointBallSegment e)) continue;
                if (e.Kind == BallSegmentKind.Carry && e.FromRole is FieldPosition.Shortstop or FieldPosition.SecondBase && e.ToRole == e.FromRole)
                {
                    var to = e.At(e.T1 - e.T0);
                    if ((new Vector2((float)to.X, (float)to.Y) - SecondBag).magnitude < 0.6f) carry = e;
                }
                else if (carry != null && e.Kind == BallSegmentKind.Throw) { thr = e; break; }
            }
            if (thr == null || thr.FromRole != carry.FromRole || thr.T0 - carry.T1 > StepThrowMaxHoldSeconds || thr.T0 - carry.T1 < 0.2) return default;

            var p = new StepThrowPlan { On = true, BagThick = BagThickM, Who = carry.FromRole.Value, TCatch = (float)carry.T0, TStep = (float)carry.T1, TRelease = (float)thr.T0 };
            p.Rate = (StepReleaseT - StepPlantT) / (p.TRelease - p.TStep);
            p.TStart = p.TStep - StepPlantT / p.Rate;
            p.TFire = Mathf.Max(p.TStep - StepLeadSeconds, p.TCatch + 1f / PoseFps);
            var end = thr.At(thr.T1 - thr.T0);
            p.Target = new Vector3((float)end.X, ThrowCatchHeightM, (float)end.Y);
            p.TargetYaw = AzimuthDeg(new Vector2((float)end.X, (float)end.Y) - SecondBag);
            var from = PlaybackEvaluator.FielderAt(play, p.Who, p.TCatch).Pos;
            var at = PlaybackEvaluator.FielderAt(play, p.Who, p.TStep).Pos;
            var run = SecondBag - new Vector2((float)from.X, (float)from.Y);
            p.RunDir = run.magnitude > 0.3f ? run.normalized : Vector2.zero;
            p.Toe = SecondBag - p.RunDir * StepToeBackM;
            p.ThrowDir = (new Vector2(p.Target.x, p.Target.z) - SecondBag).normalized;
            p.TurnBack = Vector2.Dot(p.RunDir, p.ThrowDir) < StepTurnBackCos;
            // 送球の出発点だけ、絵の投げる位置（踏んだ点から一塁の方へ進んだ所）へ移す。時刻は engine のまま
            var release = p.Toe + StepDrift(p, p.TRelease) + p.ThrowDir * StepReleaseAheadM;
            var ball = new System.Collections.Generic.List<PlaybackBallSegment>(play.Ball);
            ball[ball.IndexOf(thr)] = thr.WithStart(new TimelinePoint(release.x, release.y));
            play = play with { Ball = ball };
            float mir = ThrowsLeftNow(p.Who) ? -1f : 1f;   // 体が左投げに切り替わるのはこの後
            p.PreShift = p.Toe + StepDrift(p, p.TStep) - RotateYaw(StepYawAt(p, StepPlantT, mir), new Vector2(StepToeLocal.x * mir, StepToeLocal.y)) - new Vector2((float)at.X, (float)at.Y);
            return p;
        }

        private bool IsStepThrowEvent(FieldPosition who, float tRelease) => _stepThrow.On && who == _stepThrow.Who && Mathf.Abs(tRelease - _stepThrow.TRelease) < 1e-3f;

        /// <summary>投げ終えた後か（構えへしゃがまず、立って待つ）。</summary>
        private bool StepThrowSettled(FieldPosition who, float t) => _stepThrow.On && who == _stepThrow.Who && t >= _stepThrow.TRelease;

        /// <summary>収録の中の時刻（投げた後は収録の速さ）。</summary>
        private float StepClipT(in StepThrowPlan p, float t)
            => t >= p.TRelease ? StepReleaseT + (t - p.TRelease) : p.Snap ? PsClip(p, t) : (t - p.TStart) * p.Rate;

        /// <summary>いま描かれている姿勢の、収録の中の時刻。姿勢は描画より粗い刻みで進むので、体の向きや足もこれに合わせる
        /// （描画の時刻で回すと、姿勢の進まないコマだけ体が先に回って震える）。</summary>
        private float StepPoseT(Actor a, float t) => a?.Clip != null && a.Clip.name == FieldThrowAnchors[StepThrowAnchor].Clip ? a.Time : StepClipT(_stepThrow, t);

        /// <summary>投げる収録に合わせた体の向き[度]。踏む瞬間は少し開いておき、踏み出した足が着くまでに収録の向きへ合わせる。</summary>
        private static float StepYawAt(in StepThrowPlan p, float ct, float mirror)
        {
            float open = p.TurnBack ? 0f : StepOpenDeg * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(StepPlantT + 0.10f, StepStrideT, ct)));
            return p.TargetYaw + mirror * (90f + StepRootYaw.Evaluate(ct) - open);
        }

        /// <summary>踏みながら投げる野手の体の向き。走ってきた向きから、踏むまでに投げる向きへ回す。</summary>
        private bool StepThrowYaw(FieldPosition pos, float t, float now, out float yaw)
        {
            yaw = now;
            if (!_stepThrow.On || pos != _stepThrow.Who || t < _stepThrow.TFire) return false;
            float mir = MirrorSign(FielderActor(pos));
            float want = StepYawAt(_stepThrow, StepPoseT(FielderActor(pos), t), mir);
            if (_stepThrow.Snap) { yaw = want; return true; }   // 軸足はもう着いている。回る動きは、受けた形からのつなぎが作る
            float u = Mathf.InverseLerp(_stepThrow.TFire, _stepThrow.TStep + 0.03f, t);
            yaw = StepTurnYaw(_stepThrow.YawAtFire, want, u, mir, _stepThrow.Relay ? _stepThrow.TargetYaw : SecondToFirstYaw);
            return true;
        }

        /// <summary><paramref name="from"/> から <paramref name="want"/> へ、<paramref name="u"/>（0〜1）まで回した向き。
        /// <paramref name="want"/> が途中で動いても、回る側は入れ替わらない。</summary>
        internal static float StepTurnYaw(float from, float want, float u, float mirror, float targetYaw = SecondToFirstYaw)
            => u >= 1f ? want : Mathf.Lerp(StepUnwrapYaw(from, mirror, targetYaw), StepUnwrapYaw(want, mirror, targetYaw), Mathf.SmoothStep(0f, 1f, u));

        /// <summary>二塁から一塁への向き[度]。</summary>
        private const float SecondToFirstYaw = 135f;

        /// <summary>
        /// 向きを、回り込まない側で切り開いた角度にする。右投げは胸が中堅（0度）を、左投げは左翼線の側（225度）を通らない
        /// ＝投げる構えと反対の側から大回りしない。毎コマ近いほうを選ぶと、途中で回る向きが入れ替わって1コマで100度以上回った。
        /// </summary>
        private static float StepUnwrapYaw(float yaw, float mirror, float targetYaw = SecondToFirstYaw)
        {
            float cut = mirror > 0f ? targetYaw - 135f : targetYaw + 90f;
            return cut + Mathf.Repeat(yaw - cut, 360f);
        }

        /// <summary>捕ってから投げる収録に入るまでの、走る体の向き。投げる構えと同じ側を通って回す。</summary>
        private bool StepRunYaw(FieldPosition pos, float t, float now, float target, float maxDelta, out float yaw)
        {
            yaw = now;
            if (!_stepThrow.On || _stepThrow.Relay || pos != _stepThrow.Who || t < _stepThrow.TCatch || t >= _stepThrow.TFire) return false;   // 中継は立ち止まって受ける
            float mir = MirrorSign(FielderActor(pos));
            yaw = Mathf.MoveTowards(StepUnwrapYaw(now, mir), StepUnwrapYaw(target, mir), maxDelta);
            return true;
        }

        /// <summary>踏みながら投げる野手を置く直前に足す寄せ（<see cref="PlaceFielder"/> からだけ呼ぶ）。</summary>
        private Vector2 StepThrowShiftNow(Actor a)
        {
            if (!_stepThrow.On || _fieldPlay == null || !ReferenceEquals(FielderActor(_stepThrow.Who), a)) return Vector2.zero;
            if (_stepThrow.Locked) return _stepThrow.Shift;
            return _stepThrow.PreShift * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(Mathf.Max(_stepThrow.TCatch, _stepThrow.TStep - 0.35f), _stepThrow.TStep, _fieldT));
        }

        /// <summary>この動きで回した骨を元へ戻す（毎コマの頭。戻さずに接地を解くと、ベースに乗せた分だけ体が沈む）。</summary>
        private void UndoStepThrowPose()
        {
            UndoPsPelvis(_stepThrow.On ? FielderActor(_stepThrow.Who) : null);
            if (!_stepThrowWritten) return;
            _stepThrowWritten = false;
            var a = _stepThrow.On ? FielderActor(_stepThrow.Who) : null;
            if (a?.Animator == null) return;
            for (int i = 0; i < StepThrowBones.Length; i++)
                if (Quaternion.Angle(a.Animator.GetBoneTransform(StepThrowBones[i]).localRotation, _stepThrowShown[i]) > 0.02f) return;   // 収録が書き直した
            for (int i = 0; i < StepThrowBones.Length; i++) a.Animator.GetBoneTransform(StepThrowBones[i]).localRotation = _stepThrowRaw[i];
        }

        private Vector3 StepAt(Actor a, HumanBodyBones b) => _root.transform.InverseTransformPoint(a.Animator.GetBoneTransform(b).position);
        private Vector2 StepXZ(Actor a, HumanBodyBones b) { var q = StepAt(a, b); return new Vector2(q.x, q.z); }

        /// <summary>
        /// 踏みながら投げる野手の姿勢を仕上げる（毎コマ、位置を置いた後に呼ぶ）。踏んだ足をベースに固定して体のほうを動かし、
        /// 上体の前傾・顔の向き・両足を直す。
        /// </summary>
        private void PoseStepThrow(float t)
        {
            if (!_stepThrow.On || t > _stepThrow.TRelease + StepFollowSeconds) return;
            var a = FielderActor(_stepThrow.Who);
            if (a?.Animator == null) return;
            if (t < _stepThrow.TFire)
            {
                if (t >= _stepThrow.TCatch) StepMeasureLean(a);   // 投げる収録へ入る直前の前傾を控える
                return;
            }
            if (t >= _stepThrow.TRelease) a.Speed = 1f;   // 投げた後は収録の速さ
            float ct = StepPoseT(a, t);
            LockStepThrowBody(a, t, ct);

            var node = a.Mirrored ? a.MirrorNode : null;   // 左投げは鏡を外した空間で骨を回す
            var mirrored = node != null ? node.localScale : Vector3.one;
            float mir = MirrorSign(a);
            if (node != null) node.localScale = Vector3.one;
            try
            {
                for (int i = 0; i < StepThrowBones.Length; i++) _stepThrowRaw[i] = a.Animator.GetBoneTransform(StepThrowBones[i]).localRotation;
                if (_stepThrow.Snap) { PsPelvis(a, t); PsTrunk(a, ct); PsTurn(a, t); } else StepLean(a, t, ct);
                if (!_stepThrow.Snap) StepOpenChest(a, ct, mir);
                if (!_stepThrow.Snap) StepRightFoot(a, t, ct, mir);   // 併殺の中継の足は PosePivotFeet が運ぶ
                StepLeftFoot(a, t, ct, mir);
                StepThrowLook(a, t, mir);
                for (int i = 0; i < StepThrowBones.Length; i++) _stepThrowShown[i] = a.Animator.GetBoneTransform(StepThrowBones[i]).localRotation;
                _stepThrowWritten = true;
            }
            finally { if (node != null) node.localScale = mirrored; }
        }

        /// <summary>体の位置: 踏んだ足（踏み出した後は、踏み出した足）が動かないように体のほうを動かす。</summary>
        private void LockStepThrowBody(Actor a, float t, float ct)
        {
            if (t < _stepThrow.TStep)
            {
                // ベースへ跳ぶ間: 両足とも浮く収録なので、低いほうの足が地面に潜らない高さへ
                float low = Mathf.Min(StepAt(a, HumanBodyBones.RightToes).y, StepAt(a, HumanBodyBones.LeftToes).y) - a.GroundY;
                if (low < StepToeRestM) a.Go.transform.localPosition += Vector3.up * (StepToeRestM - low);
                return;
            }
            if (!_stepThrow.Locked) { _stepThrow.Shift = StepThrowShiftNow(a); _stepThrow.Locked = true; }
            if (_stepThrow.Snap) { PsLockBody(a, t); return; }
            HumanBodyBones Foot(int k) => k % 2 == 0 ? HumanBodyBones.RightToes : HumanBodyBones.LeftToes;
            var d = (_stepThrow.Stance == 0 ? _stepThrow.Toe + StepDrift(_stepThrow, t) : _stepThrow.StanceAt) - StepXZ(a, Foot(_stepThrow.Stance));
            int next = ct >= StepGatherT ? 3 : ct >= StepLandT ? 2 : ct >= StepStrideT ? 1 : 0;
            if (next > _stepThrow.Stance) { _stepThrow.Stance = next; _stepThrow.StanceAt = StepXZ(a, Foot(next)) + d; }
            _stepThrow.Shift += d;
            var move = new Vector3(d.x * MirrorSign(a), 0f, d.y);
            a.BasePos += move;
            a.Go.transform.localPosition += move + Vector3.up * (StepToeRestM + a.GroundY - StepAt(a, Foot(_stepThrow.Stance)).y);
        }

        /// <summary>踏んだ後に、走ってきた向きへ体が流れた量。</summary>
        private static Vector2 StepDrift(in StepThrowPlan p, float t)
        {
            float s = Mathf.Max(0f, t - p.TStep);
            if (!p.TurnBack) return p.RunDir * (StepDriftM * (1f - Mathf.Exp(-s / StepDriftTau)));
            // 一塁と逆へ走ってきた: 足を体より前へ突き出して踏み（体はまだ手前）、勢いを受け止めながら足の上へ乗る
            return p.RunDir * (-StepBrakeM * Mathf.Exp(-s / StepBrakeTau));
        }

        private void StepMeasureLean(Actor a)
        {
            var node = a.Mirrored ? a.MirrorNode : null;
            var mirrored = node != null ? node.localScale : Vector3.one;
            if (node != null) node.localScale = Vector3.one;
            try { if (TrunkLean(a, out float lean, out _)) { _stepThrow.LeanAtFire = lean; _stepThrow.HasLean = true; } }
            finally { if (node != null) node.localScale = mirrored; }
        }

        /// <summary>上体の前傾: 捕った低い姿勢から、投げるまでに少しずつ起こす（投げる収録は立った姿勢から始まる）。</summary>
        private void StepLean(Actor a, float t, float ct)
        {
            if (!_stepThrow.HasLean || !TrunkLean(a, out float lean, out var side)) return;
            float w = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(StepPlantT, StepStrideT, ct));
            float want = Mathf.Lerp(Mathf.Min(_stepThrow.LeanAtFire, StepLeanMaxDeg), StepPlantLeanDeg, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(_stepThrow.TFire, _stepThrow.TStep, t)));
            float d = Mathf.Max(0f, want - lean) * w;
            RotateBone(a, HumanBodyBones.Spine, side, d * 0.5f);
            RotateBone(a, HumanBodyBones.Chest, side, d * 0.5f);
        }

        /// <summary>胸: 踏み込みの間、的に対して閉じすぎないよう背骨で開く。</summary>
        private void StepOpenChest(Actor a, float ct, float mir)
        {
            float w = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(StepPlantT - 0.10f, StepPlantT + 0.05f, ct)) * (1f - Mathf.InverseLerp(StepStrideT, StepReleaseT, ct));
            if (w <= 0f || !DrawnBodyYaw(a, out _, out float chest)) return;
            float closed = Mathf.DeltaAngle(_stepThrow.TargetYaw * mir, chest);
            float d = Mathf.Max(0f, closed - StepChestClosedMaxDeg) * w;
            var up = _root.transform.up;
            RotateBone(a, HumanBodyBones.Spine, up, -d * 0.4f);
            RotateBone(a, HumanBodyBones.Chest, up, -d * 0.6f);
        }

        /// <summary>軸足: 踏む少し前からベースの高さへ持ち上げ、つま先が離れるまで留める。投げた後の跳ね上げは低く抑える。</summary>
        private void StepRightFoot(Actor a, float t, float ct, float mir)
        {
            float w = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(_stepThrow.TStep - 0.08f, _stepThrow.TStep, t)) * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(StepToeOffT, StepToeOffT + 0.10f, ct)));
            var toe = StepAt(a, HumanBodyBones.RightToes);
            var by = Vector3.zero;
            // 横の位置は踏んでから留める。体より前へ突き出して踏むときは、踏む前から足をベースへ伸ばす
            float reach = t >= _stepThrow.TStep ? w : _stepThrow.TurnBack ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(_stepThrow.TStep - StepReachSeconds, _stepThrow.TStep, t)) : 0f;
            by = new Vector3((_stepThrow.Toe.x * mir - toe.x) * reach, _stepThrow.BagThick * w, (_stepThrow.Toe.y - toe.z) * reach);
            float h = toe.y - a.GroundY;
            if (t > _stepThrow.TRelease && h > 0f) by.y -= h - StepKickMaxM * (1f - Mathf.Exp(-h / StepKickMaxM));
            if (by.sqrMagnitude > 1e-8f) PinStepToe(a, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HumanBodyBones.RightToes, by);
        }

        /// <summary>反対の足: ベースへ跳ぶ前に地面を蹴る間は、着いた所から動かさない。</summary>
        private void StepLeftFoot(Actor a, float t, float ct, float mir)
        {
            if (t >= _stepThrow.TStep) return;
            var toe = StepAt(a, HumanBodyBones.LeftToes);
            var at = new Vector2(toe.x * mir, toe.z);
            if (!_stepThrow.PushSet) { _stepThrow.PushSet = true; _stepThrow.PushAt = at; }
            float w = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(StepPushOffT, StepPushOffT + 0.11f, ct));
            if (w <= 0f) return;
            var d = (_stepThrow.PushAt - at) * w;
            PinStepToe(a, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes, new Vector3(d.x * mir, 0f, d.y));
        }

        /// <summary>つま先を <paramref name="by"/> だけ動かす（膝を曲げ、届かなければ踵を上げる）。鏡を外した空間で呼ぶ。</summary>
        private void PinStepToe(Actor a, HumanBodyBones upper, HumanBodyBones lower, HumanBodyBones foot, HumanBodyBones toes, Vector3 by)
        {
            Transform u = a.Animator.GetBoneTransform(upper), l = a.Animator.GetBoneTransform(lower), f = a.Animator.GetBoneTransform(foot), tb = a.Animator.GetBoneTransform(toes);
            Vector3 hip = u.position, toe = tb.position + _root.transform.TransformVector(by), arch = f.position - tb.position, raised = arch;
            var rot = f.rotation;
            float reach = (Vector3.Distance(hip, l.position) + Vector3.Distance(l.position, f.position)) * 0.985f;
            if ((toe + arch - hip).magnitude > reach)
            {
                // 踵を上げて届かせる（つま先を軸に、足首を股関節の側へ起こす）
                var up = (hip - toe).normalized * arch.magnitude;
                float lo = 0f, hi = 1f;
                for (int i = 0; i < 12; i++) { float m = (lo + hi) * 0.5f; if ((toe + Vector3.Slerp(arch, up, m) - hip).magnitude > reach) lo = m; else hi = m; }
                raised = Vector3.Slerp(arch, up, hi);
            }
            var fwd = a.Animator.GetBoneTransform(HumanBodyBones.Hips).rotation * Vector3.forward;
            DuelIk.TwoBoneIk(u, l, f, toe + raised, 0f, null, fwd);
            f.rotation = Quaternion.FromToRotation(arch, raised) * rot;
        }

        /// <summary>顔: 踏むまでに一塁へ向け、投げた後しばらく見届ける。</summary>
        private void StepThrowLook(Actor a, float t, float mir)
        {
            float w = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(_stepThrow.TFire, _stepThrow.TStep, t)) * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(_stepThrow.TRelease + 0.45f, _stepThrow.TRelease + 0.95f, t)));
            if (w <= 0f) return;
            var head = a.Animator.GetBoneTransform(HumanBodyBones.Head);
            var to = (_root.transform.TransformPoint(new Vector3(_stepThrow.Target.x * mir, _stepThrow.Target.y, _stepThrow.Target.z)) - head.position).normalized;
            TurnHeadTo(a, to, w);
        }

        /// <summary>グラブから球をつかむ時刻[秒]（プレーの時計）。踏む少し前＝収録で両手が離れ始める所。</summary>
        private float StepTakeAt => Mathf.Max(_stepThrow.TFire + 0.05f, _stepThrow.TStep - StepTakeSeconds, _stepThrow.TCatch + StepTakeAfterCatchSeconds);
        /// <summary>踏む何秒前に球をつかむか。</summary>
        private const float StepTakeSeconds = 0.13f;
        /// <summary>捕ってすぐ踏む場面で、捕ってから球をつかむまでの下限[秒]。早すぎると、地面へ伸ばしたグラブに手が届かず（約24cm）、球だけが宙を渡った。</summary>
        private const float StepTakeAfterCatchSeconds = 0.16f;

        private static Transform[] StepArm(Actor a) => new[]
        {
            a.Animator.GetBoneTransform(HumanBodyBones.RightUpperArm), a.Animator.GetBoneTransform(HumanBodyBones.RightLowerArm), a.Animator.GetBoneTransform(HumanBodyBones.RightHand),
        };

        /// <summary>つかみに行った腕を元へ戻す（毎コマの頭・姿勢のつなぎを外す前）。</summary>
        private void UndoStepTakeBall()
        {
            if (!_stepArmWritten) return;
            _stepArmWritten = false;
            var a = _stepThrow.On ? FielderActor(_stepThrow.Who) : null;
            if (a?.Animator == null) return;
            var arm = StepArm(a);
            for (int i = 0; i < 3; i++) if (Quaternion.Angle(arm[i].localRotation, _stepArmShown[i]) > 0.02f) return;   // 収録が書き直した
            for (int i = 0; i < 3; i++) arm[i].localRotation = _stepArmRaw[i];
        }

        /// <summary>
        /// 投げる手をグラブの中へ迎えに行かせ、球をつかんだら収録の振りかぶりへ返す。姿勢のつなぎ（<see cref="ApplyPoseBlend"/>）の
        /// 後に呼ぶ＝先に寄せると、走りの姿勢へ引き戻されて手がグラブに届かず、球だけが宙を渡った。
        /// </summary>
        private void StepTakeBall(float t)
        {
            var a = _stepThrow.On && !_stepThrow.Snap && t < _stepThrow.TRelease ? FielderActor(_stepThrow.Who) : null;
            if (a?.Animator == null) return;
            float at = StepTakeAt;
            float w = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(_stepThrow.TFire - 0.02f, at, t)) * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(at + 0.02f, at + 0.12f, t)));
            if (w <= 0f) return;
            Transform B(HumanBodyBones b) => a.Animator.GetBoneTransform(b);
            Transform ua = B(HumanBodyBones.RightUpperArm), la = B(HumanBodyBones.RightLowerArm), h = B(HumanBodyBones.RightHand), knuckle = B(HumanBodyBones.RightMiddleProximal);
            Transform gh = B(HumanBodyBones.LeftHand), gm = B(HumanBodyBones.LeftMiddleProximal), gi = B(HumanBodyBones.LeftIndexProximal), gl = B(HumanBodyBones.LeftLittleProximal);
            if (ua == null || la == null || h == null || knuckle == null || gh == null || gm == null || gi == null || gl == null) return;
            // 手はグラブのくぼみの側に置く（中心ちょうどだと、薄いグラブの甲から指が抜ける）
            var node = a.Mirrored ? a.MirrorNode : null;
            var mirrored = node != null ? node.localScale : Vector3.one;
            if (node != null) node.localScale = Vector3.one;
            try
            {
                _stepArmRaw[0] = ua.localRotation; _stepArmRaw[1] = la.localRotation; _stepArmRaw[2] = h.localRotation; _stepArmWritten = true;
                var goal = DuelCatcherPose.MittCenter(a.Animator) + PalmNormal(gh, gm, gi, gl) * 0.05f - (HandCenter(h, knuckle) - h.position);
                var rot = h.rotation;
                DuelIk.TwoBoneIk(ua, la, h, Vector3.Lerp(h.position, goal, w), 0f, null, -_root.transform.up);
                h.rotation = rot;
                _stepArmShown[0] = ua.localRotation; _stepArmShown[1] = la.localRotation; _stepArmShown[2] = h.localRotation;
            }
            finally { if (node != null) node.localScale = mirrored; }
        }

        /// <summary>球の位置: つかむまではグラブの中、つかんだら投げる手の中。</summary>
        private Vector3 StepThrowBallInHands(float t, Vector3 hand)
        {
            if (_stepThrow.Snap) return PivotSnapBall(t, hand);
            var a = FielderActor(_stepThrow.Who);
            if (a?.Animator == null) return hand;
            var mitt = GlovePocketNow(a);
            return Vector3.Lerp(mitt, hand, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(StepTakeAt - 0.02f, StepTakeAt + 0.03f, t)));
        }

        // ── 検査用 ──

        /// <summary>【テスト用】二塁を踏みながら投げる予定（投げる収録に入る・踏む・放す時刻）。無ければ false。</summary>
        public bool StepThrowForTest(out FieldPosition who, out float tFire, out float tStep, out float tRelease)
        {
            who = _stepThrow.Who; tFire = _stepThrow.TFire; tStep = _stepThrow.TStep; tRelease = _stepThrow.TRelease;
            return _stepThrow.On;
        }

        /// <summary>【テスト用】踏みながら投げる野手の、いま描かれている姿（ステージ座標。軸足＝投げる手の側の足）。</summary>
        public struct StepThrowPose
        {
            public Vector3 Hips, PivotToe, StrideToe, Hand, Mitt, Ball;
            public float HipsYawDeg;
            public float FaceOffDeg;   // 顔の向きと、送球の届く先とのずれ
        }

        public StepThrowPose StepThrowPoseForTest()
        {
            var a = FielderActor(_stepThrow.Who);
            var head = a.Animator.GetBoneTransform(HumanBodyBones.Head);
            DrawnBodyYaw(a, out float hipsYaw, out _);
            return new StepThrowPose
            {
                HipsYawDeg = hipsYaw, Mitt = _root.transform.InverseTransformPoint(DuelCatcherPose.MittCenter(a.Animator)),
                Hips = StepAt(a, HumanBodyBones.Hips), PivotToe = StepAt(a, HumanBodyBones.RightToes), StrideToe = StepAt(a, HumanBodyBones.LeftToes),
                Hand = _root.transform.InverseTransformPoint(HandCenter(a.Animator.GetBoneTransform(HumanBodyBones.RightHand), a.Animator.GetBoneTransform(HumanBodyBones.RightMiddleProximal))),
                Ball = _ball.transform.localPosition,
                FaceOffDeg = Vector3.Angle(head.TransformDirection(a.HeadFwdLocal), _root.transform.TransformPoint(_stepThrow.Target) - head.position),
            };
        }
    }
}
