using KokoSim.Engine.Match.Field;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 優勝の場面（2026-12-30 オーナー依頼・試作）。守って勝った決勝の最後のアウトで、投手がその場で両手を突き上げ、
    /// 捕手 → 内野手 → ベンチ → 外野手 の順にマウンドへ駆け寄り、人差し指を空へ突き上げて跳ぶ。
    /// 走る・止まる・輪に並ぶ・負けた側がうなだれる仕組みはサヨナラの場面（DuelStageRig.Walkoff）と同じ物を使い、
    /// ここは「喜ぶのが守備側」「集まる場所が投手の足もと」「喜び方」「カメラ」だけを持つ。表示だけで、試合の結果には触れない。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        private bool _woChampion;
        private Vector2 _chCenter;

        /// <summary>人だかりの中心。</summary>
        private Vector2 WoCenter => _woChampion ? _chCenter : DuelTuning.WalkoffCenter;

        /// <summary>優勝の場面を流しているか。</summary>
        public bool ChampionSceneActive => _woActive && _woChampion;

        /// <summary>輪の半径[m]と人数。サヨナラより詰める（投手を囲んで押し合う）。</summary>
        private static readonly float[] ChRingRadius = { 1.10f, 1.95f, 2.80f, 3.60f };
        private static readonly int[] ChRingCapacity = { 7, 12, 17, 22 };   // 20人なら投手＋7人＋12人でちょうど2重の輪

        /// <summary>
        /// 喜び方。輪の全員が跳ぶ: 人差し指を突き上げるのを中心に、バンザイを混ぜる（片腕か両腕かは人ごとの位相で分かれる）。
        /// 勝利の収録は深くしゃがみ込む所があり、輪の中では具合が悪そうに見えるので、投手の最初のガッツポーズにだけ使う。
        /// </summary>
        private static readonly (string Clip, WoCheerKind Kind)[] ChCheers =
        {
            (WoStandClipName, WoCheerKind.NumberOne),
            (WoStandClipName, WoCheerKind.NumberOne),
            (WoStandClipName, WoCheerKind.Banzai),
            (WoStandClipName, WoCheerKind.NumberOne),
            (WoStandClipName, WoCheerKind.NumberOne),
            ("AA_Baseball_Pitcher_Emotion_Victory_Type01", WoCheerKind.Clip),
            (WoStandClipName, WoCheerKind.Guts),
        };
        private const int ChJump = 0, ChVictory = 5, ChGuts = 6;
        /// <summary>輪で使う種類の数（<see cref="ChVictory"/> は投手だけ）。</summary>
        private const int ChCrowdKinds = 5;
        /// <summary>投手がその場のガッツポーズから、仲間と一緒に跳ぶ動きへ移る時刻[s]。</summary>
        private const float ChPitcherJoinSeconds = 1.45f;

        private (string Clip, WoCheerKind Kind) WoCheerOf(WoMember m) => _woChampion ? ChCheers[m.CheerClip] : WoCheers[m.CheerClip];

        /// <summary>人差し指だけ立てた手（伸ばした人差し指＋握り込んだ残り）。</summary>
        private static readonly Vector3[] ChPoint = MakePoint();
        private static Vector3[] MakePoint()
        {
            var r = (Vector3[])HandShapes.Protect.Clone();
            for (int i = 3; i < 6; i++) r[i] = HandShapes.Halt[i];
            return r;
        }

        /// <summary>走り出す遅れ[s]。捕手が真っ先、外野は少し遅れて気づく。</summary>
        private static float ChDelay(FieldPosition p) => p switch
        {
            FieldPosition.Pitcher => 0.12f,
            FieldPosition.Catcher => 0.30f,
            FieldPosition.FirstBase => 0.42f,
            FieldPosition.ThirdBase => 0.36f,
            FieldPosition.SecondBase => 0.50f,
            FieldPosition.Shortstop => 0.46f,
            FieldPosition.CenterField => 0.60f,
            _ => 0.70f,
        };

        /// <summary>
        /// 優勝の場面を始める（守備側が勝って試合が終わったとき）。<paramref name="benchCount"/>＝勝った側のベンチ入りの人数
        /// （守っている9人を含む）。<paramref name="bench1B"/>＝そのベンチが一塁側か。組めなければ false。
        /// </summary>
        public bool BeginChampionScene(int benchCount, bool bench1B) => BeginChampionScene(benchCount, bench1B, duel: false);

        private bool BeginChampionScene(int benchCount, bool bench1B, bool duel)
        {
            if (!Available || _woActive || benchCount <= 0) return false;
            if (!EnsureWalkoffPool()) return false;
            EnsureFieldCast();
            if (_fieldCast.Count == 0) return false;
            foreach (var a in _woPool) Repaint(a, _defenseColors);   // 喜ぶのは守っていた側
            HbStop();
            WpStop(); RtnStop();
            PwStop();

            _woNoPlay = _fieldPlay == null;
            if (_woNoPlay)
            {
                _woPitcherSnap = Snapshot(_pitcher);
                _woCatcherSnap = Snapshot(_catcher);
                PlaceFieldCastAtDefault();
                SetFieldCastVisible(true);
                _woBatterWasActive = _batter?.Go != null && _batter.Go.activeSelf;
                _woBatWasActive = _bat != null && _bat.activeSelf;
            }
            _woArmed = false;
            _woActive = true;
            _woChampion = true;
            _chDuel = duel;
            _chCatcherUp = false;
            _chCutT = 0f;
            _chFromDuel = duel;
            _woHomeRun = false;
            _woBench1B = bench1B;
            _woT = _woTGather = _woTCelebrate = 0f;
            _woAllCheerT = -1f;
            _woCount = Mathf.Min(benchCount, AllFieldPositions.Length + WalkoffPoolMax);
            _woMembers.Clear();

            // 中心＝投手のいる所（一塁カバーなどでマウンドを離れていたらマウンド）
            var pp = StagePos(_pitcher);
            _chCenter = new Vector2(pp.x, pp.z);
            var mound = new Vector2(0f, MoundDistance);
            bool pitcherOnMound = Vector2.Distance(_chCenter, mound) < 3f;
            if (!pitcherOnMound) _chCenter = mound;

            // ① 守っていた9人（いる場所から）
            foreach (var pos in AllFieldPositions)
            {
                var a = FielderActor(pos);
                if (a?.Go == null || _woMembers.Count >= _woCount) continue;
                var p = StagePos(a);
                _woMembers.Add(new WoMember
                {
                    A = a, Fielder = true, Winner = pos == FieldPosition.Pitcher, Pos = new Vector2(p.x, p.z), Yaw = StageYaw(a),
                    Leg = WoLeg.Wait, Delay = ChDelay(pos),
                });
                if (duel && pos == FieldPosition.Catcher) continue;   // 立ち上がるまで捕った形のまま止めておく（止めを解くと構えへ跳ぶ）
                WoRelease(a);
            }
            // ② ベンチから出てくる選手
            float sx = bench1B ? 1f : -1f;
            int pool = 0;
            var sprint = LoadClip(WoSprintClipName);
            while (_woMembers.Count < _woCount && pool < _woPool.Count)
            {
                int k = pool;
                var a = _woPool[pool++];
                var start = new Vector2((WoBenchFront1B.x + (k % 5) * 1.1f) * sx, WoBenchFront1B.y + (k / 5) * 1.3f + (k % 2) * 0.4f);
                _woMembers.Add(new WoMember { A = a, Pos = start, Leg = WoLeg.Wait, Delay = 0.35f + WoBenchDelay(k) });
            }
            for (int i = pool; i < _woPool.Count; i++)
            {
                _woPool[i].Go.SetActive(false);
                _woPool[i].Enabled = false;
            }

            AssignWalkoffSlots();
            for (int i = 0; i < _woMembers.Count; i++)
            {
                var m = _woMembers[i];
                m.Phase = Mathf.Repeat(i * 0.37f, 1f);
                if (m.Winner) m.CheerClip = duel ? ChGuts : ChVictory;
                if (m.Fielder) continue;
                var a = m.A;
                a.Go.SetActive(true);
                a.Enabled = true;
                a.HoldAtEnd = false;
                a.Holding = false;
                a.HoldRemaining = 0f;
                a.DefaultEndAt = 0f;
                a.IdleEndAt = 0f;
                SetRootMotion(a, false);
                SetActorClip(a, sprint, m.Phase * sprint.length, 0f);
                a.IdleClip = sprint;
                a.Speed = 0f;
                m.Yaw = YawToward(m.Pos, m.Slot) - WoSprintMoveDir;
                PlaceFielder(a, m.Pos.x, m.Pos.y, m.Yaw);
            }

            if (_errorMark != null) _errorMark.SetActive(false);
            if (duel) { BeginChampionDuel(); return true; }
            DejectOffense();
            HideBall();
            StepChampionCamera();
            return true;
        }

        /// <summary>投球・守備のときの止め方（打ち切り・据え置き・根の移動）を外して、場面が動かせるようにする。</summary>
        private static void WoRelease(Actor a)
        {
            a.HoldAtEnd = false;
            a.Holding = false;
            a.HoldRemaining = 0f;
            a.DefaultEndAt = 0f;
            a.IdleEndAt = 0f;
            a.SpeedSwitchAt = -1f;
            SetRootMotion(a, false);
        }

        /// <summary>負けた攻撃側（打者・残っている走者）をその場でうなだれさせる。バットは足もとの地面へ置く。</summary>
        private void DejectOffense()
        {
            var defeated = LoadClip(WoPitcherDefeatedClipName);
            var stand = LoadClip(WoStandClipName);
            if (stand == null) return;
            void Droop(Actor a)
            {
                if (a?.Go == null || !a.Go.activeInHierarchy) return;
                a.HoldAtEnd = false;
                a.Holding = false;
                a.HoldRemaining = 0f;
                a.DefaultEndAt = 0f;
                a.IdleEndAt = 0f;
                SetRootMotion(a, false);
                CrossfadeActorToClip(a, defeated ?? stand, 0f, 0f, 0.4f);
                a.IdleClip = stand;
                a.Speed = 1f;
            }
            if (_woNoPlay)
            {
                Droop(_batter);
                if (_bat != null && _batter?.Go != null && _batter.Go.activeSelf)
                {
                    float side = _batter.Mirrored ? 1f : -1f;   // 置き方は守備ビューの LayBatOnGround と同じ
                    var root = _root.transform;
                    var axis = new Vector3(side * 0.4f, 0f, 0.92f).normalized;
                    _bat.transform.SetPositionAndRotation(
                        root.TransformPoint(new Vector3(side * GroundBatSideM, GroundBatHeightM, GroundBatBackM)),
                        Quaternion.FromToRotation(Vector3.up, root.TransformDirection(axis)));
                }
            }
            foreach (var r in _runnerCast) Droop(r);
        }

        // ---- カメラ ----------------------------------------------------------------------------

        /// <summary>
        /// 寄り（投手の横から。捕手とベンチが画面へ飛び込んでくる）を見せる秒数と、そのあとの引きの絵で回り込む秒数。
        /// 引きも低い位置から撮る＝満員のスタンドが背景に入る（高いと土と芝だけになる）。
        /// </summary>
        private const float ChCloseSeconds = 3.1f, ChPushSeconds = 9f;

        private void StepChampionCamera()
        {
            foreach (var m in _woMembers)
                if (m.Winner && m.Leg == WoLeg.Cheer && m.CheerClip == ChVictory && _woT >= ChPitcherJoinSeconds)
                {
                    m.CheerClip = ChJump;
                    StartWoCheer(m);
                }
            var c = new Vector3(_chCenter.x, 0f, _chCenter.y);
            float ct = _woT - _chCutT, close = _chFromDuel ? ChCloseAfterDuelSeconds : ChCloseSeconds;
            if (ct < close)
            {
                float u = Mathf.SmoothStep(0f, 1f, ct / close);
                FramePreview(c + Vector3.Lerp(new Vector3(3.4f, 1.25f, -5.6f), new Vector3(4.6f, 1.6f, -7.4f), u),
                    c + new Vector3(-0.3f * u, 1.30f, 0f), Mathf.Lerp(2.7f, 3.9f, u));
                return;
            }
            float k = Mathf.Clamp01((ct - close) / ChPushSeconds);
            k = 1f - (1f - k) * (1f - k);   // はじめ速く、だんだんゆっくり
            // 中堅のバックスクリーン（暗い壁）を避け、右中間〜右翼の客席を背負う方位の間で回り込む
            float bearing = Mathf.Lerp(54f, 29f, k) * Mathf.Deg2Rad, dist = Mathf.Lerp(13.5f, 9.5f, k);
            FramePreview(
                c + new Vector3(-Mathf.Sin(bearing) * dist, Mathf.Lerp(2.9f, 1.9f, k), -Mathf.Cos(bearing) * dist),
                c + new Vector3(0f, Mathf.Lerp(1.15f, 1.5f, k), 0f),
                Mathf.Lerp(6.4f, 4.3f, k));
        }

        // ---- 人差し指を突き上げて跳ぶ -------------------------------------------------------------

        /// <summary>1回の跳躍: 沈んで伸びる[s]・宙にいる[s]・着いてからの間[s]。高さは滞空時間から決まる（g·t²/8）。</summary>
        private const float ChCrouchSeconds = 0.20f, ChAirSeconds = 0.36f, ChRestSeconds = 0.08f;
        private const float ChCrouchDeg = 34f, ChAirKneeDeg = 20f;

        /// <summary>
        /// 立ち姿勢の収録の上で、投げる手の人差し指を空へ突き上げ、膝を沈めてから跳ぶ。膝を曲げたぶんは接地の補正が体を下げる
        /// （足は地面に着いたまま沈む）。跳ぶ高さと滞空時間は重力に合わせる。もう片方の腕は、低く構えるか一緒に上げる。
        /// </summary>
        private void ApplyChNumberOne(WoMember m)
        {
            var an = m.A.Animator;
            var fwd = FaceForward(an, m.A);
            var right = Vector3.Cross(Vector3.up, fwd).normalized;
            float cycle = (ChCrouchSeconds + ChAirSeconds + ChRestSeconds) * (0.95f + 0.10f * m.Phase);
            float since = _woT - m.CheerStartT;
            float w = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(since / 0.28f));
            float t = Mathf.Repeat(since + m.Phase * cycle, cycle) / cycle * (ChCrouchSeconds + ChAirSeconds + ChRestSeconds);

            ChJumpAt(t, out float knee, out float hop, out float pump);
            m.HopM = hop * w;

            for (int s = 0; s < 2; s++) BendKnee(an, s == 0, right, knee * w);

            // 突き上げる腕: ほぼ真上（少し前・少し外）。跳ぶ拍に合わせて肘が軽く曲がり伸びる
            bool both = m.Winner || m.Phase > 0.62f;
            RaiseArm(an, false, fwd, right, w, 1f, pump);
            RaiseArm(an, true, fwd, right, w, both ? 0.92f : 0.08f, pump);
            HbHand(an, false, ChPoint, w);
            HbHand(an, true, HandShapes.Protect, w);   // 握りこぶし（グラブの手は描かれないので影響しない）
        }

        /// <summary>跳躍1回の中の時刻から、膝の曲げ[度]・跳ね[m]・腕の拍（−1＝沈む 〜 1＝伸びる）を出す。</summary>
        private static void ChJumpAt(float t, out float knee, out float hop, out float pump)
        {
            knee = hop = pump = 0f;
            if (t < ChCrouchSeconds)
            {
                float u = t / ChCrouchSeconds;
                knee = ChCrouchDeg * Mathf.Sin(u * Mathf.PI);
                pump = -Mathf.Sin(u * Mathf.PI);
            }
            else if (t < ChCrouchSeconds + ChAirSeconds)
            {
                float u = (t - ChCrouchSeconds) / ChAirSeconds;
                hop = 4f * (9.81f * ChAirSeconds * ChAirSeconds / 8f) * u * (1f - u);
                knee = ChAirKneeDeg * Mathf.Sin(u * Mathf.PI);
                pump = Mathf.Sin(u * Mathf.PI);
            }
        }

        /// <summary>膝を曲げる（腿を前へ・すねを後ろへ・足裏の向きは保つ）。</summary>
        private static void BendKnee(Animator an, bool leftSide, Vector3 right, float deg)
        {
            if (deg < 0.01f) return;
            var up = an.GetBoneTransform(leftSide ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg);
            var lo = an.GetBoneTransform(leftSide ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg);
            var foot = an.GetBoneTransform(leftSide ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot);
            var toe = an.GetBoneTransform(leftSide ? HumanBodyBones.LeftToes : HumanBodyBones.RightToes);
            if (up == null || lo == null || foot == null) return;
            var thigh = lo.position - up.position;
            var shin = foot.position - lo.position;
            var sole = toe != null ? toe.position - foot.position : Vector3.zero;
            RotateBoneWorld(up, thigh, Quaternion.AngleAxis(-deg, right) * thigh);
            RotateBoneWorld(lo, foot.position - lo.position, Quaternion.AngleAxis(deg, right) * shin);
            if (toe != null) RotateBoneWorld(foot, toe.position - foot.position, sole);
        }

        /// <summary>腕を上げる。<paramref name="lift"/>＝1で頭の上へまっすぐ、小さいほど低く構えて肘を曲げる。</summary>
        private static void RaiseArm(Animator an, bool leftSide, Vector3 fwd, Vector3 right, float w, float lift, float pump)
        {
            RaiseArmDirs(an, leftSide, fwd, right, lift, pump, out var wantU, out var wantL);
            AimArm(an, leftSide, fwd, right, w, wantU, wantL, lift > 0.6f ? 1f : 0f);
        }

        /// <summary>外向き＝体の中心から肩へ（鏡映でも正しい側になるよう、骨の位置から取る）。</summary>
        private static Vector3 ArmOutward(Animator an, bool leftSide, Vector3 right)
        {
            var up = an.GetBoneTransform(leftSide ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
            var chest = an.GetBoneTransform(HumanBodyBones.Chest) ?? an.GetBoneTransform(HumanBodyBones.Spine);
            return right * Mathf.Sign(Vector3.Dot(up.position - chest.position, right));
        }

        private static void RaiseArmDirs(Animator an, bool leftSide, Vector3 fwd, Vector3 right, float lift, float pump, out Vector3 wantU, out Vector3 wantL)
        {
            var outward = ArmOutward(an, leftSide, right);
            var high = (Vector3.up + fwd * 0.10f + outward * 0.16f).normalized;
            var low = (Vector3.down * 0.80f + fwd * 0.42f + outward * 0.30f).normalized;   // 低い腕は胸の前で握る
            wantU = Vector3.Slerp(low, high, lift);
            var bend = Mathf.Lerp(0.75f, 0.10f, lift) + Mathf.Max(0f, -pump) * 0.35f;     // 沈むときに肘が曲がる
            var bent = Vector3.up + fwd * Mathf.Lerp(0.45f, 0.10f, lift) - outward * Mathf.Lerp(0.28f, 0.50f, lift);   // 高く上げた腕の肘は、前でなく頭の上へ曲がる
            wantL = Vector3.Slerp(wantU, bent.normalized, Mathf.Clamp01(bend));
        }

        /// <summary>
        /// 肘の曲がる面の軸（右腕も左腕も、外・上・前で書いた同じ式）。下ろした腕を前へ曲げるときは内向き、真上に上げた腕を頭の上へ
        /// 曲げるときは前向き。まっすぐに近い腕は向きが決まらないので、その間を上げ具合でつなぐ。
        /// </summary>
        private static Vector3 ElbowAxis(Vector3 u, Vector3 l, Vector3 outward, Vector3 fwd)
        {
            Vector3 C(Vector3 v) => new Vector3(Vector3.Dot(v, outward), v.y, Vector3.Dot(v, fwd));
            Vector3 a = C(u), b = C(l);
            float raised = Mathf.Clamp01((a.y + 1f) * 0.5f);
            var c = Vector3.Cross(a, b) + Vector3.Lerp(Vector3.left, Vector3.forward, raised) * 0.12f;
            return (outward * c.x + Vector3.up * c.y + fwd * c.z).normalized;
        }

        /// <summary>上腕の向きと肘の軸から、親のローカル空間の向きを作る（鏡映の下でも同じ式で効く）。</summary>
        private static Quaternion ElbowFrame(Transform bone, Vector3 along, Vector3 axis)
            => Quaternion.LookRotation(bone.parent.InverseTransformDirection(along), bone.parent.InverseTransformDirection(axis));

        /// <summary>
        /// 上腕と前腕を、決めた向きへ重み <paramref name="w"/> で向ける。<paramref name="clavicle"/>＝肩ごと上げる割合。
        ///
        /// <para>人の体と同じ動かし方にする: 肩は「上腕の向き」と「肘の曲がる面」をそろえて回し、肘はその面の中でだけ曲げる。
        /// 前腕と手は立ち姿勢のときの関係のまま＝手首がねじれない。下ろした腕を最短の回転で真上へ向けると、ほぼ真逆への回転で
        /// 軸が定まらず、手のひらとグラブが裏返った（2026-12-30 オーナー指摘）。</para>
        /// </summary>
        private static void AimArm(Animator an, bool leftSide, Vector3 fwd, Vector3 right, float w, Vector3 wantU, Vector3 wantL, float clavicle)
        {
            var clav = an.GetBoneTransform(leftSide ? HumanBodyBones.LeftShoulder : HumanBodyBones.RightShoulder);
            var up = an.GetBoneTransform(leftSide ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
            var lo = an.GetBoneTransform(leftSide ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
            var hand = an.GetBoneTransform(leftSide ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
            if (up == null || lo == null || hand == null) return;
            var outward = ArmOutward(an, leftSide, right);
            if (clav != null && clavicle > 0f)
            {
                var c = up.position - clav.position;   // 鎖骨ごと上げる（肩と袖の付け根が折れないように）
                RotateBoneWorld(clav, c, Vector3.Slerp(c.normalized, (outward + Vector3.up * 0.75f).normalized, 0.8f * w * clavicle));
            }
            var u0 = (lo.position - up.position).normalized;
            var l0 = (hand.position - lo.position).normalized;
            var from = ElbowFrame(up, u0, ElbowAxis(u0, l0, outward, fwd));
            var to = ElbowFrame(up, wantU, ElbowAxis(wantU, wantL, outward, fwd));
            up.localRotation = Quaternion.Slerp(Quaternion.identity, to * Quaternion.Inverse(from), w) * up.localRotation;
            var cl = (hand.position - lo.position).normalized;
            RotateBoneWorld(lo, cl, Vector3.Slerp(cl, wantL, w));
            // 手首は前腕の延長へ
            var mid = an.GetBoneTransform(leftSide ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
            if (mid != null)
            {
                var ch = (mid.position - hand.position).normalized;
                RotateBoneWorld(hand, ch, Vector3.Slerp(ch, (hand.position - lo.position).normalized, 0.85f * w));
            }
        }
    }
}
