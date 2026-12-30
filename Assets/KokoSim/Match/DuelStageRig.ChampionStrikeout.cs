using KokoSim.Engine.Match.Field;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 優勝を決める三振（2026-12-30 オーナー指摘・試作）。三振になった瞬間に対決ビューのまま喜びの場面を始める:
    /// 投手は拳を腰へ引きつけて沈み、突き上げ、もう一度握り込んでから跳ぶ。捕手は立ち上がって両手を上げ、マウンドへ走り出す。
    /// 球審のコールと打者はいつもの進み方のまま。約2.5秒でマウンドの場面（<see cref="CutChampionToMound"/>）へ切り替わる。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>対決ビューのまま見せる長さ[s]（投手が動き始めてから）。</summary>
        private const float ChDuelSeconds = 2.5f;
        /// <summary>動き始め: 空振りは球が届いてから、見逃しは球審のコールの少し前から[s]。</summary>
        private const float ChAfterCatchSeconds = 0.26f, ChBeforeCallSeconds = 0.06f;
        /// <summary>捕手が立ち上がる・走り出す時刻[s]。両手を下ろし始めるのは走り出してしばらくしてから。</summary>
        private const float ChCatcherRiseAt = 0.30f, ChCatcherRunAt = 0.85f, ChCatcherArmsDownAt = 2.4f;
        /// <summary>マウンドの寄りの長さ[s]（対決ビューから続けるとき）。捕手が飛び込んでくるまで。</summary>
        private const float ChCloseAfterDuelSeconds = 2.1f;

        private float _chArm = -1f;      // 場面を始めるまでの残り[s]（負＝予約なし）
        private int _chArmBench;
        private bool _chArm1B;
        private bool _chDuel;            // 対決ビューのまま場面を流しているところか
        private bool _chFromDuel;        // 対決ビューから続けた場面か
        private bool _chCatcherUp;       // 捕手が捕った形を解いて立ち上がったか
        private float _chCutT;           // マウンドの場面へ切り替わった時刻（場面の時計）
        private HbBlend _chRise;         // 捕手が捕った形から立ち上がるつなぎ
        private float _chRunW;           // 捕手の足を走る線の上へ置き直す効き（0〜1）
        private float _chYaw0;           // ガッツポーズへ移る前の投手の根の向き[度]

        /// <summary>対決ビューのまま喜びの場面を流しているか（札や投球チャートはまだ残す）。</summary>
        public bool ChampionInDuelView => _woActive && _chDuel;

        /// <summary>検査用: 優勝の場面が始まってからの秒数。</summary>
        internal float ChampionSceneSecondsForCapture => _woT;

        /// <summary>
        /// 優勝を決める三振の球を放した直後に呼ぶ。球が捕手に届いたら（見逃しはコールに合わせて）対決ビューのまま喜びを始める。
        /// </summary>
        public void ArmChampionStrikeout(int benchCount, bool bench1B, bool calledStrike)
        {
            if (!Available || _woActive || benchCount <= 0) return;
            _chArm = calledStrike ? Mathf.Max(0f, CallMomentSeconds - ChBeforeCallSeconds) : _ballArrival + ChAfterCatchSeconds;
            _chArmBench = benchCount;
            _chArm1B = bench1B;
            // 対決ビューを見せ終わったところで試合終了へ進むように、結果の据え置き（コールの時刻から数える）を合わせる
            PendingResultHoldSeconds = _chArm + ChDuelSeconds - CallMomentSeconds;
        }

        private void TickChampionArm(float dt)
        {
            if (_chArm < 0f) return;
            _chArm -= dt;
            if (_chArm >= 0f) return;
            _chArm = -1f;
            if (BeginChampionScene(_chArmBench, _chArm1B, duel: true)) KokoSim.Unity.Audio.MatchSfx.PlayCheer();
        }

        /// <summary>投手をその場のガッツポーズへ、打者を振り終わりの形のまま止める。</summary>
        private void BeginChampionDuel()
        {
            foreach (var m in _woMembers)
            {
                if (m.Winner)
                {
                    _chYaw0 = m.Yaw;
                    StartWoCheer(m);
                }
                else if (m.A == _catcher)
                {
                    m.Delay = ChCatcherRunAt;
                    m.Straight = true;
                }
                else m.Delay += 0.35f;   // 対決ビューの間に走り出す（画面の外から入ってくる）
            }
            HoldBatterFinish(ChDuelSeconds + 1f);
        }

        /// <summary>対決ビューのまま流している間の1コマ（<see cref="Tick"/> の最後。球審・打者・球はいつもの処理が進めた後）。</summary>
        private void StepChampionDuel(float dt, bool stepped)
        {
            _woPosedThisTick = stepped;
            _woT += dt;
            StepWalkoffScene(dt);
            StepChampionCatcher(dt, stepped);
            PoseChampionCatcher(dt);
        }

        /// <summary>対決ビューからマウンドの場面へ切り替える（試合終了の時に呼ぶ）。</summary>
        public void CutChampionToMound()
        {
            if (!ChampionInDuelView) return;
            _chDuel = false;
            _chCutT = _woT;
            DejectOffense();
            HideBall();
            StepChampionCamera();
        }

        // ---- 捕手 --------------------------------------------------------------------------------

        /// <summary>捕った形から立ち上がって両手を突き上げ、そのまま走り出す。手はしばらくして下ろす。</summary>
        private void StepChampionCatcher(float dt, bool stepped)
        {
            var m = ChampionCatcher();
            if (m == null || _woT < ChCatcherRiseAt) return;
            if (!_chCatcherUp)
            {
                _chCatcherUp = true;
                HideBall();   // 球はミットの中
                var stand = LoadClip(WoStandClipName);
                _chRise = HbCapture(_catcher, 0.36f);   // いま見えている形（ミットを着弾点へ寄せた後）から混ぜる
                WoRelease(_catcher);
                SetActorClip(_catcher, stand, 0f, 0f);
                _catcher.IdleClip = stand;
                _catcher.Speed = 1f;
                m.Yaw = YawToward(m.Pos, WoCenter);
                stepped = true;
                m.PoseDirty = true;
            }
            // 混ぜた後の骨で接地を取り直すと上下に震えるので、ポーズを書き直したコマだけ置く
            if (m.Leg == WoLeg.Wait && stepped) PlaceFielder(_catcher, m.Pos.x, m.Pos.y, m.Yaw);
        }

        /// <summary>手を上げて走る間に残す、肩の左右のひねりと胴の横揺れの割合。走りの収録は腕を振る前提なので、そのままだと胴だけがくねる。</summary>
        private const float ChArmsUpSwayKeep = 0.2f, ChArmsUpHipKeep = 0.3f;

        /// <summary>
        /// 立ち上がった捕手の両腕（ポーズを書き直したコマだけ・場面が切り替わってからも続く）。手を上げている間は腕を振らないので、
        /// 肩は進む方向へ向けたまま保ち、手のひらも前へ向けておく（収録のひねりを残すと、胴がくねりミットが回る）。
        /// </summary>
        private void PoseChampionCatcher(float dt)
        {
            if (!_chFromDuel || !_chCatcherUp) return;
            var m = ChampionCatcher();
            if (m == null) return;
            if (_chRise != null) _chRise.T += dt;
            bool running = m.Leg == WoLeg.Run || m.Leg == WoLeg.Brake;
            _chRunW = Mathf.MoveTowards(_chRunW, running ? 1f : 0f, dt / 0.20f);
            if (!m.PoseDirty && !(_woPosedThisTick && _catcher.PoseAdvanced)) return;
            if (m.Leg == WoLeg.Cheer) return;   // 輪に着いてからは、ほかの選手と同じ喜び方
            m.PoseDirty = false;

            var an = _catcher.Animator;
            if (_chRise != null)
            {
                if (_chRise.T >= _chRise.Dur) _chRise = null;
                else HbApplyBlend(_chRise);
            }
            var to = m.Slot - m.Pos;
            var fwd = to.sqrMagnitude > 0.04f ? _root.transform.TransformDirection(new Vector3(to.x, 0f, to.y)).normalized : FaceForward(an, _catcher);
            var right = Vector3.Cross(Vector3.up, fwd).normalized;
            float w = Ssr(ChCatcherRiseAt + 0.04f, ChCatcherRiseAt + 0.32f, _woT) * (1f - Ssr(ChCatcherArmsDownAt, ChCatcherArmsDownAt + 0.45f, _woT));
            var ankle = new Vector3[2];
            var sole = new Quaternion[2];
            for (int k = 0; k < 2; k++) { ankle[k] = FootOf(_catcher, k).position; sole[k] = FootOf(_catcher, k).rotation; }
            if (w > 0f) SteadyHips(an, right, w * (1f - ChArmsUpHipKeep));
            if (_chRunW > 0f) StraightenStride(an, right, ankle, sole, _chRunW);
            if (w > 0f)
            {
                SteadyTorso(an, fwd, right, w * (1f - ChArmsUpSwayKeep));
                for (int s = 0; s < 2; s++)
                {
                    RaiseArm(an, s == 1, fwd, right, w, 0.95f, 0f);
                    PalmForward(an, s == 1, right, w);
                }
            }
        }

        private WoMember ChampionCatcher()
        {
            foreach (var m in _woMembers) if (m.A == _catcher) return m;
            return null;
        }

        /// <summary>走る線から左右の足首までの距離[m]と、収録の左右の動きを残す割合。</summary>
        private const float ChStrideHalfWidthM = 0.06f, ChStrideSwayKeep = 0.25f;

        /// <summary>
        /// 左右の足を、進む線の両側へ置き直す（前後と高さは収録のまま）。走りの収録は進む向きに対して体が約13度斜めを向いていて、
        /// 正面から見ると足が体の中心をまたぐ。体をまっすぐ向けたぶん、足の横ずれをここで取る。
        /// </summary>
        private void StraightenStride(Animator an, Vector3 right, Vector3[] ankle, Quaternion[] sole, float w)
        {
            var o = _catcher.Go.transform.position;
            var hips = an.GetBoneTransform(HumanBodyBones.Hips).position;
            for (int k = 0; k < 2; k++)
            {
                var thigh = an.GetBoneTransform(k == 0 ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg);
                float side = Mathf.Sign(Vector3.Dot(thigh.position - hips, right));
                float lat = Vector3.Dot(ankle[k] - o, right);
                float want = side * ChStrideHalfWidthM + (lat - side * ChStrideHalfWidthM) * ChStrideSwayKeep;
                // 膝の曲がり方は収録のまま、付け根から脚ごとわずかに開閉する
                var foot = FootOf(_catcher, k);
                RotateBoneWorld(thigh, foot.position - thigh.position, ankle[k] + right * ((want - lat) * w) - thigh.position);
                foot.rotation = sole[k];
            }
        }

        /// <summary>腰のひねりと左右の傾きを <paramref name="w"/> の割合で戻す。脚は向きを保つ＝足の運びは収録のまま。</summary>
        private static void SteadyHips(Animator an, Vector3 right, float w)
        {
            var hips = an.GetBoneTransform(HumanBodyBones.Hips);
            var rl = an.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            var ll = an.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
            var spine = an.GetBoneTransform(HumanBodyBones.Spine);
            Quaternion r0 = rl.rotation, l0 = ll.rotation, s0 = spine.rotation;
            var line = (rl.position - ll.position).normalized;
            hips.rotation = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(line, right), w) * hips.rotation;
            rl.rotation = r0;
            ll.rotation = l0;
            spine.rotation = s0;
        }

        /// <summary>肩の並びを進む方向と直角へ、胴の横の傾きを真っすぐへ戻す（前への傾きと頭の向きは収録のまま）。<paramref name="w"/>＝戻す割合。</summary>
        private static void SteadyTorso(Animator an, Vector3 fwd, Vector3 right, float w)
        {
            var head = an.GetBoneTransform(HumanBodyBones.Head);
            var hips = an.GetBoneTransform(HumanBodyBones.Hips);
            var ra = an.GetBoneTransform(HumanBodyBones.RightUpperArm);
            var la = an.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            var headRot = head.rotation;
            for (int i = 0; i < ChTorso.Length; i++)
            {
                var b = an.GetBoneTransform(ChTorso[i]);
                if (b == null) continue;
                float share = w / (ChTorso.Length - i);   // 残りを、残った骨の数で割って受け持つ
                var line = ra.position - la.position;
                line.y = 0f;
                float yaw = Vector3.SignedAngle(line, right, Vector3.up);
                b.rotation = Quaternion.AngleAxis(yaw * share, Vector3.up) * b.rotation;
                var trunk = (ra.position + la.position) * 0.5f - hips.position;
                float lean = Mathf.Atan2(Vector3.Dot(trunk, right), trunk.y) * Mathf.Rad2Deg;
                b.rotation = Quaternion.AngleAxis(lean * share, fwd) * b.rotation;
            }
            head.rotation = headRot;
        }

        /// <summary>上げた手のひらを前へ向ける（前腕の軸まわりに、前腕と手で半分ずつ回す）。</summary>
        private static void PalmForward(Animator an, bool leftSide, Vector3 right, float w)
        {
            var lo = an.GetBoneTransform(leftSide ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
            var hand = an.GetBoneTransform(leftSide ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
            var index = an.GetBoneTransform(leftSide ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal);
            var little = an.GetBoneTransform(leftSide ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal);
            if (index == null || little == null) return;
            var axis = (hand.position - lo.position).normalized;
            var inward = -ArmOutward(an, leftSide, right);   // 手のひらが前なら、人差し指の側が内を向く
            float roll = Vector3.SignedAngle(Vector3.ProjectOnPlane(index.position - little.position, axis), Vector3.ProjectOnPlane(inward, axis), axis);
            lo.rotation = Quaternion.AngleAxis(roll * 0.5f * w, axis) * lo.rotation;
            hand.rotation = Quaternion.AngleAxis(roll * 0.5f * w, axis) * hand.rotation;
        }

        // ---- 投手のガッツポーズ --------------------------------------------------------------------

        /// <summary>
        /// 1つの形。腕の向きは（外・上・前）で書く。U＝上腕 L＝前腕、G が付くのはグラブの腕。
        /// Ease: 0＝止まって出て止まる 1＝だんだん速く 2＝だんだん遅く（1→2 と続けると途中で止まらない）。
        /// </summary>
        private readonly struct ChKey
        {
            public readonly float T, Knee, Pitch, Twist;
            public readonly Vector3 U, L, GU, GL;
            public readonly int Ease;
            public ChKey(float t, int ease, Vector3 u, Vector3 l, Vector3 gu, Vector3 gl, float knee, float pitch, float twist)
            { T = t; Ease = ease; U = u; L = l; GU = gu; GL = gl; Knee = knee; Pitch = pitch; Twist = twist; }
        }

        private static readonly ChKey[] ChGutsKeys =
        {
            // 拳を腰の横へ引きつけて沈む
            new(0.30f, 0, new(0.40f, -0.70f, -0.55f), new(-0.10f, 0.10f, 1.00f), new(0.35f, -0.80f, 0.35f), new(-0.50f, 0.35f, 0.75f), 46f, 24f, 16f),
            // 体の前を通して突き上げる
            new(0.40f, 1, new(0.25f, -0.05f, 0.95f), new(-0.05f, 1.00f, 0.25f), new(0.40f, -0.85f, 0.15f), new(-0.30f, 0.20f, 0.90f), 22f, 8f, -8f),
            new(0.53f, 2, new(0.18f, 1.00f, 0.12f), new(-0.05f, 1.00f, 0.05f), new(0.45f, -0.80f, -0.20f), new(-0.20f, 0.30f, 0.90f), 4f, -12f, -12f),
            new(0.76f, 0, new(0.20f, 1.00f, 0.06f), new(-0.05f, 1.00f, 0.02f), new(0.45f, -0.80f, -0.24f), new(-0.20f, 0.35f, 0.90f), 8f, -14f, -10f),
            // 握り込む（肘を張って拳を顔の横へ）→ もう一度
            new(0.95f, 0, new(0.85f, 0.10f, 0.35f), new(-0.25f, 1.00f, 0.15f), new(0.60f, -0.70f, 0.10f), new(-0.35f, 0.60f, 0.75f), 28f, 10f, 4f),
            new(1.06f, 0, new(0.80f, 0.32f, 0.32f), new(-0.20f, 1.00f, 0.10f), new(0.60f, -0.62f, 0.12f), new(-0.35f, 0.70f, 0.70f), 12f, 0f, 0f),
            new(1.18f, 0, new(0.85f, 0.10f, 0.35f), new(-0.25f, 1.00f, 0.15f), new(0.60f, -0.70f, 0.10f), new(-0.35f, 0.60f, 0.75f), 32f, 10f, 4f),
        };

        /// <summary>突き上げた勢いで足が浮く時間[s]。</summary>
        private const float ChGutsHopAt = 0.46f, ChGutsAirSeconds = 0.24f;

        private static ChKey ChGutsAt(float t)
        {
            if (t <= ChGutsKeys[0].T) return ChGutsKeys[0];
            for (int i = 1; i < ChGutsKeys.Length; i++)
            {
                var b = ChGutsKeys[i];
                if (t > b.T) continue;
                var a = ChGutsKeys[i - 1];
                float u = (t - a.T) / (b.T - a.T);
                u = b.Ease == 1 ? u * u : b.Ease == 2 ? 1f - (1f - u) * (1f - u) : u * u * (3f - 2f * u);
                return new ChKey(t, 0, Slerp(a.U, b.U, u), Slerp(a.L, b.L, u), Slerp(a.GU, b.GU, u), Slerp(a.GL, b.GL, u),
                    Mathf.Lerp(a.Knee, b.Knee, u), Mathf.Lerp(a.Pitch, b.Pitch, u), Mathf.Lerp(a.Twist, b.Twist, u));
            }
            return ChGutsKeys[ChGutsKeys.Length - 1];
            static Vector3 Slerp(Vector3 p, Vector3 q, float u) => Vector3.Slerp(p.normalized, q.normalized, u);
        }

        /// <summary>
        /// 投げ終わりの体の向きから正面へ、収録のつなぎと同じ重みで根を回す（つなぎの間は体の向きが2つの収録で違うので、
        /// 別々に回すと一度よそを向いてから戻る）。
        /// </summary>
        private float ChGutsYaw(WoMember m, float want)
        {
            var a = m.A;
            float u = a.FadeRemaining > 0f && a.FadeDuration > 1e-4f ? Mathf.Clamp01(1f - a.FadeRemaining / a.FadeDuration) : 1f;
            return Mathf.LerpAngle(_chYaw0, want, u * u * (3f - 2f * u));
        }

        /// <summary>ガッツポーズ（立ち姿勢の収録の上で骨を動かす）。最後の握り込みの沈みから、そのまま仲間と跳ぶ動きへ続く。</summary>
        private void ApplyChGuts(WoMember m)
        {
            var an = m.A.Animator;
            var fwd = FaceForward(an, m.A);
            var right = Vector3.Cross(Vector3.up, fwd).normalized;
            float since = _woT - m.CheerStartT, end = ChGutsKeys[ChGutsKeys.Length - 1].T;
            float w = Ssr(0.02f, 0.24f, since);
            var k = ChGutsAt(since);

            float knee = k.Knee, hop = 0f, jump = 0f, pump = 0f;
            float air = (since - ChGutsHopAt) / ChGutsAirSeconds;
            if (air > 0f && air < 1f) hop = 4f * (9.81f * ChGutsAirSeconds * ChGutsAirSeconds / 8f) * air * (1f - air);
            if (since > end)
            {
                // 跳躍の沈みのまん中から入る＝握り込んで沈んだ形とつながる
                ChJumpAt(Mathf.Repeat(since - end + ChCrouchSeconds * 0.5f, ChCrouchSeconds + ChAirSeconds + ChRestSeconds), out knee, out hop, out pump);
                jump = Ssr(0f, 0.20f, since - end);
            }
            m.HopM = hop * w;
            for (int s = 0; s < 2; s++) BendKnee(an, s == 0, right, knee * w);

            // 胴: 前へ倒す・反らす・ひねる（背骨と胸で半分ずつ）
            float pitch = k.Pitch * (1f - jump) * w, twist = k.Twist * (1f - jump) * w * MirrorSign(m.A);
            foreach (var hb in ChTorso)
            {
                var b = an.GetBoneTransform(hb);
                if (b == null) continue;
                RotateBoneWorld(b, Vector3.up, Quaternion.AngleAxis(pitch * 0.5f, right) * Vector3.up);
                RotateBoneWorld(b, fwd, Quaternion.AngleAxis(twist * 0.5f, Vector3.up) * fwd);
            }

            for (int s = 0; s < 2; s++)
            {
                bool glove = s == 1;
                var o = ArmOutward(an, glove, right);
                Vector3 Dir(Vector3 v) => (o * v.x + Vector3.up * v.y + fwd * v.z).normalized;
                Vector3 u = Dir(glove ? k.GU : k.U), l = Dir(glove ? k.GL : k.L);
                float clav = Mathf.Clamp01(u.y);
                if (jump > 0f)
                {
                    RaiseArmDirs(an, glove, fwd, right, glove ? 0.92f : 1f, pump, out var ju, out var jl);
                    u = Vector3.Slerp(u, ju, jump);
                    l = Vector3.Slerp(l, jl, jump);
                    clav = Mathf.Lerp(clav, 1f, jump);
                }
                AimArm(an, glove, right, w, u, l, clav);
            }
            HbHand(an, false, HandShapes.Protect, w * (1f - jump));   // 握りこぶし → 跳ぶときに人差し指を立てる
            if (jump > 0f) HbHand(an, false, ChPoint, jump);
        }

        private static readonly HumanBodyBones[] ChTorso = { HumanBodyBones.Spine, HumanBodyBones.Chest };
    }
}
