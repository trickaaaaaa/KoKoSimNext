using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 捕手から投手への返球（issue #3296）。打席が続く球を捕手が捕ったあと、投げ返し、投手は後ろへ3歩下がりながら受けて、
    /// そのまま横を向いてセットに入る。動きはオーナーが動画で確認した段取り（2026-12-26 承認）。
    ///
    /// <para>収録は購入済みの3本（返球・受け取り・横を向く）。切り替えは死球・汗ぬぐいと同じ <see cref="HbBlend"/> で混ぜ、
    /// 投球の収録の0秒（いつものセット）で終わる＝次の球の投球フォームは変わらない。</para>
    ///
    /// <para>出すかどうかと、次の球までの間は呼び出し側（MatchLiveController）が球ごとに決める。ここは
    /// <see cref="OnPitchReleased(float, DuelPitchOutcome, DuelPitchFlight?)"/> の直後に <see cref="BeginReturnThrow"/> を受けて動かすだけ。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>捕手が投げ返す収録。</summary>
        public const string CatcherReturnClipName = "AA_Baseball_Catcher_To_Pitcher";

        /// <summary>返球を見せる球で、次の球までの間に足す秒（3.6秒 → 5.1秒・オーナー承認 2026-12-26）。</summary>
        public const float ReturnThrowExtraSeconds = 1.5f;

        /// <summary>
        /// ファウルのあと、次の球までの間に足す秒（issue #3525）。捕手が新しい球を投手へ投げる。打球を目で追う間を置いてから
        /// 投げ始めるぶん、捕った球の返球より長い。
        /// </summary>
        public const float FoulReturnExtraSeconds = 2.1f;

        // 段取り（球を離してからの秒）。捕手の収録は、右手がくぼみに一番近づく所（収録の0.45秒）から持ち替えられるよう少し手前から流す
        private const float RtnCatcherAt = 0.72f, RtnCatcherSeek = 0.30f, RtnCatcherSpeed = 1.25f, RtnCatcherBlend = 0.20f;
        private const float RtnTakeFrom = 0.42f, RtnTakeTo = 0.56f;      // 捕手の収録の時刻: ミットから右手へ
        private const float RtnThrowClip = 1.39f;                        // 捕手の収録の時刻: 手を離れる
        private const float RtnBallOut = RtnCatcherAt + (RtnThrowClip - RtnCatcherSeek) / RtnCatcherSpeed;   // 約1.59
        private const float RtnFlySeconds = 0.80f, RtnBallIn = RtnBallOut + RtnFlySeconds;                   // 約2.39
        private const float RtnFollowAt = 0.55f, RtnFollowSpeed = 1.5f;  // 投げ終わりの残りを速めに送る
        private const float RtnFoulFollowSpeed = 1.15f;                  // ファウルのあと。1.5だと受ける前に収録が終わり、セットの姿勢へ飛ぶ
        private const float RtnRecvAt = 1.83f, RtnRecvSpeed = 1.25f, RtnRecvBlend = 0.30f, RtnGloveClip = 1.65f;   // 受け取りの収録で球がグラブに入る時刻
        private const float RtnStepAt = 1.93f, RtnStepSeconds = 0.75f, RtnStepM = 0.72f;   // 後ろへ3歩（投げ終わりの立ち位置からプレートまで）
        private const float RtnTurnAt = 2.70f, RtnTurnSeek = 0.45f, RtnTurnSpeed = 1.35f, RtnTurnBlend = 0.40f;
        private const float RtnCatcherIdleAt = 2.75f, RtnCatcherIdleBlend = 0.35f;
        private const float RtnSetAt = 3.43f, RtnSetBlend = 0.25f;
        /// <summary>球がミットに収まってから、投げ返し始めるまでの最短[s]。遅い球はそのぶん全体を後ろへずらす。</summary>
        private const float RtnHoldMin = 0.22f, RtnLateMax = 0.12f;
        /// <summary>ファウルのあと、全体を後ろへずらす秒。足した間から決まる（投手がセットに入ってから振りかぶるまでを、捕った球とそろえる）。</summary>
        private const float RtnFoulLate = FoulReturnExtraSeconds - ReturnThrowExtraSeconds + RtnLateMax;
        private const float RtnClipYaw = 180f;       // 受け取り・横を向く収録は素で本塁と逆を向いている
        private static readonly Vector3 RtnGloveAt = new(0.02f, 1.79f, -0.36f);   // 球が入る瞬間のグラブ（投手の足元から）

        private bool _rtnOn;
        private bool _rtnFoul;      // ファウルのあと（ミットに球は無い。新しい球を投げる）
        private float _rtnT, _rtnLate, _rtnStepped, _rtnHandK;
        private int _rtnPitcher;    // 0=投げ終わり 1=下がりながら受ける 2=横を向く 3=セット
        private int _rtnCatcher;    // 0=捕ったまま 1=投げ返す 2=構えへ戻る
        private int _rtnBall;       // 0=ミットの中 1=捕手の手へ 2=飛んでいる 3=投手のグラブ 4=投手の手
        private Vector3 _rtnFrom;
        private HbBlend _rtnBlendP, _rtnBlendC;
        private readonly Vector3[] _rtnFoot = new Vector3[2];
        private bool _rtnFootReady, _rtnLeftDown;

        /// <summary>返球を見せている途中か（投手がセットに入り、次の振りかぶりへ移るまで）。</summary>
        public bool ReturnThrowActive => _rtnOn;

        /// <summary>返球の収録が3本とも有るか（無い端末ではいままでどおりの間で投げる）。</summary>
        public bool CanReturnThrow => Available && _catcher != null && _pitcher != null && _ball != null && _pitchClip != null
            && LoadClip(CatcherReturnClipName) != null && LoadClip(PitcherFrontClipName) != null && LoadClip(PitcherTurnClipName) != null;

        /// <summary>
        /// この球を捕手が投げ返す。<see cref="OnPitchReleased(float, DuelPitchOutcome, DuelPitchFlight?)"/> の直後に呼ぶ
        /// （次の球までの間には <see cref="ReturnThrowExtraSeconds"/>、ファウルは <see cref="FoulReturnExtraSeconds"/> を足しておくこと）。
        /// 始められなければ false。ファウルは対決ビューのまま見せる物だけ（守備ビューへ移る物では呼ばない）。
        /// </summary>
        public bool BeginReturnThrow()
        {
            bool foul = _lastPitchOutcome == DuelPitchOutcome.FoulContact;
            if (_rtnOn || !CanReturnThrow || !(_ballWillBeCaught || foul) || _cutCountdown < 0f || _toActive || _otActive || _woActive || _fieldPlay != null) return false;
            _rtnOn = true; _rtnFoul = foul;
            _rtnT = _rtnStepped = _rtnHandK = 0f;
            _rtnPitcher = _rtnCatcher = _rtnBall = 0;
            _rtnLate = foul ? RtnFoulLate : Mathf.Clamp(_ballArrival + RtnHoldMin - RtnCatcherAt, 0f, RtnLateMax);
            _rtnFootReady = _rtnLeftDown = false;
            _rtnBlendP = _rtnBlendC = null;
            _pitcher.EndAt = _pitcher.Clip.length - 0.02f;   // 投げ終わりを途中で切らない（受け取りへそのまま続ける）
            return true;
        }

        /// <summary>
        /// 途中でやめる（伝令・交代・継投・打席の終わり・守備の場面・左右の入れ替え）。投手をセット、捕手を構え、球を投手の手へ戻す。
        /// 返球していなければ何もしない。
        /// </summary>
        private void RtnStop()
        {
            if (!_rtnOn) return;
            _rtnOn = false; _rtnBlendP = _rtnBlendC = null;
            if (_rtnFoul) RtnDropBatted();
            SetActorClip(_pitcher, _pitchClip, 0f, _pitcher.DefaultEndAt);
            _pitcher.Speed = 0f;
            GroundFix(_pitcher);
            if (_rtnCatcher == 1) { SetActorClip(_catcher, _catcher.IdleClip, 0f, _catcher.IdleEndAt); _catcher.Speed = 1f; }
            HoldBallInHand();
            FixPitcherPoseFixes();
        }

        /// <summary>打球の表示を終える（ファウルの球から新しい球へ替える・途中でやめる）。</summary>
        private void RtnDropBatted()
        {
            if (_battedT < 0f && _batted == null) return;
            _battedT = -1f; _batted = null; _battedLeftFrame = false; _trail.Clear(); _trailNow = -1f;
        }

        /// <summary>
        /// 当たった球を見せ終える。ファウルのあとの返球の途中なら、球だけを隠して返球は続ける（<see cref="HideBall"/> は返球もやめて
        /// 投手をセットへ戻す＝受ける前に姿勢が飛ぶ。issue #3525）。
        /// </summary>
        private void EndBallShow()
        {
            if (!_rtnOn || !_rtnFoul) { HideBall(); return; }
            RtnDropBatted();
            _ballT = -1f;
            _ball.SetActive(false);
        }

        /// <summary>次の振りかぶりへ移る（カットバックの直前）。セットで止めていた投手を動かし始める。</summary>
        private void RtnHandOver()
        {
            if (!_rtnOn) return;
            _rtnOn = false; _rtnBlendP = null;
            _pitcher.EndAt = _pitcher.DefaultEndAt;
            _pitcher.Speed = 1f;
        }

        private void RtnSwitch(Actor a, ref HbBlend blend, AnimationClip clip, float seek, float speed, float endAt, Vector3 at, float? yaw, float seconds)
        {
            var from = HbCapture(a, seconds);
            var bp = a.BasePos; var br = a.BaseRot;
            a.BasePos = at;
            if (yaw is { } y) a.BaseRot = Quaternion.Euler(0f, y, 0f);
            SetActorClip(a, clip, seek, endAt);
            a.BasePos = bp; a.BaseRot = br;
            a.Speed = speed; a.Holding = false;
            GroundFix(a);
            blend = from; HbApplyBlend(from);
        }

        /// <summary>骨を動かす前（時計と収録の切り替え）。</summary>
        private void RtnBefore(float dt)
        {
            if (_rtnBlendP != null && (_rtnBlendP.T += dt) >= _rtnBlendP.Dur) _rtnBlendP = null;
            if (_rtnBlendC != null && (_rtnBlendC.T += dt) >= _rtnBlendC.Dur) _rtnBlendC = null;
            if (!_rtnOn) return;
            _rtnT += dt;
            float t = _rtnT - _rtnLate;
            if (_rtnCatcher == 0 && t >= RtnCatcherAt)
            {
                _rtnCatcher = 1;
                // 捕球の据え置き・体寄せの戻り・ミットの中の球の時計は、ここで返球が引き取る
                _catchCountdown = -1f; _catchIndex = -1; _catcherShiftT = -1f;
                var clip = LoadClip(CatcherReturnClipName);
                RtnSwitch(_catcher, ref _rtnBlendC, clip, RtnCatcherSeek + (t - RtnCatcherAt) * RtnCatcherSpeed, RtnCatcherSpeed, clip.length - 0.02f, _catcher.BasePos, null, RtnCatcherBlend);
            }
            // ファウルは、新しい球を右手に持った所から見せる（空のミットに球が急に現れない）。打球がまだ画面に見えていれば、
            // 消えるまで待つ（球は1つしか描かない）
            if (_rtnBall == 0 && _rtnCatcher >= 1 && (!_rtnFoul || (_catcher.Time >= RtnTakeTo && !BattedBallShowing) || t >= RtnBallOut))
            {
                RtnDropBatted();
                _ballInMitt = false; _ballT = -1f;
                _ball.transform.SetParent(_root.transform, true);
                _ball.transform.localScale = Vector3.one * BallRealDiameterM;
                _rtnBall = 1;
            }
            if (_rtnCatcher == 1 && t >= RtnCatcherIdleAt)
            {
                _rtnCatcher = 2;
                RtnSwitch(_catcher, ref _rtnBlendC, _catcher.IdleClip, 0f, 1f, _catcher.IdleEndAt, _catcher.BasePos, null, RtnCatcherIdleBlend);
            }

            var mound = new Vector3(0f, MoundHeight, MoundDistance);
            if (_rtnPitcher == 0 && _rtnT > RtnFollowAt) _pitcher.Speed = _rtnFoul ? RtnFoulFollowSpeed : RtnFollowSpeed;
            if (_rtnPitcher == 0 && t >= RtnRecvAt)
            {
                _rtnPitcher = 1;
                var clip = LoadClip(PitcherFrontClipName);
                RtnSwitch(_pitcher, ref _rtnBlendP, clip, RtnGloveClip - (RtnBallIn - t) * RtnRecvSpeed, RtnRecvSpeed, clip.length - 0.02f, mound - new Vector3(0f, 0f, RtnStepM), RtnClipYaw, RtnRecvBlend);
            }
            if (_rtnPitcher == 1 && t >= RtnTurnAt)
            {
                _rtnPitcher = 2;
                var clip = LoadClip(PitcherTurnClipName);
                RtnSwitch(_pitcher, ref _rtnBlendP, clip, RtnTurnSeek, RtnTurnSpeed, clip.length - 0.02f, mound, RtnClipYaw, RtnTurnBlend);
            }
            if (_rtnPitcher == 2 && t >= RtnSetAt)
            {
                _rtnPitcher = 3; _rtnBall = 4;
                RtnSwitch(_pitcher, ref _rtnBlendP, _pitchClip, 0f, 0f, _pitcher.DefaultEndAt, _pitcher.BasePos, null, RtnSetBlend);
                HoldBallInHand(keepCatcherReturn: true);
            }
        }

        /// <summary>骨を動かした後（つなぎ・足・球）。<paramref name="stepped"/>＝ポーズが進んだコマか。球はフルレートで動かす。</summary>
        private void RtnAfter(bool stepped)
        {
            if (stepped)
            {
                if (_rtnOn && _rtnPitcher == 1 && _pitcher.PoseAdvanced) RtnMoveBack();
                if (_rtnBlendP != null && _pitcher.PoseAdvanced) HbApplyBlend(_rtnBlendP);
                if (_rtnOn && _rtnPitcher == 1 && _pitcher.PoseAdvanced) RtnSteps();
                if (_rtnOn && _rtnCatcher == 1 && _catcher.PoseAdvanced) GroundFix(_catcher);   // 膝立ちで投げる収録は根の高さが変わる
                if (_rtnBlendC != null && _catcher.PoseAdvanced) HbApplyBlend(_rtnBlendC);
            }
            if (_rtnOn && _rtnBall >= 1 && _rtnBall <= 3) RtnMoveBall();
        }

        private float RtnStepU => Mathf.Clamp01((_rtnT - _rtnLate - RtnStepAt) / RtnStepSeconds);

        /// <summary>体を後ろへ運ぶ。ポーズと同じコマで動かす（足を地面に留める計算とずれない）。</summary>
        private void RtnMoveBack()
        {
            float a = Mathf.SmoothStep(0f, 1f, RtnStepU);
            _pitcher.Go.transform.localPosition += new Vector3(0f, 0f, RtnStepM * (a - _rtnStepped));
            _rtnStepped = a;
        }

        /// <summary>後ろへ3歩（右・左・右）。着いている足は置いた場所から動かさず、上げた足だけ運ぶ。</summary>
        private void RtnSteps()
        {
            float u = RtnStepU;
            if (u <= 0f) return;
            var an = _pitcher.Animator; var rt = _root.transform;
            Transform lf = an.GetBoneTransform(HumanBodyBones.LeftFoot), rf = an.GetBoneTransform(HumanBodyBones.RightFoot);
            Vector3 left = rt.InverseTransformPoint(lf.position), right = rt.InverseTransformPoint(rf.position);
            if (!_rtnFootReady) { _rtnFoot[0] = left; _rtnFoot[1] = right; _rtnFootReady = true; }
            // 着く先＝下がり切ったときに収録の足がある所（体の残りの移動ぶん先）
            var rest = new Vector3(0f, 0f, RtnStepM * (1f - Mathf.SmoothStep(0f, 1f, u)));
            Vector3 Step(Vector3 from, Vector3 to, float x0, float x1)
            {
                float x = Mathf.InverseLerp(x0, x1, u);
                return Vector3.Lerp(from, to, Mathf.SmoothStep(0f, 1f, x)) + Vector3.up * (0.28f * x * (1f - x));
            }
            Vector3 l, r;
            var half = _rtnFoot[1] + new Vector3(0f, 0f, 0.5f * RtnStepM);
            if (u < 0.5f) r = Step(_rtnFoot[1], half, 0f, 0.34f);
            else r = Step(half, right + rest, 0.66f, 1f);
            if (_rtnLeftDown) l = _rtnFoot[0];
            else
            {
                l = Step(_rtnFoot[0], left + rest, 0.32f, 0.68f);
                if (u >= 0.68f) { _rtnFoot[0] = l; _rtnLeftDown = true; }
            }
            an.GetBoneTransform(HumanBodyBones.Hips).position += Vector3.down * (0.03f * Mathf.Sin(Mathf.PI * u));
            void Leg(HumanBodyBones up, HumanBodyBones lo, Transform foot, Vector3 to)
            {
                var rot = foot.rotation;
                DuelIk.TwoBoneIk(an.GetBoneTransform(up), an.GetBoneTransform(lo), foot, rt.TransformPoint(to), 0f, rt.TransformDirection(new Vector3(0f, 0.1f, -1f)));
                foot.rotation = rot;
            }
            Leg(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, lf, l);
            Leg(HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, rf, r);
        }

        private void RtnMoveBall()
        {
            var rt = _root.transform; float t = _rtnT - _rtnLate;
            Vector3 Hand(Actor a) => rt.InverseTransformPoint(HandCenter(a.Animator.GetBoneTransform(HumanBodyBones.RightHand), a.Animator.GetBoneTransform(HumanBodyBones.RightMiddleProximal)));
            if (_rtnBall == 1 && t >= RtnBallOut) { _rtnBall = 2; _rtnFrom = Hand(_catcher); }
            if (_rtnBall == 2 && t >= RtnBallIn) _rtnBall = 3;
            Vector3 pos;
            if (_rtnBall == 1) pos = Vector3.Lerp(GlovePocketNow(_catcher), Hand(_catcher), Ssr(RtnTakeFrom, RtnTakeTo, _catcher.Time));
            else if (_rtnBall == 2)
            {
                float u = Mathf.InverseLerp(RtnBallOut, RtnBallIn, t);
                var aim = new Vector3(RtnGloveAt.x * MirrorSign(_pitcher), RtnGloveAt.y, MoundDistance + RtnGloveAt.z
                    - RtnStepM * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(RtnStepAt, RtnStepAt + RtnStepSeconds, RtnBallIn))));
                // 前半は放した時に決めた線を飛び、近づいてから描かれているグラブへ合わせる
                var to = _rtnPitcher >= 1 ? Vector3.Lerp(aim, GlovePocketNow(_pitcher), Ssr(0.7f, 0.97f, u)) : aim;
                pos = Vector3.Lerp(_rtnFrom, to, u) + Vector3.up * (4.905f * RtnFlySeconds * RtnFlySeconds * u * (1f - u));
            }
            else
            {
                // 両手が合わさってから右手へ（離れているうちに移すと、球が宙を渡って見える）
                Vector3 glove = GlovePocketNow(_pitcher), hand = Hand(_pitcher);
                _rtnHandK = Mathf.Max(_rtnHandK, 1f - Mathf.InverseLerp(0.11f, 0.20f, (hand - glove).magnitude));
                pos = Vector3.Lerp(glove, hand, _rtnHandK);
            }
            _ball.transform.localPosition = pos;
            _ball.SetActive(true);
        }

        /// <summary>投手板の見える厚み[m]。</summary>
        private const float RubberShownM = 0.012f;

        /// <summary>
        /// 投手板を、マウンドの面からわずかに出るだけの厚みにする。焼いた球場の板は面から6cm 出ていて、面の高さに立つ投手の
        /// 足が中へ埋まって見えた（issue #3296）。実物の板は土とほぼ同じ高さ。焼いた資産は変えず、組み立てるときに縦だけ縮める。
        /// </summary>
        private static void FlattenRubber(Transform rubber, Bounds b)
        {
            float k = b.size.y > RubberShownM ? RubberShownM / b.size.y : 1f;
            rubber.localScale = new Vector3(1f, k, 1f);
            rubber.localPosition = new Vector3(0f, b.min.y * (1f - k), 0f);
        }

        // ── 検査・撮影用 ──

        /// <summary>投手・捕手・球のいまの姿（ステージの座標）。首は胸に対する角度[度]。</summary>
        internal struct ReturnPose
        {
            public Vector3 LeftFoot, RightFoot, Hips, Ball, CatcherHips;
            public float NeckBowDeg, NeckTiltDeg, StepU;
            public bool PitcherAtSet, CatcherAtStance, BallInPitcherHand;
            public Quaternion[] Bones;
        }

        private static readonly HumanBodyBones[] RtnFormBones =
        {
            HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.Head, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm,
            HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg,
        };

        /// <summary>【テスト用】捕手の立ち位置の基準（ステージの座標）。</summary>
        internal Vector3 CatcherBaseForTest => _catcher.BasePos;

        /// <summary>【テスト用】いまの姿。</summary>
        internal ReturnPose ReturnPoseForTest()
        {
            var an = _pitcher.Animator; var rt = _root.transform;
            Vector3 P(HumanBodyBones b) => rt.InverseTransformPoint(an.GetBoneTransform(b).position);
            var r = new ReturnPose
            {
                LeftFoot = P(HumanBodyBones.LeftFoot), RightFoot = P(HumanBodyBones.RightFoot), Hips = P(HumanBodyBones.Hips),
                Ball = rt.InverseTransformPoint(_ball.transform.position), CatcherHips = HbHips(_catcher), StepU = RtnStepU,
                PitcherAtSet = PitcherAtSet && _pitcher.Time <= 0.01f, CatcherAtStance = _catcher.Clip == _catcher.IdleClip,
                BallInPitcherHand = _ballHeld && _ball.activeSelf, Bones = new Quaternion[RtnFormBones.Length],
            };
            for (int i = 0; i < r.Bones.Length; i++) r.Bones[i] = an.GetBoneTransform(RtnFormBones[i]).localRotation;
            if (TryHeadTurn(out _, out var spine))
            {
                var head = an.GetBoneTransform(HumanBodyBones.Head); var chest = an.GetBoneTransform(HumanBodyBones.Neck).parent;
                var side = Vector3.ProjectOnPlane(chest.InverseTransformPoint(an.GetBoneTransform(HumanBodyBones.RightUpperArm).position)
                    - chest.InverseTransformPoint(an.GetBoneTransform(HumanBodyBones.LeftUpperArm).position), spine).normalized;
                var up = chest.InverseTransformDirection(head.TransformDirection(_pitcher.HeadUpLocal));
                r.NeckBowDeg = Mathf.Atan2(Vector3.Dot(up, Vector3.Cross(side, spine).normalized), Vector3.Dot(up, spine)) * Mathf.Rad2Deg;
                r.NeckTiltDeg = Mathf.Atan2(Vector3.Dot(up, side), Vector3.Dot(up, spine)) * Mathf.Rad2Deg;
            }
            return r;
        }

        /// <summary>【撮影用】返球の段（投手・捕手・球）と、離してからの秒。次の振りかぶりに入ったか。</summary>
        public string ReturnThrowDiagForCapture() => string.Format(System.Globalization.CultureInfo.InvariantCulture,
            "on={0} t={1:F2} p={2} c={3} b={4} cut={5} outcome={6}", _rtnOn, _rtnT, _rtnPitcher, _rtnCatcher, _rtnBall, HasCutToNextWindup, _lastPitchOutcome);

        /// <summary>【テスト用】返球の段（投手・捕手・球）と、離してからの秒。</summary>
        internal (bool On, float T, int Pitcher, int Catcher, int Ball) ReturnThrowForTest => (_rtnOn, _rtnT, _rtnPitcher, _rtnCatcher, _rtnBall);
    }
}
