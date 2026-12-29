using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 「打った瞬間」の本塁打を対決ビューのまま見送る間、投手が打球の方を振り返る（issue #3471）。
    ///
    /// <para>どこまで動くかは、並べた動画でオーナーが選んだ（体ごと向き直る案・2026-12-29）。振り返る収録は無いので、立つ収録に骨の後直しを重ねて作る。動き出しは 顔 → 肩 → 腰 → 足 の順。
    /// 打球の側の足から2歩で向き直り、向いた後も遠ざかる球を顔で追う。向きは打球の実際の行き先から決める。</para>
    ///
    /// <para>これが無いと、投球の収録がリリースから1.5秒で打ち切られ、球が飛んでいる最中に次の球の構えへ戻ってしまう。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>振り返った後の立ち姿の収録。</summary>
        public const string PitcherWatchClipName = "AA_Baseball_Pitcher_Standing_Idle_Loop";

        // 段取り（当たってからの秒）
        private const float PwHeadAt = 0.14f, PwHeadFull = 0.36f;    // 顔が球を追い始める〜追いつく
        private const float PwSwitchAt = 0.30f, PwBlendS = 0.36f;    // 投げ終わりの後ろ足が着いてから、立つ収録へつなぐ
        private const float PwHipsAt = 0.34f, PwHipsEnd = 0.96f;     // 腰が回る
        private const float PwShoulderLead = 0.07f, PwHeadLead = 0.15f;   // 肩と顔が腰より先に回る時間
        private const float PwStep1At = 0.38f, PwStep1End = 0.62f, PwStep2At = 0.62f, PwStep2End = 0.90f;
        private const float PwStepLiftM = 0.07f;
        private const float PwSinkM = 0.045f;                        // 向き直る前の沈み
        private const float PwNeckMaxDeg = 68f;                      // 顔が胸から左右へ回せる限り
        private const float PwLookDelay = 0.06f;                     // 目が球に遅れる時間
        private const float PwHeadShare = 0.72f;                     // 見上げる角度のうち頭が受け持つ割合（残りは目で追う）
        private const float PwLookSeconds = 1.8f;                    // 体を向ける先＝この時刻の球の方向
        // 向き直った後の立ち方。正面までは回りきらず、後ろの足に体重を乗せて、残りは肩と顔で向く（気をつけに見えない）
        private const float PwOpenDeg = 24f;                         // 腰が球の方向に対して残す角度
        private const float PwShoulderShare = 0.45f;                 // そのうち肩で戻す割合
        private const float PwStanceWide = 1.35f, PwStanceStagger = 0.13f;   // 足の横幅の倍率・前後のずれ[m]
        private const float PwRestM = 0.045f;                        // 体重を乗せた足への腰の寄り

        private bool _pwOn, _pwSwitched;
        private float _pwT, _pwYaw0, _pwYaw1, _pwDelay;              // 向きは[度]。0=センター・+=一塁側。回る向きどおりに続いた値で持つ
        private int _pwFirst;                                        // 先に動かす足（0=左脚 1=右脚の骨）
        private HbBlend _pwBlend;
        private KokoSim.Engine.Match.Timeline.Playback.PlaybackBallSegment _pwBall;   // 球を画面から消した後も目で追う
        private float _pwAim;                                        // 球の方向（_pwYaw1 は腰の向き）
        private readonly Vector3[] _pwFrom = new Vector3[2], _pwTo = new Vector3[2];
        private readonly Quaternion[] _pwFromRot = new Quaternion[2], _pwToRot = new Quaternion[2];
        private readonly Vector3[] _pwToeFrom = new Vector3[2];       // 着いていたつま先（ステージ座標）＝その場で回る軸
        private Vector3 _pwHip0, _pwHip1;                            // 腰の真下（ステージ座標）

        /// <summary>打球の方を振り返っているところか。</summary>
        public bool PitcherWatchingHomeRun => _pwOn;

        /// <summary>
        /// 振り返りを始める（球がバットに当たった時に1回呼ぶ）。打球が無い・収録が無い環境では何もしない。
        /// </summary>
        public void WatchHomeRunFromMound()
        {
            if (!Available || _pwOn || _pitcher?.Animator == null || _batted == null || _fieldPlay != null || LoadClip(PitcherWatchClipName) == null) return;
            var b = _batted.At(System.Math.Min(PwLookSeconds, _batted.T1 - _batted.T0));
            var from = StagePos(_pitcher);
            float aim = Mathf.Atan2((float)b.X - from.x, (float)b.Y - from.z) * Mathf.Rad2Deg;
            // 回る側: 打球の側から。ほぼ正面へ返った球は、投げ終わりで体が流れている側（右投げなら一塁側）から
            float natural = _pitcher.Mirrored ? -1f : 1f;
            float side = Mathf.Abs(aim) < 10f ? natural : Mathf.Sign(aim);
            _pwBall = _batted; _pwAim = aim;
            _pwYaw1 = aim + side * PwOpenDeg;                         // 回ってきた側に少し残す
            _pwYaw0 = 180f * side;                                    // 本塁向き（回る側から数えた値）
            _pwDelay = side == natural ? 0f : 0.05f;                  // 体の流れと逆へ回るぶん、少し遅れる
            _pwOn = true; _pwSwitched = false; _pwT = 0f; _pwBlend = null;
            _pitcher.EndAt = 0f;                                      // 構えへ戻る打ち切りを外す（つなぐまで投げ終わりを流し続ける）
        }

        /// <summary>途中でやめて、投球の収録の頭（いつもの構え）へ戻す。振り返っていなければ何もしない。</summary>
        private void PwStop()
        {
            if (!_pwOn) return;
            _pwOn = false; _pwBlend = null;
            // 投球の収録を流し終えたときと同じ状態（FinishOneShot）
            SetActorClip(_pitcher, _pitchClip, 0f, _pitcher.DefaultEndAt); _pitcher.Speed = 1f; _pitcher.Holding = _pitcher.HoldAtEnd;
            GroundFix(_pitcher); FixPitcherPoseFixes();
        }

        private float PwYawOf(Vector3 stageDir) => Mathf.Atan2(stageDir.x, stageDir.z) * Mathf.Rad2Deg;
        private Vector3 PwS(Vector3 world) => _root.transform.InverseTransformPoint(world);
        private Vector3 PwW(Vector3 stage) => _root.transform.TransformPoint(stage);
        private Quaternion PwYawRot(float deg) => Quaternion.AngleAxis(deg, _root.transform.up);

        private Transform PwBone(HumanBodyBones b) => _pitcher.Animator.GetBoneTransform(b);
        private static Transform FootOf(Actor a, int k) => a.Animator.GetBoneTransform(k == 0 ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot);
        private static Transform ToeOf(Actor a, int k) => a.Animator.GetBoneTransform(k == 0 ? HumanBodyBones.LeftToes : HumanBodyBones.RightToes);
        private Transform PwFoot(int k) => FootOf(_pitcher, k);

        /// <summary>左右に並んだ2つの骨から、体の正面の向き[度]を出す（鏡映した左投げ・左打ちでも本当の向き）。</summary>
        private float FacingOf(Actor a, HumanBodyBones left, HumanBodyBones right)
        {
            var r = _root.transform.InverseTransformDirection(a.Animator.GetBoneTransform(right).position - a.Animator.GetBoneTransform(left).position); r.y = 0f;
            return PwYawOf(Vector3.Cross(r.normalized, Vector3.up) * MirrorSign(a));
        }
        private float PwFacing(HumanBodyBones left, HumanBodyBones right) => FacingOf(_pitcher, left, right);

        /// <summary>足首からつま先への向き[度]。</summary>
        private float FootYawOf(Actor a, int k)
        {
            var toe = ToeOf(a, k); if (toe == null) return FacingOf(a, HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg);
            return PwYawOf(_root.transform.InverseTransformDirection(toe.position - FootOf(a, k).position));
        }

        /// <summary>骨を動かす前（時計と、立つ収録への切り替え）。</summary>
        private void PwBefore(float dt)
        {
            if (!_pwOn) return;
            _pwT += dt;
            if (_pwBlend != null && (_pwBlend.T += dt) >= _pwBlend.Dur) _pwBlend = null;
            if (_pwSwitched || _pwT < PwSwitchAt) return;
            _pwSwitched = true;

            var hips = PwBone(HumanBodyBones.Hips);
            for (int k = 0; k < 2; k++) { _pwFrom[k] = PwS(PwFoot(k).position); _pwFromRot[k] = PwFoot(k).rotation; _pwToeFrom[k] = ToeOf(_pitcher, k) != null ? PwS(ToeOf(_pitcher, k).position) : _pwFrom[k]; }
            _pwHip0 = PwS(hips.position); _pwHip0.y = 0f;
            float start = PwFacing(HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg);
            while (start - _pwYaw0 > 180f) start -= 360f;
            while (start - _pwYaw0 < -180f) start += 360f;
            _pwYaw0 = start;

            var clip = LoadClip(PitcherWatchClipName);
            var from = HbCapture(_pitcher, PwBlendS);
            var bp = _pitcher.BasePos; var br = _pitcher.BaseRot;
            _pitcher.BasePos = new Vector3(_pwHip0.x * MirrorSign(_pitcher), bp.y, _pwHip0.z); _pitcher.BaseRot = Quaternion.Euler(0f, WpClipYaw, 0f);
            SetActorClip(_pitcher, clip, 0f, 0f);
            _pitcher.BasePos = bp; _pitcher.BaseRot = br;
            _pitcher.Speed = 1f; _pitcher.Holding = false; _pitcher.HoldRemaining = 0f;
            GroundFix(_pitcher);

            // 立ち姿の足の置き方を、向き直った先へ回して置く
            float clipYaw = PwFacing(HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg);
            var hipS = PwS(hips.position); hipS.y = 0f;
            var ahead = Quaternion.Euler(0f, _pwYaw1, 0f) * Vector3.forward;
            _pwHip1 = _pwHip0 + ahead * 0.10f;
            var turn = Quaternion.Euler(0f, _pwYaw1 - clipYaw, 0f);
            for (int k = 0; k < 2; k++)
            {
                var f = PwS(PwFoot(k).position); float y = f.y; f.y = 0f;
                _pwTo[k] = turn * ((f - hipS) * PwStanceWide); _pwTo[k].y = y;
                _pwToRot[k] = PwYawRot(_pwYaw1 - clipYaw) * PwFoot(k).rotation;
            }
            // 先に出すのは、回る側の足
            float sideSign = Mathf.Sign(_pwYaw0 - _pwYaw1);   // 本塁向きから見て、+なら一塁側から回る
            var toFirst = _pwFrom[0] - _pwFrom[1]; toFirst.y = 0f;
            _pwFirst = toFirst.x * sideSign >= 0f ? 0 : 1;
            // 後から寄せる足は少し後ろへ引き、つま先を外へ開いて体重を乗せる
            for (int k = 0; k < 2; k++)
            {
                float y = _pwTo[k].y; var p = _pwHip1 + _pwTo[k] + Quaternion.Euler(0f, _pwYaw1, 0f) * Vector3.forward * (k == _pwFirst ? 0.5f : -0.5f) * PwStanceStagger;
                p.y = y; _pwTo[k] = p;
                if (k != _pwFirst) _pwToRot[k] = PwYawRot(12f * sideSign) * _pwToRot[k];
            }
            _pwBlend = from; HbApplyBlend(from);
        }

        private float PwTurnAt(float t) => Mathf.LerpUnclamped(_pwYaw0, _pwYaw1, Ssr(PwHipsAt + _pwDelay, PwHipsEnd + _pwDelay, t));

        /// <summary>骨を動かした後（ポーズを書き直したコマだけ）。</summary>
        private void PwAfter()
        {
            if (!_pwOn) return;
            if (_pwSwitched) PwBody(_pwT);
            PwLook(_pwT);
        }

        private void PwBody(float t)
        {
            var hips = PwBone(HumanBodyBones.Hips); var spine = PwBone(HumanBodyBones.Spine); var chest = PwBone(HumanBodyBones.Chest);
            var up = _root.transform.up;
            float clipYaw = PwFacing(HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg), yaw = PwTurnAt(t);

            // 腰: 向きを回し、着いている足の上へ寄りながら沈む
            var hs = PwS(hips.position); float move = Ssr(PwStep1At, PwStep2End, t);
            var ground = Vector3.Lerp(_pwHip0, _pwHip1, move);
            float onSecond = Ssr(PwStep1At - 0.08f, PwStep1At + 0.06f, t) * (1f - Ssr(PwStep1End - 0.05f, PwStep1End + 0.08f, t));
            float onFirst = Ssr(PwStep1End - 0.02f, PwStep2At + 0.10f, t) * (1f - Ssr(PwStep2End - 0.05f, PwStep2End + 0.12f, t));
            var pf = _pwFrom[1 - _pwFirst]; var pt = _pwTo[_pwFirst]; pf.y = pt.y = 0f;
            ground += (pf - ground) * (0.35f * onSecond) + (pt - ground) * (0.35f * onFirst);
            // 向き終わったら後ろの足へ体重を預け、そのまま少しずつ乗り続ける（止まりきらない）
            var rest = _pwTo[1 - _pwFirst] - _pwHip1; rest.y = 0f; float settle = Ssr(PwStep2End - 0.06f, 1.16f, t) + 0.25f * Ssr(1.1f, 2.2f, t);
            ground += rest.normalized * (PwRestM * settle);
            float sink = PwSinkM * Ssr(0.30f, 0.50f, t) * (1f - Ssr(0.70f, 1.02f, t));
            hips.position = PwW(new Vector3(ground.x, hs.y - sink - 0.012f * settle, ground.z));
            hips.rotation = PwYawRot(yaw - clipYaw) * hips.rotation;
            // 体重の抜けた側の腰が下がる
            var ahead = PwYawRot(yaw) * _root.transform.forward; var restW = _root.transform.TransformDirection(rest.normalized);
            float tilt = -4f * settle * Mathf.Sign(Vector3.Dot(Vector3.Cross(up, ahead), restW));
            hips.rotation = Quaternion.AngleAxis(-tilt, ahead) * hips.rotation; spine.rotation = Quaternion.AngleAxis(tilt, ahead) * spine.rotation;

            // 肩は腰より先に回る
            float lead = PwTurnAt(t + PwShoulderLead) - yaw + (_pwAim - _pwYaw1) * PwShoulderShare * Ssr(PwHipsAt + 0.15f, PwHipsEnd, t);
            spine.rotation = PwYawRot(lead * 0.5f) * spine.rotation; chest.rotation = PwYawRot(lead * 0.5f) * chest.rotation;
            if (_pwBlend != null) HbApplyBlend(_pwBlend);

            // 見上げるぶん胸を反らす
            var right = Vector3.ProjectOnPlane(PwBone(HumanBodyBones.RightUpperArm).position - PwBone(HumanBodyBones.LeftUpperArm).position, up).normalized * MirrorSign(_pitcher);
            float bend = -5f * Ssr(0.40f, 0.90f, t);
            spine.rotation = Quaternion.AngleAxis(bend * 0.5f, right) * spine.rotation; chest.rotation = Quaternion.AngleAxis(bend * 0.5f, right) * chest.rotation;

            // 足: 着いているあいだは動かさず、順に1歩ずつ置き直す
            for (int k = 0; k < 2; k++)
            {
                bool first = k == _pwFirst; float a = first ? PwStep1At : PwStep2At, b = first ? PwStep1End : PwStep2End;
                a += _pwDelay; b += _pwDelay;
                float s = Ssr(a, b, t), raw = Mathf.Clamp01(Mathf.InverseLerp(a, b, t));
                // 着いている足は、つま先を軸に腰について少しだけ回る（つま先は地面の上で滑らない）
                float pivot = Mathf.Clamp(yaw - _pwYaw0, -32f, 32f);
                var from = _pwToeFrom[k] + Quaternion.Euler(0f, pivot, 0f) * (_pwFrom[k] - _pwToeFrom[k]);
                var p = Vector3.Lerp(from, _pwTo[k], s); p.y = Mathf.Lerp(from.y, _pwTo[k].y, Mathf.Clamp01(s * 2f)) + PwStepLiftM * Mathf.Sin(raw * Mathf.PI);
                var fr = PwYawRot(pivot) * _pwFromRot[k];
                PlaceLeg(_pitcher, k, PwW(p), Quaternion.Slerp(fr, _pwToRot[k], s), yaw);
            }
        }

        /// <summary>片脚を、足首の行き先と足の向きへ合わせる。膝は足と体の向きの間へ曲げる。</summary>
        private void PlaceLeg(Actor a, int k, Vector3 ankle, Quaternion rot, float bodyYaw)
        {
            Transform B(HumanBodyBones b) => a.Animator.GetBoneTransform(b);
            var thigh = B(k == 0 ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg);
            var shin = B(k == 0 ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg);
            var foot = FootOf(a, k); var hips = B(HumanBodyBones.Hips);
            float leg = (Vector3.Distance(thigh.position, shin.position) + Vector3.Distance(shin.position, foot.position)) * WpLegReach;
            float over = Vector3.Distance(thigh.position, ankle) - leg; if (over > 0f) hips.position -= _root.transform.up * over;
            foot.rotation = rot; float fy = FootYawOf(a, k);
            var pole = PwYawRot(Mathf.LerpAngle(fy, bodyYaw, 0.5f)) * _root.transform.forward;
            DuelIk.TwoBoneIk(thigh, shin, foot, ankle, 0f, pole);
            foot.rotation = rot;
        }

        /// <summary>顔で球を追う。首と頭に分け、胸から見て無理のない範囲で止める。</summary>
        private void PwLook(float t)
        {
            float w = Ssr(PwHeadAt, PwHeadFull, t); if (w <= 0f || _pwBall == null) return;
            var neck = PwBone(HumanBodyBones.Neck); var head = PwBone(HumanBodyBones.Head); if (neck == null || head == null) return;
            var b = _pwBall.At(System.Math.Min(Mathf.Max(0f, t - PwLookDelay), _pwBall.T1 - _pwBall.T0));
            var ball = new Vector3((float)b.X, (float)b.H, (float)b.Y); var eye = PwS(head.position); var to = ball - eye;
            float flat = new Vector2(to.x, to.z).magnitude, elev = Mathf.Clamp(Mathf.Atan2(to.y, Mathf.Max(flat, 0.5f)) * Mathf.Rad2Deg, -5f, 44f) * PwHeadShare;
            float chestYaw = PwFacing(HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm);
            // 顔は球の方向まで回りきる（腰は少し手前で止まる）
            float lead = t + PwHeadLead + 0.10f * (1f - Ssr(0.5f, 0.9f, t));
            float path = Mathf.LerpUnclamped(180f * Mathf.Sign(_pwYaw0 - _pwAim), _pwAim, Ssr(PwHipsAt + _pwDelay, PwHipsEnd + _pwDelay, lead));
            float yaw = Mathf.Lerp(path, path + Mathf.DeltaAngle(path, PwYawOf(to)), Ssr(0.80f, 1.10f, t));
            float off = Mathf.DeltaAngle(chestYaw, yaw);
            yaw = chestYaw + Mathf.Clamp(off, -PwNeckMaxDeg, PwNeckMaxDeg);
            var want = Quaternion.Euler(-elev, yaw, 0f) * Vector3.forward;
            var wantW = _root.transform.TransformDirection(want); var up = _root.transform.up;
            Quaternion Delta(float share)
            {
                var f = head.TransformDirection(_pitcher.HeadFwdLocal); var u = head.TransformDirection(_pitcher.HeadUpLocal);
                var q = Quaternion.LookRotation(wantW, up) * Quaternion.Inverse(Quaternion.LookRotation(f, u));
                return Quaternion.Slerp(Quaternion.identity, q, share);
            }
            neck.rotation = Delta(0.45f * w) * neck.rotation;
            head.rotation = Delta(w) * head.rotation;
        }

        /// <summary>検査用の実測。向きは[度]（0=センター・+=一塁側）、位置はステージ座標[m]。</summary>
        internal readonly struct HomeRunWatchProbe
        {
            public readonly float Time, HipsYaw, ShoulderYaw, FaceYaw, FaceUpDeg, BallYaw; public readonly Vector3 Hips, LeftToe, RightToe; public readonly string Clip;
            public HomeRunWatchProbe(float t, float hips, float shoulder, float face, float up, float ball, Vector3 h, Vector3 lt, Vector3 rt, string clip)
            { Time = t; HipsYaw = hips; ShoulderYaw = shoulder; FaceYaw = face; FaceUpDeg = up; BallYaw = ball; Hips = h; LeftToe = lt; RightToe = rt; Clip = clip; }
        }

        internal HomeRunWatchProbe MeasureHomeRunWatch()
        {
            var head = PwBone(HumanBodyBones.Head); var f = _root.transform.InverseTransformDirection(head.TransformDirection(_pitcher.HeadFwdLocal)).normalized;
            float ball = 0f;
            if (_pwBall != null) { var b = _pwBall.At(System.Math.Min(_pwT, _pwBall.T1 - _pwBall.T0)); var eye = PwS(head.position); ball = PwYawOf(new Vector3((float)b.X - eye.x, 0f, (float)b.Y - eye.z)); }
            Vector3 Toe(int k) => PwS((ToeOf(_pitcher, k) ?? PwFoot(k)).position);
            return new HomeRunWatchProbe(_pwT, PwFacing(HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg), PwFacing(HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm),
                PwYawOf(f), Mathf.Asin(Mathf.Clamp(f.y, -1f, 1f)) * Mathf.Rad2Deg, ball, PwS(PwBone(HumanBodyBones.Hips).position), Toe(0), Toe(1), _pitcher.Clip != null ? _pitcher.Clip.name : "");
        }
    }
}
