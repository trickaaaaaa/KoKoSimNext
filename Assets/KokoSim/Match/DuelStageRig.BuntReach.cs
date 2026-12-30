using UnityEngine;

namespace KokoSim.Unity.Match
{
    // バントのバットを球へ届かせる（issue #3535）。
    // 収録の手の位置のままだと、バットの先が本塁の真ん中まで届かず、球が芯の約50cm外側を通っていた。
    // 構えでは芯を本塁の上に置き、球が来たら通る点へ寄せる。バットは両手ごと動かし、腕が足りないぶんは腰を寄せる（足は踏んだまま）。
    public sealed partial class DuelStageRig
    {
        /// <summary>
        /// バントで当てる所の、本塁からの奥行き[m]（投手側が正）。バットは体の前に突き出して持っている＝ふつうの振り（<see cref="ContactAheadM"/>）と同じ所で
        /// 当てようとすると、バットを体の中まで引き込み、腕が胴を突き抜ける。
        /// </summary>
        private const float BuntContactAheadM = 0.62f;
        /// <summary>低い球で、バットの先を下げる角度の上限[度]。先を下げたぶん、手とひざを下げずに済む。</summary>
        private const float BuntTiltMaxDeg = 22f;
        /// <summary>バントの構えで、ふつうの構えより本塁へ近づいて立つ量[m]（前の足は打席の線の内側に残る）。腕だけで伸ばすと、外角の球で下の手のひじが腹に当たる。</summary>
        private const float BuntStandCloserM = 0.22f;
        /// <summary>構えているときの芯の場所（本塁の真ん中からの横[m]・高さ[m]）。奥行きは収録の手のまま。</summary>
        private const float BuntReadyX = 0f, BuntReadyY = 0.92f;
        /// <summary>球へ寄せ始めてから、当たる点に着くまで（球が着くまでの時間の割合）。</summary>
        private const float BuntReachFrom = 0.25f, BuntReachTo = 0.97f;
        /// <summary>バットを動かせる量と、腕が足りないときに腰を寄せる量の上限[m]。</summary>
        private const float BuntReachMaxM = 0.80f, BuntHipMaxM = 0.42f, SafetyHipMaxM = 0.60f;
        /// <summary>低い球の空振りで、球の上を通す量[m]。</summary>
        private const float BuntMissOverM = 0.17f;
        /// <summary>空振りでバットを追わせる横の限り[m]。体に近い球まで追うと、腕がたたみ切れない。</summary>
        private const float BuntMissChaseM = 0.28f;
        /// <summary>腕を伸ばし切らない割合（伸ばし切ると、ひじが1コマで裏返る）。</summary>
        private const float BuntArmStretch = 0.96f;

        private enum BuntAim { None, Hit, Miss, Take }
        private BuntAim _buntAim; private Vector3 _buntAimAt; private float _buntAimSeconds;

        /// <summary>この球でバットをどこへ出すかを決める。球の道が決まった後に呼ぶ。</summary>
        private void AimBunt(bool bunting, DuelPitchOutcome outcome, bool swung)
        {
            _buntAim = !bunting || _ball == null ? BuntAim.None
                : outcome is DuelPitchOutcome.InPlayContact or DuelPitchOutcome.FoulContact ? BuntAim.Hit
                : outcome == DuelPitchOutcome.SwingMiss || swung ? BuntAim.Miss : BuntAim.Take;
            if (_buntAim == BuntAim.None) return;
            _buntAimSeconds = _buntAim == BuntAim.Hit ? _ballArrival : (float)KokoSim.Engine.Match.Timeline.Playback.PitchFlightPath.SecondsToDepth(ReleaseVector(), _ballFlight, BuntContactAheadM);   // 空振り・見送りも、バットのある奥行きで比べる
            _buntAimAt = BallPointAt(_buntAimSeconds);
            if (_buntAim == BuntAim.Miss) _buntAimAt.y += _buntAimAt.y < BuntReadyY ? BuntMissOverM : -BatMissUnderM;   // 構えより低い球は上を、高い球は下を空振りする（低い球の下をくぐらせると、しゃがみ込む）
            if (_buntAim == BuntAim.Miss) _buntAimAt.x = Mathf.Clamp(_buntAimAt.x, -BuntMissChaseM, BuntMissChaseM);
        }

        // 当てる動きの収録（Bunt_Hitting）は走りながら当てる動きなので、構えからつなぐと体が1コマで約25cm跳ぶ。
        // 送りバントは足を止めて球の勢いを受け止めるもの＝当たるまでは構えのまま、バットとひざだけで合わせる。
        /// <summary>ファウル・空振りのあと、構え直しに入るまで[秒]（球が着いてから）。</summary>
        private const float BuntFoulPause = 0.15f, BuntMissPause = 0.35f;
        private float _buntActIn = -1f; private bool _buntRuns;   // 次の動きまで[秒]（負＝予約なし）と、それが前へ飛んだ球か

