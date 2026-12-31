using KokoSim.Engine.Analytics;
using KokoSim.Engine.Analytics.Splits;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Players;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 打者の振り終わりを、内角の引っ張りと流し打ちで変える（issue #3473・design-18 §4.5-㊳）。
    ///
    /// <para>構え・踏み出し・当たる瞬間までは、空振りも含めてどの球も同じ動き。足を見て空振りか当たりかが先に読めないように、当たった後だけ
    /// 変える。真ん中・外角の引っ張りと中央の打球は、通常の振り終わりのまま（いずれもオーナー決定 2026-12-29）。</para>
    ///
    /// <para>角度は右打者で書く。体とバットは左右で鏡写しだが、足と流し打ちは左右で別に持つ: 一塁は、右打者には正面側、左打者には
    /// 背中側にあり、鏡写しにすると走り出す向きが合わない。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        internal enum SwingSide { Center, Pull, Oppo, Lunge }

        /// <summary>中央とみなす幅[度]。選手分析の Pull%／Oppo% と同じ区切り。</summary>
        internal static readonly float SwingCenterHalfDeg = (float)new AnalyticsCoefficients().CenterHalfWidthDeg;
        private static readonly StrikeZone FnZone = new();

        // 引っ張り: 腕を肩の高さで背中側へ長く伸ばしたまま振り切る。Wrap＝バットが回る角度・Yaw/Elev＝振り終わりの向き・Sec＝かける秒数
        private const float FnPullWrap = 208f, FnPullYaw = 268f, FnPullElev = 4f, FnPullSec = 0.37f;
        private const float FnPullChest = -18f, FnPullHand0 = -48f, FnPullHand1 = -98f, FnPullReach = 1.14f;
        private const float FnPullDrift = 9f, FnPullKnee = 0.6f;   // 振り切った後の腕の流れ[度]・後ろの膝が内側へ入る強さ
        // 右打者の流し: 腕を三塁側へ伸ばして振り抜き、バットを立てて止める。左足は突っ張ったまま、右足が後ろを通って流れる
        private const float FnOppoWrap = 130f, FnOppoYaw = 172f, FnOppoElev = 28f, FnOppoElevEnd = 80f, FnOppoUpAt = 0.21f, FnOppoUpEnd = 0.35f, FnOppoSec = 0.24f;
        private const float FnOppoChest = -20f, FnOppoHand0 = -30f, FnOppoHand1 = -76f, FnOppoHandUp = 0.11f, FnOppoHandDown = 0.02f, FnOppoFace = 1.1f, FnOppoReach = 1.10f;
        private const float FnLowFromM = 0.78f, FnLowFullM = 0.52f;   // 低い球とみなし始める高さ・完全に低めの高さ[m]
        private const float FnSettleSec = 0.75f;       // 振り切った後も、ここまでは動かし続ける
        private const float FnUnplantSec = 0.25f;      // 当たった後、軸足を留める補正（㊱）を抜き切るまで。振り終わりの足は下の表で置く

        /// <summary>当たった後の足と腰の動き。外＝打者の背中側（右打者は三塁側・左打者は一塁側）。長さは[m]、角度は[度]（開くほうが正）。</summary>
        internal struct FootPlan
        {
            public float FrontOut, FrontBack, FrontToe;                  // 前の足: 外へ・捕手のほうへ・つま先の開き
            public float RearOut, RearFwd, RearLift, RearToe;            // 後ろの足: 外へ・投手のほうへ・浮かせたままの高さ・つま先
            public float HipOut, HipFwd, HipDrop, HipRise, HipTurn, Lean;   // 腰: 外へ・投手のほうへ・沈み・伸び上がり・回り／上体を外へ倒す
            public float At, End, RearAt, RearEnd;                       // 前の足・後ろの足の動く時間[秒]

            public static FootPlan Lerp(in FootPlan a, in FootPlan b, float k)
            {
                float L(float x, float y) => Mathf.Lerp(x, y, k);
                return new FootPlan
                {
                    FrontOut = L(a.FrontOut, b.FrontOut), FrontBack = L(a.FrontBack, b.FrontBack), FrontToe = L(a.FrontToe, b.FrontToe),
                    RearOut = L(a.RearOut, b.RearOut), RearFwd = L(a.RearFwd, b.RearFwd), RearLift = L(a.RearLift, b.RearLift), RearToe = L(a.RearToe, b.RearToe),
                    HipOut = L(a.HipOut, b.HipOut), HipFwd = L(a.HipFwd, b.HipFwd), HipDrop = L(a.HipDrop, b.HipDrop), HipRise = L(a.HipRise, b.HipRise), HipTurn = L(a.HipTurn, b.HipTurn), Lean = L(a.Lean, b.Lean),
                    At = L(a.At, b.At), End = L(a.End, b.End), RearAt = L(a.RearAt, b.RearAt), RearEnd = L(a.RearEnd, b.RearEnd),
                };
            }
        }

        // 引っ張りは前の足を開いて踏んばる（低めほど少し広く）。右打者は体が残り、左打者は一塁側へ体が流れてそのまま走り出せる
        private static readonly FootPlan FeetPullR = new() { FrontOut = 0.27f, FrontBack = 0.32f, FrontToe = 50f, RearOut = -0.21f, HipOut = 0.02f, HipFwd = -0.13f, HipDrop = 0.02f, HipRise = 0.03f, At = 0.09f, End = 0.36f, RearAt = 0.05f, RearEnd = 0.32f };
        private static readonly FootPlan FeetPullLowR = new() { FrontOut = 0.35f, FrontBack = 0.34f, FrontToe = 50f, RearOut = -0.235f, HipOut = 0.025f, HipFwd = -0.13f, HipDrop = 0.055f, HipRise = 0.03f, At = 0.09f, End = 0.36f, RearAt = 0.05f, RearEnd = 0.32f };
        private static readonly FootPlan FeetPullL = new() { FrontOut = 0.32f, FrontBack = -0.05f, FrontToe = 62f, RearOut = 0.03f, RearFwd = 0.07f, RearLift = 0.02f, RearToe = 30f, HipOut = 0.15f, HipFwd = 0.04f, HipDrop = 0.04f, HipRise = 0.03f, HipTurn = 8f, Lean = 4f, At = 0.09f, End = 0.36f, RearAt = 0.10f, RearEnd = 0.37f };
        private static readonly FootPlan FeetPullLowL = new() { FrontOut = 0.40f, FrontBack = -0.05f, FrontToe = 62f, RearOut = 0.02f, RearFwd = 0.05f, RearLift = 0.02f, RearToe = 30f, HipOut = 0.17f, HipFwd = 0.03f, HipDrop = 0.075f, HipRise = 0.03f, HipTurn = 8f, Lean = 4f, At = 0.09f, End = 0.36f, RearAt = 0.10f, RearEnd = 0.37f };
        private static readonly FootPlan FeetOppoR = new() { RearOut = 0.25f, RearFwd = -0.02f, RearLift = 0.03f, HipOut = 0.06f, HipFwd = 0.05f, HipRise = 0.035f, HipTurn = -4f, Lean = -4f, At = 0.05f, End = 0.27f, RearAt = 0.05f, RearEnd = 0.27f };
        private static readonly FootPlan FeetOppoL = new() { FrontToe = 12f, RearOut = -0.12f, RearFwd = 0.03f, RearLift = 0.03f, RearToe = 8f, HipFwd = 0.03f, HipRise = 0.02f, Lean = -7f, At = 0.05f, End = 0.34f, RearAt = 0.05f, RearEnd = 0.32f };

        // 左打者の流し: 顔は残す・体の壁を作る・手首を返しすぎない（オーナーのコツ 2026-12-29）。
        // バットの向きは（当たってからの秒, 回った角度, 上下の角度）。回った角度は本塁側0・投手側90・一塁側180。投手の少し先で止める
        private static readonly Vector3[] StayPath = { new(0.03f, 50f, -2f), new(0.067f, 75.5f, 3f), new(0.1f, 93f, 14f), new(0.133f, 103f, 23f), new(0.167f, 111f, 33f), new(0.2f, 118f, 41f), new(0.25f, 126.5f, 49f), new(0.32f, 136.5f, 53f), new(0.42f, 146f, 59f), new(0.55f, 152f, 61f), new(0.75f, 154f, 59f) };
        // 手の置き場所: 腰から見て（秒, 外へ, 上へ, 投手のほうへ）[m]。左中間のほうへ押し出してから、胸の前で止まる
        private static readonly Vector4[] StayHands = { new(0.05f, -0.23f, 0.17f, 0.25f), new(0.10f, -0.22f, 0.19f, 0.25f), new(0.15f, -0.18f, 0.23f, 0.25f), new(0.20f, -0.12f, 0.27f, 0.25f), new(0.28f, -0.01f, 0.32f, 0.25f), new(0.38f, 0.08f, 0.35f, 0.24f), new(0.50f, 0.12f, 0.36f, 0.23f), new(0.75f, 0.13f, 0.35f, 0.22f) };
        private const float FnStaySec = 0.38f, FnStayHip = -14f, FnStayChest = -30f, FnStayBy = 0.28f;   // 振り切るまでの秒数・腰と肩を閉じておく角度・閉じ切るまでの秒数
        private const float FnStayLookAt = 0.22f, FnStayLookEnd = 0.52f, FnStayLook = 0.65f;             // 顔を打球のほうへ上げ始める・上げ終わる秒数と、上げる割合
        private const float FnTuckIn = 0.6f, FnTuckBack = 0.2f, FnLeadOut = 0.6f, FnLeadBack = 0.1f;     // 後ろのひじはおへその前へ、前のひじは外へ

        private SwingSide _swingSide;
        private float _finT = -1f;                     // 当たってからの秒（ポーズの時計）。当たる前・通常の振りは負
        private float _finBallYaw;                     // 打球の方向[度]（0=センター・+=一塁側）
        private float _finLow;                         // 低い球を捌いた度合い（0=真ん中より上 1=ゾーンの低め）
        private Quaternion _finHead; private bool _finHeadSet;          // 当たった瞬間の顔の向き
        private Quaternion[] _finPose; private Vector3 _finHips, _finBatP; private Quaternion _finHipsR, _finBatR; private bool _finPoseSet;   // 最後に描いた形（構えへ戻る間に消していく）

        /// <summary>振って、当たる瞬間を過ぎている（空振りも。見逃しは含まない）。</summary>
        private bool SwungThrough => _batter != null && _batter.Clip == _swingHitClip && _swingPathSet && _swingAnchorClip > 0f && _batter.Time >= _swingContact - 1e-4f;
        private bool FnActive => _swingSide != SwingSide.Center && SwungThrough;
        private bool FnOn => _finT >= 0f && FnActive;
        private bool StayOn => _swingSide == SwingSide.Oppo && _batter.Mirrored && FnOn;   // 左打者の流し

        private FootPlan Feet => _swingSide == SwingSide.Oppo ? (_batter.Mirrored ? FeetOppoL : FeetOppoR)
            : _batter.Mirrored ? FootPlan.Lerp(FeetPullL, FeetPullLowL, _finLow) : FootPlan.Lerp(FeetPullR, FeetPullLowR, _finLow);

        private float FnWrap => _swingSide == SwingSide.Pull ? FnPullWrap : _swingSide == SwingSide.Oppo ? FnOppoWrap : SwingWrapDeg;
        private float FnYaw => _swingSide == SwingSide.Pull ? FnPullYaw + (_finT > 0f ? FnDrift(_finT) : 0f) : _swingSide == SwingSide.Oppo ? FnOppoYaw : SwingFinishYawDeg;
        private float FnElev => _swingSide == SwingSide.Pull ? FnPullElev : _swingSide == SwingSide.Oppo ? Mathf.Lerp(FnOppoElev, FnOppoElevEnd, Ssr(FnOppoUpAt, FnOppoUpEnd, _finT)) : SwingFinishElevDeg;
        private float FnSec => LungeSwing ? LgSec : _swingSide == SwingSide.Pull ? FnPullSec : _batter.Mirrored ? FnStaySec : FnOppoSec;
        private static float FnDrift(float t) => FnPullDrift * Ssr(0.26f, FnSettleSec, t);   // 振り切った後も、腕とバットはすぐには止まらない

        /// <summary>この球の振り終わりを決める（リリースで1回）。打球もコースも無い球＝空振りなどは通常の形。</summary>
        private void ChooseSwingFinish(PlaybackBallSegment batted, DuelPitchFlight? pitch, DuelPitchOutcome outcome, bool bunt)
        {
            _swingSide = SwingSide.Center; _finT = -1f; _finHeadSet = false; _lgSet = false; if (!BuntReturning) { _finPoseSet = false; _easeTo = null; }   // セーフティは、リリースをまたいで構えに入る
#if UNITY_EDITOR
            if (DuelTuning.SwingSideForCapture == (int)SwingSide.Lunge && pitch != null && _batter != null && !bunt) { _swingSide = SwingSide.Lunge; return; }
#endif
            if (!bunt && _batter != null && pitch is { } p && LungesAt(outcome, p.VelocityKmh, PreviousPitchKmh, p.PlateX, p.PlateY, _batter.Mirrored, HitKmh(batted))) { _swingSide = SwingSide.Lunge; return; }
            if (batted == null || pitch == null || _batter == null) return;
            var a = batted.At(0.0); var b = batted.At(System.Math.Min(0.5, batted.T1 - batted.T0));
            float dx = (float)(b.X - a.X), dy = (float)(b.Y - a.Y); if (dx * dx + dy * dy < 0.01f) return;
            _finBallYaw = Mathf.Atan2(dx, dy) * Mathf.Rad2Deg;
            _swingSide = SwingSideOf(_finBallYaw, pitch.Value.PlateX, _batter.Mirrored);
#if UNITY_EDITOR
            if (DuelTuning.SwingSideForCapture > 0) _swingSide = (SwingSide)DuelTuning.SwingSideForCapture;
#endif
        }

        /// <summary>
        /// 打球の方向と球のコースから、振り終わりの形を選ぶ。引っ張りの形は内角だけ（コースの区切りは選手分析の「内角」と同じ）。
        /// 真横より後ろへのファウルは通常の形。
        /// </summary>
        internal static SwingSide SwingSideOf(float ballYaw, float plateX, bool leftBatter)
        {
            float pull = leftBatter ? ballYaw : -ballYaw;   // 右打者の引っ張りは三塁側（−）
            if (Mathf.Abs(ballYaw) > 90f || Mathf.Abs(pull) <= SwingCenterHalfDeg) return SwingSide.Center;
            if (pull < 0f) return SwingSide.Oppo;
            var side = AnalyticsSplits.SideOf(FnZone, plateX, FnZone.CenterY, leftBatter ? Handedness.Left : Handedness.Right);
            return side == ZoneSide.Inside ? SwingSide.Pull : SwingSide.Center;
        }

        /// <summary>
        /// 当たった後の時計を進める（ポーズのコマが進んだとき・姿勢の後直しの前）。振り切って止まった後も、少しの間は姿勢を作り直して
        /// 足の開きなどを見せる。
        /// </summary>
        private void SwingFinishClock()
        {
            if (!FnActive) { _finT = -1f; return; }
            if (_finT < 0f)
            {
                _finT = Mathf.Max(0f, (_batter.Time - _swingContact) / Mathf.Max(0.1f, _batter.Speed));
                _finLow = Smooth(Mathf.InverseLerp(FnLowFromM, FnLowFullM, BallPointAt(_ballArrival).y));
                return;
            }
            _finT += Mathf.Max(1, _lastQuantumSteps) / (float)PoseFps;
            if (_batter.PoseAdvanced || _batter.HoldRemaining <= 0f || _finT > (LungeSwing ? LgSettleTo : FnSettleSec)) return;
            EvaluateGraph(_batter, 0f); _batter.PoseAdvanced = true;
        }

        /// <summary>当たった瞬間の速さのまま入り、<see cref="FnSec"/> 秒かけて緩みながら振り切る。</summary>
        private bool SwingFinishStep(Actor a, float step, out float adv)
        {
            adv = 0f; if (a != _batter || !FnActive || a.HoldSeconds <= 0f) return false;
            float total = SwingEndSec - _swingContact, from = Mathf.Max(0f, _finT), p = Mathf.Max(1f, a.Speed * FnSec / Mathf.Max(0.01f, total));
            float want = _swingContact + total * (1f - Mathf.Pow(1f - Mathf.Clamp01((from + step) / FnSec), p));
            adv = Mathf.Max(want - a.Time, 1e-4f); return true;
        }

        /// <summary>腰・胸・顔・脚を、振り終わりの形へ寄せる（収録の姿勢を書き直したコマだけ・バットを組む前）。</summary>
        private void SwingFinishBody()
        {
            if (!FnOn) return;
            if (LungeSwing) { LungeBody(); return; }
            float t = _finT; var an = _batter.Animator; Transform B(HumanBodyBones b) => an.GetBoneTransform(b);
            Transform Thigh(int k) => B(k == 0 ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg);
            Transform Shin(int k) => B(k == 0 ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg);
            var root = _root.transform; var up = root.up; float turn = _batter.Mirrored ? 1f : -1f;   // バットの回る向き
            var outward = root.right * turn;   // 打者の背中側（右打者は三塁側・左打者は一塁側）
            var hips = B(HumanBodyBones.Hips); var spine = B(HumanBodyBones.Spine); var chest = B(HumanBodyBones.Chest); var head = B(HumanBodyBones.Head);
            Quaternion Yaw(float deg) => Quaternion.AngleAxis(deg * turn, up);
            bool pull = _swingSide == SwingSide.Pull, stay = StayOn; float w = Ssr(0.04f, FnSec, t), wall = Ssr(0f, FnStayBy, t);
            float face = PwYawOf(root.InverseTransformDirection(head.TransformDirection(_batter.HeadFwdLocal))); var headRot = head.rotation;

            var f = Feet; float open = Ssr(pull ? 0.05f : f.At, pull ? 0.28f : f.End, t), step = Ssr(f.At, f.End, t), rear = Ssr(f.RearAt, f.RearEnd, t);
            var ankle = new Vector3[2]; var rot = new Quaternion[2]; var bend = new Vector3[2];
            for (int k = 0; k < 2; k++)
            {
                ankle[k] = FootOf(_batter, k).position; rot[k] = FootOf(_batter, k).rotation;
                bend[k] = Vector3.ProjectOnPlane(Shin(k).position - Thigh(k).position, ankle[k] - Thigh(k).position).normalized;   // 膝は、収録で曲がっていたほうへ
            }
            // 当たるまで軸足を留めていた補正を抜く（振り終わりの足は、収録の位置から測った表で置く）
            float free = BatterLegsOff ? 0f : Ssr(0f, FnUnplantSec, t);
            hips.position -= (_legShift.Hips - _stepShift.Hips) * free; ankle[0] -= (_legShift.Lead - _stepShift.Lead) * free; ankle[1] -= _legShift.Rear * free; rot[1] = Quaternion.Slerp(rot[1], _legShift.RearRot, free);

            // 突っ張った前の足の上へ伸び上がりながら、腕と一緒に腰を運ぶ（腕が止まってから足だけ動くと、別の動作に見える）
            hips.rotation = Yaw(stay ? FnStayHip * wall : f.HipTurn * w) * hips.rotation;
            hips.position += up * (f.HipRise * Ssr(0f, 0.18f, t) - f.HipDrop * Ssr(f.At + 0.11f, f.End + 0.02f, t))
                + outward * (f.HipOut * Ssr(f.At - 0.05f, f.End - 0.08f, t)) + root.forward * (f.HipFwd * step);
            var lean = Quaternion.AngleAxis(f.Lean * w * 0.5f, Vector3.Cross(up, outward)); spine.rotation = lean * spine.rotation; chest.rotation = lean * chest.rotation;
            float twist = stay ? FnStayChest * wall : (pull ? FnPullChest : FnOppoChest) * w; spine.rotation = Yaw(twist * 0.5f) * spine.rotation; chest.rotation = Yaw(twist * 0.5f) * chest.rotation;

            // 引っ張りの顔は投手のほうを向いたまま（胸だけが回り、あごが肩に乗る）。流しは打球のほうへ向く
            float chestYaw = FacingOf(_batter, HumanBodyBones.LeftUpperArm, HumanBodyBones.RightUpperArm);
            float want = chestYaw + Mathf.Clamp(Mathf.DeltaAngle(chestYaw, pull ? 0f : _finBallYaw * FnOppoFace * Ssr(0.02f, 0.20f, t)), -72f, 72f);
            head.rotation = Quaternion.AngleAxis(Mathf.DeltaAngle(face, want) * Ssr(0f, 0.14f, t), up) * headRot;
            if (stay)
            {   // 左打者の流しの顔は、当たった所を見たまま残す。振り切るころに、ゆっくり打球のほうへ上げる
                if (!_finHeadSet) { _finHead = headRot; _finHeadSet = true; }
                head.rotation = Quaternion.Slerp(_finHead, head.rotation, FnStayLook * Ssr(FnStayLookAt, FnStayLookEnd, t));
            }

            // 後ろの膝は、前の膝のほうへ入れる
            bend[1] = Vector3.Slerp(bend[1], (root.forward * 0.85f + outward * 0.4f).normalized, FnPullKnee * (pull ? Ssr(0f, 0.2f, t) : rear));
            float Arc(float a, float b) => 0.018f * Mathf.Sin(Mathf.InverseLerp(a, b, t) * Mathf.PI);
            rot[0] = Yaw(f.FrontToe * open) * rot[0]; rot[1] = Yaw(f.RearToe * rear) * rot[1];
            if (f.FrontOut != 0f || f.FrontBack != 0f) ankle[0] += outward * (f.FrontOut * step) - root.forward * (f.FrontBack * Ssr(f.At + 0.03f, f.End + 0.01f, t)) + up * Arc(f.At, f.End);
            ankle[1] += outward * (f.RearOut * rear) + root.forward * (f.RearFwd * rear) + up * (f.RearLift * rear + Arc(f.RearAt, f.RearEnd));
            // どちらの脚も届く高さまで腰を下げてから解く（1本ずつ下げると、先に置いた足が地面へ埋まる）
            for (int i = 0; i < 4; i++) for (int k = 0; k < 2; k++)
            {
                float leg = Vector3.Distance(Thigh(k).position, Shin(k).position) + Vector3.Distance(Shin(k).position, FootOf(_batter, k).position);
                float over = Vector3.Distance(Thigh(k).position, ankle[k]) - leg * WpLegReach; if (over > 0f) hips.position -= up * over;
            }
            for (int k = 0; k < 2; k++)
            {
                var foot = FootOf(_batter, k);
                DuelIk.TwoBoneIk(Thigh(k), Shin(k), foot, ankle[k], 0f, k == 0 ? Yaw(f.FrontToe * 0.6f * open) * bend[k] : bend[k]); foot.rotation = rot[k];
            }
        }

        /// <summary>当たった後のバットの向き。左打者の流しだけ、先が一塁側まで返らない道へ乗り換える。</summary>
        private Vector3 SwingFinishAxis(Vector3 axis)
        {
            if (LungeOn) return LungeAxis(axis);
            if (!StayOn) return axis;
            int n = StayPath.Length, i = 0; while (i < n - 2 && _finT > StayPath[i + 1].x) i++;
            Vector3 Dir(Vector3 k) { float y = k.y * Mathf.Deg2Rad, e = k.z * Mathf.Deg2Rad; return _root.transform.TransformDirection(new Vector3(-Mathf.Cos(y) * Mathf.Cos(e), Mathf.Sin(e), Mathf.Sin(y) * Mathf.Cos(e))); }
            float u = Mathf.InverseLerp(StayPath[i].x, StayPath[i + 1].x, _finT);
            return Vector3.Slerp(axis, Vector3.Slerp(Dir(StayPath[i]), Dir(StayPath[i + 1]), u), Ssr(0f, 0.045f, _finT)).normalized;
        }

        /// <summary>当たった後の握りの位置。腕を伸ばしたまま、肩の高さで背中側へ回していく。</summary>
        private Vector3 SwingFinishGrip(Vector3 grip)
        {
            if (!FnOn) return grip;
            if (LungeSwing) return LungeGrip(grip);
            float t = _finT, k = Ssr(0.03f, 0.13f, t); if (k <= 0f) return grip;
            var an = _batter.Animator; Vector3 P(HumanBodyBones b) => an.GetBoneTransform(b).position; var root = _root.transform;
            if (StayOn)
            {
                int n = StayHands.Length, i = 0; while (i < n - 2 && t > StayHands[i + 1].x) i++;
                var h = Vector4.Lerp(StayHands[i], StayHands[i + 1], Mathf.InverseLerp(StayHands[i].x, StayHands[i + 1].x, t));
                return Vector3.Lerp(grip, P(HumanBodyBones.Hips) + root.right * h.y + root.up * h.z + root.forward * h.w, k);
            }
            bool pull = _swingSide == SwingSide.Pull; var rs = P(HumanBodyBones.RightUpperArm);
            float arm = Vector3.Distance(rs, P(HumanBodyBones.RightLowerArm)) + Vector3.Distance(P(HumanBodyBones.RightLowerArm), P(HumanBodyBones.RightHand));
            float yaw = pull ? Mathf.Lerp(FnPullHand0, FnPullHand1, Ssr(0.06f, 0.34f, t)) - FnDrift(t) : Mathf.Lerp(FnOppoHand0, FnOppoHand1, Ssr(0.04f, 0.24f, t));
            float high = pull ? Mathf.Lerp(-0.10f, 0f, Ssr(0.04f, 0.18f, t)) : Mathf.Lerp(Mathf.Lerp(-0.10f, FnOppoHandUp, Ssr(0.02f, 0.12f, t)), FnOppoHandDown, Ssr(0.26f, 0.60f, t));
            var dir = root.TransformDirection(Quaternion.Euler(0f, yaw * (_batter.Mirrored ? -1f : 1f), 0f) * Vector3.forward);
            return Vector3.Lerp(grip, rs + dir * (arm * (pull ? FnPullReach : FnOppoReach)) + root.up * high, k);
        }

        /// <summary>両手の置き場所（バットの真ん中から軸に沿った長さ）。収録の手から取ると、握りを動かしたぶん元の側へ滑って戻るので、グリップに置く。</summary>
        private float SwingFinishAlong(float recorded)
            => FnOn ? Mathf.Lerp(recorded, _cal.BatGripBelowM - _cal.BatLengthM * 0.5f, Ssr(0.03f, 0.13f, _finT)) : recorded;

        /// <summary>左打者の流しで、ひじを向ける先。後ろの腕は下・おへその前（脇を締める）、前の腕は下・外。ほかの振り方では null＝いまの向きのまま。</summary>
        private Vector3? ElbowPole(bool lead, Vector3 now)
        {
            if (!StayOn) return null; var root = _root.transform;
            var to = lead ? -root.up + root.right * FnLeadOut - root.forward * FnLeadBack : -root.up + root.right * FnTuckIn - root.forward * FnTuckBack;
            return Vector3.Slerp(now, to.normalized, Ssr(0f, 0.09f, _finT));
        }

        /// <summary>両腕を先にバットの上へ置く。手の向きは前腕から決めるので、収録の腕のままだと手首が最大110度折れる。</summary>
        private void SettleArms(Vector3 leadHand, Vector3 rearHand)
        {
            if (!FnOn) return;
            float k = Ssr(0f, 0.09f, _finT); if (k <= 0f) return; var an = _batter.Animator;
            for (int s = 0; s < 2; s++)
            {
                bool lead = s == 0; if (!lead && LungeSwing) { LungeFreeArm(); continue; }
                var ua = an.GetBoneTransform(lead ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
                var la = an.GetBoneTransform(lead ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm); var hd = an.GetBoneTransform(lead ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand); var turned = hd.rotation;
                var on = lead ? leadHand : rearHand; on -= (on - ua.position).normalized * 0.07f;   // 手首は、こぶしより肩に近い
                DuelIk.TwoBoneIk(ua, la, hd, Vector3.Lerp(hd.position, on, k), 0f, ElbowPole(lead, (la.position - ua.position).normalized)); hd.rotation = turned;
            }
        }

        /// <summary>構えへ戻る間に残す割合（1=振り終わりの形 0=構え）。</summary>
        private float FnReturn => _finPoseSet && BuntReturning ? Smooth(BuntEaseLeft) : _finPoseSet && !BatterOnSwing && _batter.FadeRemaining > 0f && _batter.FadeDuration > 1e-4f && _batter.FadeFromClip == _swingHitClip
            ? Smooth(Mathf.Clamp01(_batter.FadeRemaining / _batter.FadeDuration)) : 0f;
        private bool BatterOnSwing => _batter.Clip == _swingHitClip;

        /// <summary>振り終わりの形を控える（バットと握りを組み終えた後）。空振り・ファウルのあと構えへ戻るとき、ここから少しずつ戻す。通常の振り終わりも同じ。</summary>
        private void RememberSwingFinish()
        {
            if (!SwungThrough || !_batter.PoseAdvanced || !_batter.Go.activeSelf || _standingPreview) return;
            KeepFinishPose(); _lgPosed = LungeOn;
        }

        /// <summary>いま描いている形（骨・腰・足・バット）を、戻り始めの形として控える。</summary>
        private void KeepFinishPose()
        {
            var an = _batter.Animator; _finPose ??= new Quaternion[(int)HumanBodyBones.LastBone];
            for (int i = 0; i < _finPose.Length; i++) { var b = an.GetBoneTransform((HumanBodyBones)i); if (b != null) _finPose[i] = b.localRotation; }
            // 腰とバットはステージの座標で控える（構えと打撃の収録で体の台の向きが違い、台から見た向きのままだと戻り始めに体が半回転する）
            var hips = an.GetBoneTransform(HumanBodyBones.Hips); var back = Quaternion.Inverse(_root.transform.rotation);
            _finHips = _root.transform.InverseTransformPoint(hips.position); _finHipsR = back * hips.rotation;
            _finBatP = _root.transform.InverseTransformPoint(_bat.transform.position); _finBatR = back * _bat.transform.rotation; _finPoseSet = true;
            for (int s = 0; s < 2; s++) _finHandOnBat[s] = HandOnBat(s);
            for (int s = 0; s < 2; s++) _finFeet[s] = _root.transform.InverseTransformPoint(an.GetBoneTransform(s == 0 ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot).position);
        }

        /// <summary>
        /// 構えへ戻る間、控えた形を残しながら体とバットを戻す。クロスフェードは収録どうしの間なので、そのままだと戻り始めの1コマで形が跳ぶ。
        /// バットを組んだ後・握る前に呼ぶ（戻し途中の手からバットを組むと、握りの計算のぶんだけバットが動く）。
        /// </summary>
        private void ReturnSwingFinish(bool fresh = false)
        {
            if (!_finPoseSet || _batter == null || _bat == null || _standingPreview) return;
            if (!_batter.Go.activeSelf) { _finPoseSet = false; return; }   // 守備ビューの間は打者を隠している＝バットは地面に置いたまま（LayBatOnGround）
            if (!fresh && !_batter.PoseAdvanced) return;
            if (!BatterOnSwing && _batter.FadeRemaining <= 0f && !BuntReturning) _finPoseSet = false;   // 戻り切った。次の打席や足上げの取りやめへ持ち越さない
            float k = FnReturn; if (k <= 0f) return;
            if (BuntReturning) NoteEaseTarget();
            var an = _batter.Animator; var root = _root.transform; var hips = an.GetBoneTransform(HumanBodyBones.Hips); var turned = Quaternion.Slerp(hips.rotation, root.rotation * _finHipsR, k);
            var front = an.GetBoneTransform(HumanBodyBones.LeftFoot); var rear = an.GetBoneTransform(HumanBodyBones.RightFoot);
            var (front1, frontR1, toe1, rearR1) = (front.position, front.rotation, an.GetBoneTransform(HumanBodyBones.RightToes).position, rear.rotation);   // 構えの足
            for (int i = 0; i < _finPose.Length; i++) { var b = an.GetBoneTransform((HumanBodyBones)i); if (b != null) b.localRotation = Quaternion.Slerp(b.localRotation, _finPose[i], k); }
            hips.rotation = turned;
            hips.position = Vector3.Lerp(hips.position, root.TransformPoint(_finHips), k);
            if (BuntReturning) StepFeetBack(an, k); else if (_lgPosed) LungeFeetBack(an, k, front1, frontR1, toe1, rearR1); else LiftReturningFoot(an, k);
            if (!RunningToFirst) BringBatAround(an, k);
        }

        /// <summary>振って戻るのにかける時間[秒]。見逃しの戻り（<see cref="CrossfadeSeconds"/>）と同じ長さだと、肩の上から構えまでバットが振り回されて見える。</summary>
        internal const float SwingReturnSeconds = 0.60f;
        // 戻りの道。振り終わりの手は背中側の肩の上にあるので、顔の前（投手側）を通って本塁側へ渡す。首から見た3次の曲線の途中の2点[m]と、渡す間のバットの向き（本塁側・上・投手側）
        private static readonly Vector3 ReturnBendA = new(-0.40f, -0.06f, 0.44f), ReturnBendB = new(0.38f, -0.18f, 0.44f), ReturnUpright = new(0.05f, 0.95f, 0.25f);
        /// <summary>バットを起こし切る所と、構えの傾きへ寝かせ始める所（戻りの進みの割合）。起こす前に手を渡すと、先が頭を横切る。</summary>
        private const float ReturnRaisedBy = 0.42f, ReturnSettleFrom = 0.42f;

        /// <summary>
        /// 振り終わりの肩の上から、バットを起こして胸の前を通し、構えへ持っていく（issue #3518）。
        /// 場所と向きをまっすぐ補間すると、バットが頭を突き抜け、腕は胴に埋まる。<paramref name="k"/> は戻りの残り（1→0）。
        /// </summary>
        private void BringBatAround(Animator an, float k)
        {
            var root = _root.transform; float u = 1f - k, half = Mathf.Max(0.1f, _cal.BatLengthM) * 0.5f, down = half - BhGripUpM;
            Vector3 up = Vector3.up, plate = root.right * -BatterBack, mound = root.forward; Vector3 W(Vector3 v) => plate * v.x + up * v.y + mound * v.z;
            Vector3 toAxis = (_bat.transform.rotation * up).normalized, fromAxis = (root.rotation * _finBatR * up).normalized, over = W(ReturnUpright).normalized, neck = an.GetBoneTransform(HumanBodyBones.Neck).position;
            Vector3 toGrip = _bat.transform.position - toAxis * down, fromGrip = root.TransformPoint(_finBatP) - fromAxis * down, a = neck + W(ReturnBendA), b = neck + W(ReturnBendB);
            if (BuntReturning)
            {
                if (_batter.Clip != _batter.IdleClip || _batter.Clip == _buntLoopClip || _easeFrom == _buntMissClip) { _bat.transform.SetPositionAndRotation(Vector3.Lerp(_bat.transform.position, root.TransformPoint(_finBatP), k) + SafetyBatRound(k), Quaternion.FromToRotation(up, Vector3.Slerp(toAxis, fromAxis, k))); KeepHandsOnBat(k); return; }
                a = neck + W(BuntReturnBendA); b = neck + W(BuntReturnBendB);
            }
            var grip = k * k * k * fromGrip + 3f * k * k * u * a + 3f * k * u * u * b + u * u * u * toGrip;
            var axis = Vector3.Slerp(Vector3.Slerp(fromAxis, over, Ssr(0f, ReturnRaisedBy, u)), toAxis, Ssr(ReturnSettleFrom, 1f, u)).normalized;
            _bat.transform.SetPositionAndRotation(grip + axis * down, Quaternion.FromToRotation(up, axis));

            // 腕は、途中だけバットの上へ直に置く（両端の形は収録と振り終わりのまま）
            float on = Ssr(0f, 0.30f, u) * (1f - Ssr(0.70f, 1f, u)); if (on <= 0.001f) return;
            // ひじは肩の並びの外・下へ。体は投手のほうから本塁側へ回るので、体から見た向きで決める（真下へ向けると前腕とバットが一直線になり、手がバットの周りを回る）
            var across = Vector3.ProjectOnPlane(an.GetBoneTransform(HumanBodyBones.RightUpperArm).position - an.GetBoneTransform(HumanBodyBones.LeftUpperArm).position, up).normalized;
            for (int s = 0; s < 2; s++)
            {
                bool lead = s == 0; var ua = an.GetBoneTransform(lead ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm); var la = an.GetBoneTransform(lead ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm); var hd = an.GetBoneTransform(lead ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
                var at = grip + axis * (lead ? -0.04f : 0.04f); at -= (at - ua.position).normalized * 0.07f;   // 手首は、こぶしより肩に近い
                var elbow = (-up * 0.6f + across * (lead ? -0.7f : 0.7f)).normalized; var turned = hd.rotation;
                float hold = !lead && _lgPosed ? on * LungeRearOnBat : on;   // 離れていた後ろの手は、遅れて握り直す
                DuelIk.TwoBoneIk(ua, la, hd, Vector3.Lerp(hd.position, at, hold), 0f, Vector3.Slerp((la.position - ua.position).normalized, elbow, hold)); hd.rotation = turned;
            }
        }

        /// <summary>検査用: いまの球の振り終わりの種類と、当たってからの秒（負＝まだ・通常の形）。</summary>
        internal (SwingSide Side, float T) SwingFinishForTest => (_swingSide, _finT);
    }
}
