using KokoSim.Engine.Match.Timeline.Playback;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// タイミングを外され、体が前へ出された振り（オーナー指示 2027-01-01）。前の足を大きく踏み出して体が投手のほうへ流れ、体から遠い所で
    /// バットを出す。当たる所を過ぎると後ろの手が離れ、前の手1本で振り切りながら、後ろの膝が地面に着く。
    ///
    /// <para>収録に無い動きなので、振りの収録に骨の後直しを重ねる。右打者で書き、左打者は同じ式の鏡写し（骨の左＝どちらの打席でも前の側）。
    /// 表示だけで、判定には関わらない。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>前の球よりこれだけ遅い球[km/h]・この速さまでの当たり[km/h]で出す（オーナー決定 2027-01-01: 空振り・ファウル・弱い当たり）。</summary>
        internal const float LgSlowerKmh = 12f, LgWeakKmh = 110f;
        /// <summary>低めとみなす高さ・外とみなす中心からの距離・これより高い球では出さない[m]。</summary>
        internal const float LgLowM = 0.65f, LgOutsideM = 0.10f, LgHighM = 0.95f;

        /// <summary>同じ打席の、1つ前の球の球速[km/h]（打席の頭・出さない球は0）。球を放す前に渡す。</summary>
        public float PreviousPitchKmh { get; set; }

        /// <summary>この球の打球の、engine が計算した本当の初速[km/h]（球を放す前に渡す。0＝不明・打球なし）。画面用の区間から測った速さは実際より遅く出る（issue #3637）。</summary>
        public float BattedExitKmh { get; set; }

        /// <summary>
        /// 前へ出される球か。前の球よりずっと遅い球を、低めか外で振ったとき（遅い球で泳ぐのは engine の緩急と同じ向き・issue #2047）。
        /// 空振り・ファウル・弱い当たりのどれでも出る（ファウルも弱い当たりだけ・<paramref name="hitKmh"/> は engine の本当の初速・0＝不明）＝体が前へ出たのを見ても、当たったかどうかは分からない。
        /// </summary>
        internal static bool LungesAt(DuelPitchOutcome outcome, float kmh, float previousKmh, float plateX, float plateY, bool leftBatter, float hitKmh)
        {
            if (kmh <= 0f || previousKmh <= 0f || previousKmh - kmh < LgSlowerKmh || plateY > LgHighM) return false;
            if (plateY >= LgLowM && (leftBatter ? -plateX : plateX) <= LgOutsideM) return false;
            return outcome == DuelPitchOutcome.SwingMiss || (outcome == DuelPitchOutcome.FoulContact && hitKmh <= LgWeakKmh) || (outcome == DuelPitchOutcome.InPlayContact && hitKmh > 0f && hitKmh <= LgWeakKmh);
        }

        /// <summary>判定に使う打球の初速[km/h]。engine の本当の初速があればそれ、無ければ（撮影・テスト）区間から測った速さ。</summary>
        internal static float GateKmh(float exitKmh, PlaybackBallSegment batted) => exitKmh > 0f ? exitKmh : HitKmh(batted);

        /// <summary>打球の出だしの速さ[km/h]（打球が無ければ0）。</summary>
        internal static float HitKmh(PlaybackBallSegment batted)
        {
            if (batted == null) return 0f; double dt = System.Math.Min(0.05, batted.T1 - batted.T0); if (dt < 1e-3) return 0f;
            var a = batted.At(0.0); var b = batted.At(dt); double x = b.X - a.X, y = b.Y - a.Y, h = b.H - a.H; return (float)(System.Math.Sqrt(x * x + y * y + h * h) / dt * 3.6);
        }

        /// <summary>体の前でとらえる奥行き[m]（本塁から投手側へ）。空振りも同じ所を通す。ふつうの振りは <see cref="ContactAheadM"/>。</summary>
        private const float LgAheadM = 0.50f;
        /// <summary>空振りのとき、バットが球より先に通り過ぎる時間[秒]。</summary>
        private const float LgEarlySec = 0.05f;
        // 球が来ないと気づいて、腕とバットが待つ時間[秒]。速い球のつもりで、そのぶん早く振り始めている。待ちに入る〜抜けるまでの長さと、抜けてから当たるまで
        private const float LgWaitSec = 0.15f, LgWaitSpan = 0.29f, LgWaitEnd = 0.03f;
        // 待つ間に体だけが流れる: 流れ始め（当たる何秒前）・腰が前へ[m]・沈み[m]・引きずるつま先[m]・浮くかかと[度]・上体の突っ込み[度]
        private const float LgDriftSec = 0.24f, LgHipsM = 0.03f, LgSinkM = 0.03f, LgDragPreM = 0.07f, LgHeelDeg = 22f, LgLeanPre = 12f;
        // 当たった後[秒]: 膝が落ち始める・着く・そのあとの沈み込みの終わり
        private const float LgFallAt = 0.10f, LgKneeAt = 0.54f, LgSettleTo = 0.90f;
        private const float LgKneeY = 0.075f, LgThighFwdDeg = 14f, LgSettleM = 0.02f, LgDragM = 0.12f;   // 着いた膝の高さ・後ろの腿の傾き・着いた後の沈み・後ろのつま先を引きずる量
        private const float LgLean = 44f, LgLeanEnd = 52f, LgLeanPlate = 0.35f;          // 上体の倒れ[度]と、ホームベース側へ倒す割合
        private const float LgLetGoAt = 0.03f, LgLetGoBy = 0.10f;                          // 後ろの手が離れ始める・離れ切る
        private const float LgSec = 0.46f, LgReach = 0.97f, LgHandM = 0.085f;              // 振り切るまでの秒数・前の腕の伸び・手首から握りまで[m]
        // 前の手1本の振り（当たってからの秒, 腕の向き, 腕の上下, バットの向き, バットの上下）。向きは本塁側0・投手側90・背中側180。
        // 腕とバットは一直線に近づけず（手がバットの周りを回る）、60度より折らない（手首が折れて見える）
        private static readonly (float T, float ArmYaw, float ArmUp, float BatYaw, float BatUp)[] LgPath =
        {
            (0.033f, 72f, -42f, 57f, 6f), (0.067f, 86f, -36f, 89f, 17f), (0.10f, 98f, -28f, 114f, 23f), (0.133f, 109f, -19f, 134f, 28f), (0.167f, 119f, -10f, 149f, 32f), (0.20f, 128f, -3f, 160f, 35f),
            (0.25f, 138f, 4f, 173f, 40f), (0.32f, 147f, 9f, 186f, 43f), (0.42f, 154f, 9f, 197f, 42f), (0.55f, 158f, 4f, 203f, 36f), (0.75f, 160f, -3f, 206f, 26f), (0.90f, 160f, -5f, 206f, 22f),
        };

        private Vector3 _lgFront, _lgToe, _lgAnkle; private Quaternion _lgFrontR, _lgRearR; private bool _lgSet;   // 当たった瞬間の足（ステージの座標）
        private bool _lgPosed;                                                                                       // 控えた形が、膝をついた形か

        // コースで変える形。外角は、ホームベースのほうへ倒れて腕を遠くへ伸ばし、バットは投手の少し先で止まる。内角は、体を起こしぎみに、
        // ひじをたたんで払い、背中側まで回る。真ん中は上の数字のまま（オーナー指示 2027-01-01「3つに分けて」）。間はなめらかにつなぐ
        private const float LgInFromM = 0.03f, LgInFullM = 0.18f, LgOutFromM = 0.03f, LgOutFullM = 0.20f;   // 中心からの距離[m]
        // 体の向き（オーナー指示 2027-01-01）。内角は引っ張りなので、腰と胸をレフト側（左打者はライト側）へ開き、後ろの足をホームベース側へ流して
        // 脚を開く。前の足も背中側へ開いて踏み出し、つま先を開く。外角は逆に、腰と胸をライト側（左打者はレフト側）へ向けたまま止める。角度は投手の正面から[度]・長さは[m]
        private const float LgOpenDeg = 36f, LgOpenStepM = 0.20f, LgOpenToeLand = 30f, LgOpenToe = 34f, LgOpenRearM = 0.20f, LgShutHips = 36f, LgShutChest = 46f, LgShutRearM = 0.06f;
        private const float LgChestIn = 12f, LgChestOut = -14f;   // 当たるまでの、胸の開き（正）・閉じ（負）[度]
        private float _lgIn, _lgOut;   // 内角・外角の度合い（0..1）
        private float Course(float inside, float middle, float outside) => middle + (inside - middle) * _lgIn + (outside - middle) * _lgOut;

        /// <summary>この球のコースを控える（振りの種類を決めるとき）。</summary>
        private void NoteLungeCourse(float plateX)
        {
            float away = _batter.Mirrored ? -plateX : plateX; _lgIn = Ssr(LgInFromM, LgInFullM, -away); _lgOut = Ssr(LgOutFromM, LgOutFullM, away);
            if (_lgIn > 0f) _stepInM = -LgOpenStepM * _lgIn;   // 踏み込みの逆。足を寄せる時間と、腰の付いていき方は踏み込みと同じ
        }

        /// <summary>内角で、踏み出す前の足のつま先を開く角度[度]（<paramref name="t"/>＝収録の秒）。</summary>
        private float LungeToeOut(float t) => !LungeSwing || _lgIn <= 0f ? 0f : LgOpenToeLand * _lgIn * Ssr(_stepInAt, Mathf.Max(StepInLand, _stepInAt + StepInMinSec), t);

        /// <summary>この球が、前へ出された振りか。</summary>
        internal bool LungeSwing => _swingSide == SwingSide.Lunge;
        private bool LungeOn => LungeSwing && FnOn;

        private float _lgLoadSpeed = 1f;   // 足上げの再生の速さ（球ごとに合わせ直した値）

        /// <summary>バットが通るまでの実時間[秒]（通った後は負）。</summary>
        private float LungeLeft => _ballT < 0f ? -1f : (_batAimsBall ? _ballArrival : _ballFlight - LgEarlySec) - _ballT;
        /// <summary>振りの進みで数えた残り。待つ間はほとんど減らない（前後はふつうの振りと同じ進み方）。</summary>
        private static float LungeWarp(float left) => left - LgWaitSec * Ssr(LgWaitEnd, LgWaitEnd + LgWaitSpan, left);
        /// <summary>体が前へ流れた割合（0=ふつうの振り 1=当たる瞬間から後）。</summary>
        private float LungeDrift => LungeSwing ? 1f - Ssr(0f, LgDriftSec, LungeLeft) : 0f;
        /// <summary>予約する振りの時刻。前へ出される球は、待つぶん早く始める。</summary>
        private float SwingArrival(float at) => LungeSwing ? at - LgWaitSec : at;

        /// <summary>振り出してから当たるまでの進み。途中で腕とバットが待つ。</summary>
        private bool LungeStep(Actor a, out float adv)
        {
            adv = 0f; if (a != _batter || !LungeSwing || a.Clip != _swingMissClip || _swingAnchorClip <= 0f || _ballT < 0f || _swingPathSet && a.Time >= _swingContact - 1e-4f) return false;
            float k = Mathf.Max(0.1f, _cal.SwingSpeed), tail = (_swingAnchorClip - TakeLoadStopSec) / k, left = LungeLeft, v = LungeWarp(left);
            if (a.SpeedSwitchAt > 0f) _lgLoadSpeed = a.Speed; if (left > LgWaitEnd + LgWaitSpan) return false;   // 待ちに入るまでは、いつもの進み方
            float want = v > tail ? TakeLoadStopSec - (v - tail) * _lgLoadSpeed : _swingAnchorClip - k * v;
            if (v <= tail) { a.Speed = k; a.SpeedSwitchAt = -1f; }
            adv = Mathf.Max(1e-4f, want - a.Time); return true;
        }

        /// <summary>絵の上で当たる時刻[クリップ秒]。進み方が一定でないので、実時間のコマで数える。</summary>
        private float LungeContact(float contact) { float left = LungeLeft; return contact - Mathf.Max(0.1f, _cal.SwingSpeed) * (left - Mathf.Round(left * PoseFps) / PoseFps); }

        /// <summary>当たるまでの、上体の突っ込み。</summary>
        private void LungeLeanIn()
        {
            if (!LungeSwing || FnOn || _batter.Clip != _swingMissClip || BatterOnOwnIdle) return;
            LungeTurnChest(Course(LgChestIn, 0f, LgChestOut) * LungeDrift); LungeLean(Course(6f, LgLeanPre, 17f) * LungeDrift, 0f);
        }

        /// <summary>背中側（開く向き）を正とした回転の符号。</summary>
        private float LungeSide => _batter.Mirrored ? 1f : -1f;

        /// <summary>腰の上だけを回す（正＝開く）。顔の向きは変えない。</summary>
        private void LungeTurnChest(float deg)
        {
            if (Mathf.Abs(deg) < 1e-3f) return; var an = _batter.Animator; var spine = an.GetBoneTransform(HumanBodyBones.Spine); var chest = an.GetBoneTransform(HumanBodyBones.Chest); var head = an.GetBoneTransform(HumanBodyBones.Head); var face = head.rotation;
            var q = Quaternion.AngleAxis(deg * 0.5f * LungeSide, Vector3.up); spine.rotation = q * spine.rotation; chest.rotation = q * chest.rotation; head.rotation = face;
        }

        /// <summary>体の正面が、投手から本塁側へ何度向いているか（背中側へ開いていれば負）。</summary>
        private float LungeFacing(HumanBodyBones left, HumanBodyBones right) => -LungeSide * Mathf.DeltaAngle(0f, FacingOf(_batter, left, right));

        private void LungeLean(float deg, float headDeg)
        {
            var an = _batter.Animator; var root = _root.transform; var outward = root.right * (_batter.Mirrored ? 1f : -1f);
            var axis = Vector3.Cross(Vector3.up, (root.forward - outward * Course(-0.45f, LgLeanPlate, 0.95f)).normalized);
            void Tilt(HumanBodyBones bone, float d) { var b = an.GetBoneTransform(bone); if (b != null && d != 0f) b.rotation = Quaternion.AngleAxis(d, axis) * b.rotation; }
            var head = an.GetBoneTransform(HumanBodyBones.Head); var face = head.rotation;
            Tilt(HumanBodyBones.Spine, deg * 0.55f); Tilt(HumanBodyBones.Chest, deg * 0.45f);
            head.rotation = Quaternion.AngleAxis(headDeg, axis) * face;   // 顔は球を見たまま
        }

        /// <summary>体の前でとらえる奥行き[m]。内角ほど前、外角ほど引きつける。</summary>
        private float LungeAhead => Course(LgAheadM + 0.06f, LgAheadM, LgAheadM - 0.06f);

        /// <summary>当たる瞬間の握りの実測値の、ふつうの当てる振りからのずれ[m]（ステージの座標・右打者）。流れる量や突っ込みを変えたら測り直す。</summary>
        private static readonly Vector3 LgGripAtHit = new(-0.01f, -0.12f, 0.16f), LgGripIn = new(-0.04f, -0.08f, 0.22f), LgGripOut = new(0.01f, -0.15f, 0.08f);
        private Vector3 LungeGripShift()
        {
            if (!LungeSwing) return Vector3.zero; var g = LgGripAtHit + (LgGripIn - LgGripAtHit) * _lgIn + (LgGripOut - LgGripAtHit) * _lgOut; return new Vector3(_batter.Mirrored ? -g.x : g.x, g.y, g.z);
        }

        /// <summary>空振りでバットを通す所。早く振り出しているので、体の前で球の下を通す。</summary>
        private Vector3 LungeMissPoint(Vector3 p) => LungeSwing ? new Vector3(p.x, p.y, LungeAhead) : p;

        /// <summary>当たった後の足腰: 前の足は踏んだまま、後ろの足はつま先を残して、膝から地面へ落ちる。</summary>
        private void LungeBody()
        {
            float t = _finT; var an = _batter.Animator; Transform B(HumanBodyBones b) => an.GetBoneTransform(b); var root = _root.transform; var up = Vector3.up;
            var hips = B(HumanBodyBones.Hips); var front = B(HumanBodyBones.LeftFoot); var rear = B(HumanBodyBones.RightFoot); var toe = B(HumanBodyBones.RightToes);
            var fThigh = B(HumanBodyBones.LeftUpperLeg); var fShin = B(HumanBodyBones.LeftLowerLeg); var rThigh = B(HumanBodyBones.RightUpperLeg); var rShin = B(HumanBodyBones.RightLowerLeg);
            if (!_lgSet)
            {
                _lgFront = root.InverseTransformPoint(front.position); _lgFrontR = Quaternion.Inverse(root.rotation) * front.rotation;
                _lgToe = root.InverseTransformPoint(toe.position); _lgAnkle = root.InverseTransformPoint(rear.position); _lgRearR = Quaternion.Inverse(root.rotation) * rear.rotation; _lgSet = true;
            }
            float fall = Mathf.Pow(Mathf.Clamp01((t - LgFallAt) / (LgKneeAt - LgFallAt)), 1.7f), settle = Ssr(LgKneeAt, LgSettleTo, t);   // 支えが抜けて落ちる＝だんだん速く
            // 体の向き: 内角は開いていき、外角は決めた向きより先へは開かせない
            float open = LgOpenDeg * _lgIn * Ssr(0f, 0.36f, t), face = Ssr(0.02f, 0.36f, t); hips.rotation = Quaternion.AngleAxis(open * LungeSide, up) * hips.rotation;
            float shut = Mathf.Max(0f, LgShutHips - LungeFacing(HumanBodyBones.LeftUpperLeg, HumanBodyBones.RightUpperLeg)) * _lgOut; hips.rotation = Quaternion.AngleAxis(-shut * LungeSide, up) * hips.rotation;
            LungeTurnChest(Course(LgChestIn, 0f, LgChestOut)); LungeTurnChest(-Mathf.Max(0f, LgShutChest - LungeFacing(HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm)) * _lgOut);
            var turned = Quaternion.AngleAxis(Course(LgOpenDeg, 0f, -LgShutHips) * face * LungeSide, up);   // 膝の向き
            float thigh = Vector3.Distance(rThigh.position, rShin.position), shin = Vector3.Distance(rShin.position, rear.position), footLen = Vector3.Distance(_lgAnkle, _lgToe);
            Vector3 fwd = turned * root.forward, toe0 = root.TransformPoint(_lgToe), ankle0 = root.TransformPoint(_lgAnkle); float drag = Ssr(LgFallAt, LgKneeAt + 0.04f, t);
            var toeW = toe0 + root.forward * (Course(LgDragM + 0.08f, LgDragM, LgDragM + 0.05f) * drag) - root.right * (LungeSide * Course(LgOpenRearM, 0f, -LgShutRearM) * drag);

            // 後ろの足: 体に引かれてつま先が地面を擦り、かかとが上がり切る
            var stand = (ankle0 - toe0).normalized; var tucked = (up * 0.95f - fwd * 0.30f).normalized; var sole = Vector3.Slerp(stand, tucked, fall);
            var ankle = toeW + sole * footLen; var rearRot = Quaternion.Slerp(Quaternion.identity, turned, 0.7f) * Quaternion.FromToRotation(stand, sole) * (root.rotation * _lgRearR);
            // 膝が着く場所から、腰の置き場所を決める
            float ground = root.position.y, h = ankle.y - (ground + LgKneeY); var kneel = new Vector3(ankle.x, ground + LgKneeY, ankle.z) + fwd * Mathf.Sqrt(Mathf.Max(0.01f, shin * shin - h * h));
            var th = LgThighFwdDeg * Mathf.Deg2Rad; var seat = kneel + (up * Mathf.Cos(th) + fwd * Mathf.Sin(th)) * (thigh * 0.995f) - up * (LgSettleM * settle);
            hips.position += Vector3.Lerp(rThigh.position, seat, fall) - rThigh.position;
            var toFront = root.TransformPoint(_lgFront);
            float leg = Vector3.Distance(fThigh.position, fShin.position) + Vector3.Distance(fShin.position, front.position);
            for (int i = 0; i < 4; i++) { float over = Vector3.Distance(fThigh.position, toFront) - leg * WpLegReach; if (over > 0f) hips.position -= up * over; }

            float lean = Mathf.Lerp(Mathf.Lerp(Course(6f, LgLeanPre, 17f), Course(24f, LgLean, 50f), Ssr(0.02f, LgKneeAt, t)), Course(30f, LgLeanEnd, 58f), settle);
            LungeLean(lean, 16f * settle);

            var outward = root.right * (_batter.Mirrored ? 1f : -1f);
            var knee = Quaternion.AngleAxis(22f * _lgIn * face * LungeSide, up) * fwd;   // 前の膝は、つま先の向きへ
            DuelIk.TwoBoneIk(fThigh, fShin, front, toFront, 0f, (knee + up * 0.6f - outward * (0.10f * (1f - _lgIn))).normalized); front.rotation = Quaternion.AngleAxis(LgOpenToe * _lgIn * Ssr(0.05f, 0.40f, t) * LungeSide, up) * (root.rotation * _lgFrontR);
            DuelIk.TwoBoneIk(rThigh, rShin, rear, ankle, 0f, (fwd - up * 0.15f).normalized); rear.rotation = rearRot;
        }

        private (Vector3 Arm, Vector3 Bat) LungePath()
        {
            int n = LgPath.Length, i = 0; while (i < n - 2 && _finT > LgPath[i + 1].T) i++;
            var (a, b) = (LgPath[i], LgPath[i + 1]); float u = Mathf.InverseLerp(a.T, b.T, _finT), side = _batter.Mirrored ? -1f : 1f;
            Vector3 Dir(float yaw, float up) { yaw *= Mathf.Deg2Rad; up *= Mathf.Deg2Rad; return _root.transform.TransformDirection(new Vector3(Mathf.Cos(yaw) * Mathf.Cos(up) * side, Mathf.Sin(up), Mathf.Sin(yaw) * Mathf.Cos(up))); }
            float w = Ssr(0.02f, 0.22f, _finT), ay = Course(8f, 0f, -38f) * w, au = Course(6f, 0f, -8f) * w, by = Course(26f, 0f, -48f) * w, bu = Course(0f, 0f, -6f) * w;   // コースぶん
            return (Vector3.Slerp(Dir(a.ArmYaw + ay, a.ArmUp + au), Dir(b.ArmYaw + ay, b.ArmUp + au), u), Vector3.Slerp(Dir(a.BatYaw + by, a.BatUp + bu), Dir(b.BatYaw + by, b.BatUp + bu), u));
        }

        /// <summary>前の手1本で振り切る間の、握りの場所。前の肩から腕を伸ばしたまま、投手側から背中側へ回し、膝が着いた後に少し下がる。</summary>
        private Vector3 LungeGrip(Vector3 grip)
        {
            var an = _batter.Animator; Vector3 P(HumanBodyBones b) => an.GetBoneTransform(b).position; var s = P(HumanBodyBones.LeftUpperArm);
            float arm = Vector3.Distance(s, P(HumanBodyBones.LeftLowerArm)) + Vector3.Distance(P(HumanBodyBones.LeftLowerArm), P(HumanBodyBones.LeftHand));
            return Vector3.Lerp(grip, s + LungePath().Arm * (arm * Course(0.78f, LgReach, 0.985f) + LgHandM), Ssr(0f, 0.13f, _finT));
        }

        /// <summary>前のひじを張る向き。内角ほど、背中側へ張ってたたむ（下へ落とすと前腕とバットが一直線になり、手首が折れる）。</summary>
        private Vector3? LungeElbow(bool lead, Vector3 now)
        {
            if (!lead) return null; float w = Mathf.Max(_lgIn * Ssr(0f, 0.08f, _finT), 0.6f * Ssr(-0.02f, 0.03f, _finT) * (1f - Ssr(0.10f, 0.22f, _finT))); if (w <= 0f) return null;   // 当たった直後は、どのコースでも少し張る
            var root = _root.transform; var outward = root.right * (_batter.Mirrored ? 1f : -1f);
            return Vector3.Slerp(now, Vector3.Slerp((outward * 0.85f + root.up * 0.45f - root.forward * 0.1f).normalized, (outward * 0.25f - root.up * 0.95f).normalized, _lgIn * Ssr(0.04f, 0.16f, _finT)), w);   // 内角は、振り切るにつれてひじを下げる（上げたままだと、手がねじれる）
        }

        /// <summary>同じ間の、バットの向き。</summary>
        private Vector3 LungeAxis(Vector3 axis) => Vector3.Slerp(axis, LungePath().Bat, Ssr(0f, 0.055f, _finT)).normalized;

        /// <summary>後ろの手がバットに掛かっている割合（1=握っている 0=離れている）。</summary>
        private float LungeRearOnBat => LungeOn ? 1f - Ssr(LgLetGoAt, LgLetGoBy, _finT) : LungeRising ? RiseRearOnBat : 1f;
        /// <summary>振り切った形で止まる時間[秒]。</summary>
        private float SwingHold => LungeSwing ? RiseHoldSeconds : SwingFinishHoldSeconds;

        /// <summary>離れた後ろの手: 体の前で下へ流れ、膝が着くころに体を支えるように低く出す。</summary>
        private void LungeFreeArm()
        {
            float t = _finT; var an = _batter.Animator; var root = _root.transform; var turned = Quaternion.AngleAxis(Course(LgOpenDeg, 0f, -LgShutHips) * Ssr(0.02f, 0.36f, t) * LungeSide, Vector3.up); var outward = turned * root.right * LungeSide;
            var ua = an.GetBoneTransform(HumanBodyBones.RightUpperArm); var la = an.GetBoneTransform(HumanBodyBones.RightLowerArm); var hd = an.GetBoneTransform(HumanBodyBones.RightHand);
            Vector3 fwd = turned * root.forward, up = Vector3.up, plate = -outward; float low = Ssr(0.14f, LgKneeAt, t), rest = Ssr(LgKneeAt, LgSettleTo, t);
            float side = Course(-0.08f, 0f, 0.06f); var open = fwd * 0.40f + plate * (0.16f + side) - up * 0.18f; var down = fwd * 0.22f + plate * (0.27f + side) - up * 0.37f; var hang = fwd * 0.15f + plate * (0.25f + side) - up * 0.42f;
            var to = ua.position + Vector3.Lerp(Vector3.Lerp(open, down, low), hang, rest);
            DuelIk.TwoBoneIk(ua, la, hd, to, 0f, (plate * 0.8f - up * 0.5f - fwd * 0.35f).normalized);
            var mid = an.GetBoneTransform(HumanBodyBones.RightMiddleProximal); hd.rotation = Quaternion.FromToRotation(mid.position - hd.position, hd.position - la.position) * hd.rotation;
            HbHand(an, false, HandShapes.Rest, 1f - LungeRearOnBat);
        }
    }
}