        /// <summary>前へ飛んだとき: 体を起こして打球を見る所まで（構え直しの収録の前半・[クリップ秒]）で止め、守備ビューへ移るのを待つ。一塁への走りは守備ビューが見せる（issue #1141）。</summary>
        private const float BuntWatchTo = 2.45f, BuntWatchHoldSeconds = 6f;

        /// <summary>球が着いたあとの動きを予約する: 前へ飛んだら打球を見る、ファウル・空振りなら構え直し。</summary>
        private void ScheduleBunt(DuelPitchOutcome outcome)
        {
            _swingCountdown = -1f; _batterPreLoaded = false; _buntRuns = outcome == DuelPitchOutcome.InPlayContact;
            _buntActIn = _buntRuns ? _ballArrival + (_buntSafety ? 0.03f : BuntFoulPause) : outcome == DuelPitchOutcome.FoulContact ? _ballArrival + BuntFoulPause : _ballFlight + BuntMissPause;
        }

        /// <summary>予約の時計。毎コマ、体を動かす前に呼ぶ。</summary>
        private void TickBunt(float dt)
        {
            if (_elbowAge < 9) _elbowAge++;
            if (_buntActIn < 0f || _batter?.Animator == null) return;
            _buntActIn -= dt; if (_buntActIn > 0f) return;
            _buntActIn = -1f; if (!IsBuntClip(_batter.Clip) || BuntRecovering) return;
            if (_buntRuns && _buntSafety && _buntHitClip != null) { StartBuntRun(); return; }
            if (_buntRuns) EaseBuntInto(_buntMissClip, RecoverFrom, BuntWatchTo, BuntWatchHoldSeconds, RecoverFadeIn); else BeginBuntRecovery();
        }

        /// <summary>バントの構え・当てる動きの間、バットを手ごと寄せる。バットを組んだ直後に呼ぶ。</summary>
        private void ReachBunt(bool fresh = false)
        {
            if (_batter?.Animator == null || _bat == null || !_batter.Go.activeSelf || _standingPreview || (!fresh && !_batter.PoseAdvanced)) return;
            if (BuntRecovering) { _buntAim = BuntAim.None; return; }
            float w = BuntReachWeight(); if (w <= 0.001f) return;
            var root = _root.transform; var bat = _bat.transform; float half = Mathf.Max(0.1f, _cal.BatLengthM) * 0.5f;
            // 立ち位置は毎コマ基準へ戻されている（StepActor）ので、ここで足す。左打者は鏡の親の中で右打席に立っている＝動いた量は外から見た場所で測る
            var stood = _batter.Go.transform.position; _batter.Go.transform.localPosition += Vector3.right * (-Mathf.Sign(_batter.BasePos.x) * (BuntStandCloserM + (_buntSafety ? Safety.StandCloser : 0f)) * w);
            bat.position += _batter.Go.transform.position - stood;
            var sweet = root.InverseTransformPoint(bat.position + bat.up * (half - BatSweetInsetM));
            var to = new Vector3(BuntReadyX, BuntReadyY, sweet.z);
            if (_buntAim != BuntAim.None)
            {
                float t = _ballT >= 0f ? _ballT : _buntAimSeconds, u = Ssr(BuntReachFrom * _buntAimSeconds, BuntReachTo * _buntAimSeconds, t);
                to = _buntAim == BuntAim.Take ? Vector3.Lerp(to, sweet, u) : Vector3.Lerp(to, _buntAimAt, u);   // 見送る球はバットを引く（収録の手の位置まで戻す）
            }
            var off = Vector3.ClampMagnitude(to - sweet, BuntReachMaxM) * w;
            // 低い球は、下の手を軸にバットの先も下げる
            float go = _buntSafety ? SafetyGo() : 0f, back = go > 0f ? Safety.BatBackHit * go * (_batter.Mirrored ? -1f : 1f) : 0f, droop = go > 0f ? Safety.DroopHit * go : 0f;
            var turn = Quaternion.AngleAxis(back, Vector3.up); var pivot = bat.position - bat.up * (half - 0.12f); float lever = 2f * half - BatSweetInsetM - 0.12f, low = Mathf.Clamp(-off.y * 0.55f, lever * Mathf.Sin(droop * Mathf.Deg2Rad), lever * Mathf.Sin(BuntTiltMaxDeg * Mathf.Deg2Rad));
            if (low > 0.001f) turn = Quaternion.AngleAxis(-Mathf.Asin(low / lever) * Mathf.Rad2Deg, Vector3.Cross(turn * bat.up, Vector3.up).normalized) * turn;
            var move = root.TransformVector(off) - (turn * (bat.position + bat.up * (half - BatSweetInsetM) - pivot) - (bat.position + bat.up * (half - BatSweetInsetM) - pivot));
            Vector3 Carry(Vector3 at) => pivot + turn * (at - pivot) + move;

            var an = _batter.Animator; Transform B(HumanBodyBones b) => an.GetBoneTransform(b);
            Transform hips = B(HumanBodyBones.Hips), lh = B(HumanBodyBones.LeftHand), rh = B(HumanBodyBones.RightHand), lu = B(HumanBodyBones.LeftUpperArm), ru = B(HumanBodyBones.RightUpperArm), ll = B(HumanBodyBones.LeftLowerArm), rl = B(HumanBodyBones.RightLowerArm);
            Vector3 lt = Carry(lh.position), rt = Carry(rh.position); Quaternion lr = turn * lh.rotation, rr = turn * rh.rotation;
            if (_buntSafety) PoseSafetyBody();
            float reachL = (Vector3.Distance(lu.position, ll.position) + Vector3.Distance(ll.position, lh.position)) * BuntArmStretch, reachR = (Vector3.Distance(ru.position, rl.position) + Vector3.Distance(rl.position, rh.position)) * BuntArmStretch;
            Vector3 Short(Vector3 from, Vector3 at, float reach) { var d = at - from; return d.magnitude <= reach ? Vector3.zero : d.normalized * (d.magnitude - reach); }
            Vector3 lean = Short(ru.position, rt, reachR); lean += Short(lu.position + lean, lt, reachL); lean = Vector3.ClampMagnitude(lean, _buntSafety ? SafetyHipMaxM : BuntHipMaxM);
            if (lean.sqrMagnitude > 1e-8f)
            {
                var f = new Transform[] { B(HumanBodyBones.LeftFoot), B(HumanBodyBones.RightFoot) }; Vector3 p0 = f[0].position, p1 = f[1].position; Quaternion q0 = f[0].rotation, q1 = f[1].rotation;
                hips.position += lean;
                DuelIk.TwoBoneIk(B(HumanBodyBones.LeftUpperLeg), B(HumanBodyBones.LeftLowerLeg), f[0], p0, 0f); f[0].rotation = q0;
                DuelIk.TwoBoneIk(B(HumanBodyBones.RightUpperLeg), B(HumanBodyBones.RightLowerLeg), f[1], p1, 0f); f[1].rotation = q1;
            }
            lh.rotation = lr; rh.rotation = rr; PlaceBuntHand(0, lt); PlaceBuntHand(1, rt);
            bat.SetPositionAndRotation(Carry(bat.position), turn * bat.rotation);
        }

        private readonly Vector3[] _elbowWas = new Vector3[2]; private int _elbowAge = 9;   // 1つ前のコマの、肩からひじへの向き（左, 右・ステージの向き）と、それから何コマ経ったか

        /// <summary>
        /// 腕の行き先を決める（0=左 1=右）。ひじは体の外・下へ向けたいが、手がちょうどその向きに来ると曲がる側が決まらず裏返る。
        /// 1つ前のコマの向きから少しずつ寄せて、どのコースへ動かしても続いて見えるようにする。
        /// </summary>
        private void PlaceBuntHand(int s, Vector3 at)
        {
            var an = _batter.Animator; bool left = s == 0; Transform B(HumanBodyBones b) => an.GetBoneTransform(b); var root = _root.transform;
            Transform ua = B(left ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm), la = B(left ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm), hand = B(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand); var turned = hand.rotation;
            var across = Vector3.ProjectOnPlane(B(HumanBodyBones.RightUpperArm).position - B(HumanBodyBones.LeftUpperArm).position, Vector3.up).normalized; var out_ = (Vector3.down * 0.75f + across * (left ? -0.65f : 0.65f)).normalized;
            var was = _elbowAge <= 2 ? root.TransformDirection(_elbowWas[s]) : (la.position - ua.position).normalized;
            DuelIk.TwoBoneIk(ua, la, hand, at, 0f, Vector3.Slerp(was, out_, 0.25f)); hand.rotation = turned;
            _elbowWas[s] = root.InverseTransformDirection(la.position - ua.position).normalized; if (s == 1) _elbowAge = 0;
        }

        /// <summary>バットを寄せる割合。ふつうの構えからバントの構えへの移行は、その進みに合わせる。</summary>
        private float BuntReachWeight()
        {
            if (_batter.Clip != _buntLoopClip && _batter.Clip != _buntIdleToStanceClip) return 0f;
            return _batter.Clip == _buntIdleToStanceClip ? BuntBatFlatWeight() : 1f;
        }

        /// <summary>検査用: 球が当たる点と、バットの中心線との距離[m]。</summary>
        internal float BuntBallToBatForTest()
        {
            var bat = _bat.transform; float half = Mathf.Max(0.1f, _cal.BatLengthM) * 0.5f; var d = _root.transform.TransformPoint(BallPointAt(_ballArrival)) - bat.position;
            return (d - bat.up * Mathf.Clamp(Vector3.Dot(d, bat.up), -half, half)).magnitude;
        }
    }
}
