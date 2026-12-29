using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 死球の場面（issue #3306・設計書18 §7-2）。表示専用＝判定・帯・指紋には関与しない。
    ///
    /// 時刻は<b>球を離してからの実秒</b>（<c>_hbT</c>）。当たる時刻（<c>_hbHit</c>）は球の到達（flight）で、
    /// 当たる約 <see cref="HbLead"/> 秒前に打者がとっさに背を向けて避け始める。当たる場所は球の高さで3つに分ける:
    /// 腕（1.05m以上）・背中（0.60m以上）・足（それより下）。
    ///
    /// 段取り（stage）: 0=通常（構えのまま球を待つ）→ 1=避け始め（収録 Type03/04 へつなぐ）→ 2=当たった後
    /// （球が跳ね返って転がる・バットを手放す・一塁へ歩き出す）。
    /// 据え置きの長さは <see cref="DuelStageRig.PendingResultHoldSeconds"/> で画面側へ渡す。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        private enum HbPart { Arm, Back, Leg }

        /// <summary>腕と背中の境目の高さ[m]。これ以上＝腕。</summary>
        private const float HbArmMinY = 1.05f;
        /// <summary>背中と足の境目の高さ[m]。これ以上＝背中、未満＝足。</summary>
        private const float HbBackMinY = 0.60f;
        /// <summary>当たる何秒前から避け始めるか（人がとっさに動ける時間。issue の完了条件は 0.3 秒より早くない）。</summary>
        internal const float HbLead = 0.24f;

        private const string HbBackClipName = "AA_Baseball_Batter_Hit_ByPitch_Type03";
        private const string HbLegClipName = "AA_Baseball_Batter_Hit_ByPitch_Type04";
        public const string UmpireTimeClipName = "AA_Baseball_Umpire_Crouch_Time";

        private bool _hbOn;
        private float _hbT, _hbHit, _hbEnd;
        private HbPart _hbPart;
        private int _hbStage;
        private bool _hbUmp, _hbBatHand, _hbBatDown, _hbHitSoundDone;
        private Vector3 _hbBallP, _hbBallV, _hbBatAxisL, _hbBatP, _hbBatV, _hbBatAxis, _hbHandPrev;
        private float _hbBatT, _hbTurned;
        private bool _hbBallInit, _hbRebaseWas;

        /// <summary>収録の中で当たる時刻[クリップ秒]。</summary>
        private float HbMoment => _hbPart == HbPart.Leg ? 1.10f : 1.20f;
        /// <summary>避け始めの切り口[クリップ秒]（ここから当たる時刻までを <see cref="HbLead"/> 秒で流す）。</summary>
        private const float HbStart = 0.82f;
        private float HbAfterSpeed => _hbPart == HbPart.Leg ? 1.25f : 1.2f;
        /// <summary>見せる収録の終わり[クリップ秒]。</summary>
        private float HbClipEnd => _hbPart == HbPart.Leg ? 6.0f : 5.7f;
        /// <summary>バットを手から離す収録の時刻[クリップ秒]。</summary>
        private float HbDrop => _hbPart == HbPart.Arm ? 1.45f : _hbPart == HbPart.Back ? 2.75f : 2.0f;
        /// <summary>歩きながら一塁へ向き始める収録の時刻[クリップ秒]。</summary>
        private float HbTurnAt => _hbPart == HbPart.Leg ? 4.4f : 3.6f;
        /// <summary>
        /// 歩きながら体ごと回して、歩く向きを一塁へ合わせる量[度]（鏡映の親の中の値＝左打者は符号が逆に効く）。
        /// 収録の歩きは構えに対して背中・腕で約56°・足で約62°（一塁は約46°）、鏡映した左打者はそのぶん一塁から外れるので、
        /// 実測（<c>DuelStageHitByPitchTests.TheBatterWalksOffTowardFirstBase</c>）で一塁の向きへ合わせた。
        /// </summary>
        private float HbWalkTurnDeg => (_hbPart == HbPart.Leg ? (_batter.Mirrored ? -110f : -17f) : (_batter.Mirrored ? -102f : -10f))
            + Mathf.DeltaAngle(_hbAlignYaw, _hbPart == HbPart.Leg ? HbAlignRefLegDeg : HbAlignRefDeg);
        /// <summary>
        /// 上の回す量を合わせたときの、足を合わせ終わった体の向き[度]（ふだんの構え・<see cref="HbFeetAlign"/>・鏡映の内側の値＝左右同じ）。
        /// バントの構えは足の並びが違い、体の向きが変わるので、その差を歩き出しで引く（引かないと一塁から約35度外れた）。
        /// </summary>
        private const float HbAlignRefDeg = 121.9f, HbAlignRefLegDeg = 151.0f;
        private float _hbAlignYaw;
        private const float HbFootShare = 0.2f;      // 両足の寄せ: 0＝軸足（着いたまま）に合わせ、1＝前足（すぐ宙を動く）に合わせる
        private const float HbFootFadeM = 0.25f;     // 足が地面を離れて動いた距離がこれに達したら差を消し切る
        private const float HbApologyAt = 1.15f;     // 投手が帽子へ手をやり始める（当たってから）

        // ── 怪我をした死球（issue #3305） ───────────────────────────

        private KokoSim.Engine.Players.InjurySite? _hbInjurySite;

        /// <summary>
        /// 次に投げる球が、打者の怪我をする死球だと知らせる（<see cref="OnPitchReleased(float,DuelPitchOutcome)"/> の直前に呼ぶ。1球で消える）。
        /// 動きは怪我をした部位に合わせる＝「足首の捻挫」で腕を押さえない。
        /// </summary>
        public void SetHitByPitchInjury(KokoSim.Engine.Players.InjurySite site) => _hbInjurySite = site;

        private bool _hbInjured, _hbGone;
        private const float HbLeaveMaxSeconds = 4f;   // 万一出切らなくても、収録の終わりからこれだけ待てば次へ進める

        /// <summary>
        /// 怪我をした打者が、まだ画面から出切っていないか。怪我の帯は、打席が空いてから出す
        /// （歩いている打者に「負傷」と重なると違和感がある。オーナー決定 2026-12-28）。
        /// </summary>
        public bool InjuredBatterLeaving => _hbOn && _hbInjured && !_hbGone && _hbT < _hbEnd + HbLeaveMaxSeconds;

        /// <summary>もう待たない（呼び元の上限に達した）。以後この死球では <see cref="InjuredBatterLeaving"/> は false。</summary>
        public void StopWaitingForInjuredBatter() => _hbGone = true;

        private static float HbPlateYOf(KokoSim.Engine.Players.InjurySite site) => site switch
        {
            KokoSim.Engine.Players.InjurySite.Ankle or KokoSim.Engine.Players.InjurySite.Knee => 0.3f,
            KokoSim.Engine.Players.InjurySite.Back => 0.85f,
            _ => 1.25f,
        };

        // ── 開始・終了 ──────────────────────────────────────────────

        /// <summary>1球ぶんの死球の場面を予約する（<see cref="ScheduleReactions"/> から。flight＝球の到達）。</summary>
        private bool HbBegin(float flight, float plateY)
        {
            // 収録が揃わない環境（購入モーションの無い端末）は何もせず、呼び元が従来の1本へ落とす
            if (LoadClip(HbBackClipName) == null || LoadClip(HbLegClipName) == null || LoadClip(UmpireTimeClipName) == null) return false;
            _hbInjured = _hbInjurySite.HasValue; _hbGone = false;
            if (_hbInjurySite is { } hurt) plateY = HbPlateYOf(hurt);
            _hbInjurySite = null;
            _hbPart = plateY >= HbArmMinY ? HbPart.Arm : plateY >= HbBackMinY ? HbPart.Back : HbPart.Leg;
            _hbOn = true; _hbT = 0f; _hbHit = flight; _hbStage = 0;
            _hbUmp = _hbBatHand = _hbBatDown = _hbHitSoundDone = false;
            _hbBatT = 0f; _hbTurned = 0f;
            _hbEnd = flight + (HbClipEnd - HbMoment) / HbAfterSpeed;
            _pitcher.EndAt = _pitcher.Clip.length - 0.02f;
            PendingResultHoldSeconds = _hbEnd - flight;
            return true;
        }

        /// <summary>場面を終える（次の打席・中断・場面の差し替え）。球・バット・投手の打ち切りを元へ戻す。</summary>
        private void HbStop()
        {
            if (!_hbOn) return;
            bool ballMoved = _hbStage >= 2;
            _hbOn = false;
            if (_hbStage >= 3) Restore(_batter, _hbWalkSnap);   // 立ち位置・待機の収録・ルートモーションを打席のものへ
            if (_hbStage >= 1 && _batter != null)
            {
                _batter.RebaseXWhileSwinging = _hbRebaseWas;
                // 先に構えの収録へ戻しておく: 歩いた死球の収録から次の姿勢へ直接切り替えると、収録の移動の残りが1度だけ足され、
                // 次の打者の最初の1コマが打席から16〜30cm横へずれて映った（この切り替えで受け取っておけば次は足されない）
                if (_batter.IdleClip != null) SetActorClip(_batter, _batter.IdleClip, 0f, _batter.IdleEndAt);
                _batter.Speed = 1f;
            }
            _hbBlends.Clear();
            if (_pitcher != null) _pitcher.EndAt = _pitcher.DefaultEndAt;
            if (_bat != null) _bat.SetActive(true);   // 手放したバットは次の AlignBat が手元へ戻す
            if (ballMoved) HoldBallInHand();
        }

        // ── 場面の後（次の打席がすぐ始まらないとき） ─────────────────
        // 怪我の帯・交代パネル（issue #3305）などで次の打席が待たされると、死球の収録が終わって待機＝打席の構えへ戻り、
        // 歩いていた打者が打席へ瞬間移動して見えた。待つ間は、そのまま一塁へ歩かせて画面の外へ出す。怪我の帯は、出切ってから。

        private const float HbWalkOffSpeed = 2f;          // 歩きの収録の倍率（死球の収録の歩き終わりから急に遅くならない）
        private const float HbWalkOffClipMps = 0.73f;     // 歩きの収録の前進の速さ[m/s]（LocoClip と同じ）
        private const float HbWalkOffMaxM = 8f;           // ここまで歩けば画面の外＝その場で足踏みさせておく
        private DuelActorSnapshot _hbWalkSnap;
        private Vector2 _hbWalkP, _hbWalkDir;
        private float _hbWalked;

        private void HbBeginWalkOff()
        {
            var walk = LoadClip(TimeoutWalkClipName);
            if (walk == null) return;
            _hbStage = 3; _hbWalked = 0f;
            _hbWalkSnap = Snapshot(_batter);
            _hbWalkSnap.Clip = _hbWalkSnap.IdleClip; _hbWalkSnap.Time = 0f; _hbWalkSnap.EndAt = _hbWalkSnap.IdleEndAt; _hbWalkSnap.Speed = 1f;
            var hip = HbHips(_batter);
            float f = (float)KokoSim.Engine.Match.Field.FieldGeometry.StandardBaseDistanceM * 0.70710678f;
            _hbWalkP = new Vector2(hip.x, hip.z);
            _hbWalkDir = (new Vector2(f, f) - _hbWalkP).normalized;
            SetRootMotion(_batter, false);   // 前進は下の HbWalkOff が足す
            HbSwitch(_batter, walk, 0f, HbWalkOffSpeed, _batter.BasePos, 0.25f);
            _batter.IdleClip = walk; _batter.EndAt = _batter.IdleEndAt = 0f;
            HbWalkOff(0f);
        }

        private void HbWalkOff(float dt)
        {
            float step = Mathf.Min(HbWalkOffClipMps * HbWalkOffSpeed * dt, HbWalkOffMaxM - _hbWalked);
            _hbWalked += step; _hbWalkP += _hbWalkDir * step;
            PlaceFielder(_batter, _hbWalkP.x, _hbWalkP.y, Mathf.Atan2(_hbWalkDir.x, _hbWalkDir.y) * Mathf.Rad2Deg);
            if (!_hbGone) _hbGone = HbBatterRightEdge() < 0f;
        }

        /// <summary>打者の骨のうち、画面で一番右にある物の横の位置（0＝左端・1＝右端）。0 未満なら体が左へ出切っている。</summary>
        private float HbBatterRightEdge()
        {
            float x = float.NegativeInfinity;
            for (int b = 0; b < (int)HumanBodyBones.LastBone; b++)
            {
                var tr = _batter.Animator.GetBoneTransform((HumanBodyBones)b);
                if (tr != null) x = Mathf.Max(x, _camera.WorldToViewportPoint(tr.position).x);
            }
            return x;
        }

        // ── つなぎ（前の姿勢から新しい収録へ混ぜる） ─────────────────

        private sealed class HbBlend
        {
            public Actor A; public Transform[] Bones; public Quaternion[] Rot;
            public Vector3 HipP; public Quaternion HipR; public float T, Dur;
        }
        private readonly List<HbBlend> _hbBlends = new();

        private Vector3 HbHips(Actor a) => _root.transform.InverseTransformPoint(a.Animator.GetBoneTransform(HumanBodyBones.Hips).position);

        /// <summary>収録を差し替え、差し替え前の姿勢から <paramref name="blend"/> 秒で混ぜ込む。</summary>
        private void HbSwitch(Actor a, AnimationClip clip, float seek, float speed, Vector3 basePos, float blend)
        {
            var b = HbCapture(a, blend);
            _hbBlends.RemoveAll(x => x.A == a);
            var bp = a.BasePos; a.BasePos = basePos;
            SetActorClip(a, clip, seek, 0f); a.EndAt = clip.length - 0.02f; a.Speed = speed; a.Holding = false; a.HoldRemaining = 0f;
            a.BasePos = bp;
            if (a == _pitcher) GroundFix(a);
            _hbBlends.Add(b); HbApplyBlend(b);
        }

        /// <summary>いまの姿勢を控える（収録を差し替えた後に <see cref="HbApplyBlend"/> で混ぜ込む）。</summary>
        private HbBlend HbCapture(Actor a, float seconds)
        {
            var b = new HbBlend { A = a, Dur = seconds, Bones = new Transform[(int)HumanBodyBones.LastBone], Rot = new Quaternion[(int)HumanBodyBones.LastBone] };
            for (int i = 0; i < b.Bones.Length; i++)
            {
                b.Bones[i] = a.Animator.GetBoneTransform((HumanBodyBones)i);
                if (b.Bones[i] != null) b.Rot[i] = b.Bones[i].localRotation;
            }
            b.HipP = HbHips(a); b.HipR = Quaternion.Inverse(_root.transform.rotation) * b.Bones[0].rotation;
            return b;
        }

        private void HbApplyBlend(HbBlend b)
        {
            float u = Mathf.Clamp01(b.T / b.Dur), w = u * u * (3f - 2f * u); var h = b.Bones[0];
            h.position = Vector3.Lerp(_root.transform.TransformPoint(b.HipP), h.position, w);
            h.rotation = Quaternion.Slerp(_root.transform.rotation * b.HipR, h.rotation, w);
            for (int i = 1; i < b.Bones.Length; i++)
                if (b.Bones[i] != null) b.Bones[i].localRotation = Quaternion.Slerp(b.Rot[i], b.Bones[i].localRotation, w);
        }

        // ── 足: 構えの場所に残し、差はその足が動くときだけ消す ──────────

        private readonly Vector3[] _hbFootFrom = new Vector3[2], _hbFootGap = new Vector3[2], _hbFootPrev = new Vector3[2], _hbRaw = new Vector3[2];
        private readonly float[] _hbFootLeft = new float[2];

        private Vector3 HbFoot(int k) => _root.transform.InverseTransformPoint(
            _batter.Animator.GetBoneTransform(k == 0 ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot).position);

        private void HbFeetBefore() { for (int k = 0; k < 2; k++) _hbFootFrom[k] = HbFoot(k); }

        /// <summary>
        /// つなぎの混ぜ込みを外した素の姿勢で足を測り、収録の足の並びを構えの足の並びへ回し、
        /// 両足の真ん中（やや軸足寄り）を構えの場所へ置く。収録の足の並びは構えから斜めに回った向きで入っていた（約50度）。
        /// </summary>
        private void HbFeetAlign()
        {
            var b = _hbBlends.Find(x => x.A == _batter); var keep = b != null ? b.T : 0f;
            EvaluateGraph(_batter, 0f);
            // 鏡映の内側の座標で測る＝左打者も同じ式
            var g = _batter.Go.transform; var par = g.parent;
            Vector3 In(Vector3 p) => par.InverseTransformPoint(_root.transform.TransformPoint(p));
            var a1 = In(_hbFootFrom[0]) - In(_hbFootFrom[1]); var a0 = In(HbFoot(0)) - In(HbFoot(1)); a1.y = a0.y = 0f;
            float turn = Vector3.SignedAngle(a0, a1, Vector3.up);
            g.localRotation = Quaternion.Euler(0f, turn, 0f) * g.localRotation;
            _hbAlignYaw = g.localEulerAngles.y;
            var r = _hbFootFrom[1] - HbFoot(1); var l = _hbFootFrom[0] - HbFoot(0); r.y = l.y = 0f;
            var shift = Vector3.Lerp(r, l, HbFootShare);
            g.position += _root.transform.TransformVector(shift); GroundFix(_batter);
            for (int k = 0; k < 2; k++)
            {
                var now = HbFoot(k);
                _hbFootGap[k] = _hbFootFrom[k] - now; _hbFootPrev[k] = now; _hbRaw[k] = now; _hbFootLeft[k] = 1f;
            }
            if (b != null) { b.T = keep; HbApplyBlend(b); }
        }

        private void HbFeetFix()
        {
            var an = _batter.Animator; GroundFix(_batter);
            for (int k = 0; k < 2; k++)
            {
                var b = _hbBlends.Find(x => x.A == _batter); var raw = _hbRaw[k]; var mv = raw - _hbFootPrev[k]; mv.y = 0f; _hbFootPrev[k] = raw;
                float m = mv.magnitude;
                // 収録の足が水平に動いた分だけ差を消す（合計 HbFootFadeM 動いたら0）。着いている間は変えない
                if (m > 0.012f) _hbFootLeft[k] = Mathf.Max(0f, _hbFootLeft[k] - m / HbFootFadeM);
                var gap = _hbFootGap[k] * Mathf.SmoothStep(0f, 1f, _hbFootLeft[k]); gap.y = 0f;
                if (gap.sqrMagnitude < 1e-6f && b == null) continue;
                bool left = k == 0;
                var foot = an.GetBoneTransform(left ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot); var rot = foot.rotation;
                var want = raw + gap;
                if (_hbStage == 1 && _hbFootLeft[k] > 0.98f)
                    want.y = Mathf.Lerp(_hbFootFrom[k].y, want.y, Ssr(_hbHit - HbLead, _hbHit - HbLead + 0.12f, _hbT));
                DuelIk.TwoBoneIk(an.GetBoneTransform(left ? HumanBodyBones.LeftUpperLeg : HumanBodyBones.RightUpperLeg),
                    an.GetBoneTransform(left ? HumanBodyBones.LeftLowerLeg : HumanBodyBones.RightLowerLeg), foot,
                    _root.transform.TransformPoint(want), 0f);
                foot.rotation = rot;
            }
        }

        /// <summary>歩き出しの効き（0→1）。収録の歩き出しの時刻から1秒かけて立ち上げる。</summary>
        private float HbWalkWeight() => Ssr(HbTurnAt, HbTurnAt + 1.0f, _batter.Time);

        private static float Ssr(float a, float b, float t) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, t));

        /// <summary>
        /// 球が当たる体の点（stage-local）。投手側の表面。腕・足は骨の線から**骨に直角に**投手側へ半径ぶん出した点
        /// （斜めに構えた腕へ真っ直ぐ +z へ出すと表面から浮く）。
        /// </summary>
        private Vector3 HbContact()
        {
            var est = HbContactEstimate();
            // 当たる直前（球が体に届く最後の数コマ）と当たる瞬間だけ表面へ合わせる。毎コマ全身を焼くと重いので
            return _hbT >= _hbHit - HbSnapWindowS ? HbSnapToSurface(est) : est;
        }

        private const float HbSnapWindowS = 0.08f;

        private Vector3 HbContactEstimate()
        {
            var an = _batter.Animator;
            Vector3 P(HumanBodyBones b) => _root.transform.InverseTransformPoint(an.GetBoneTransform(b).position);
            Vector3 OnLimb(HumanBodyBones from, HumanBodyBones to, float t, float reach)
            {
                var a = P(from); var axis = P(to) - a;
                var n = Vector3.ProjectOnPlane(Vector3.forward, axis);
                n = n.sqrMagnitude < 1e-6f ? Vector3.forward : n.normalized;
                return a + axis * t + n * reach;
            }
            if (_hbPart == HbPart.Arm) return OnLimb(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, 0.45f, HbArmReachM);
            if (_hbPart == HbPart.Leg) return OnLimb(HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, 0.35f, HbLegReachM);
            return Vector3.Lerp(P(HumanBodyBones.Hips), P(HumanBodyBones.Chest), 0.75f) + new Vector3(0f, 0f, 0.13f);
        }

        // 骨の線から球の中心までの距離[m]＝腕・足の半径＋球の半径−へこみ
        private const float HbArmReachM = 0.07f;
        private const float HbLegReachM = 0.08f;

        // ── 毎コマ: 骨を動かす前 ────────────────────────────────────

        private void HbBefore(float dt)
        {
            if (!_hbOn) return;
            _hbT += dt; float t = _hbT;
            foreach (var b in _hbBlends) b.T += dt;
            _hbBlends.RemoveAll(b => b.T >= b.Dur);
            if (_hbStage == 0 && t >= _hbHit - HbLead)
            {
                _hbStage = 1;
                // 足上げ・スイングの予約は、避け始める時点で捨てる（それまでの足上げの絵は従来どおり。避ける動作と二重にならない）
                _batterPreLoaded = false; _swingCountdown = -1f; _preLoadCountdown = -1f; _batTrailSwing = false;
                // 打者は振っている間 x を毎コマ基準へ戻される（#446）。歩き出しの道筋まで戻されるので死球の間は外す
                _hbRebaseWas = _batter.RebaseXWhileSwinging; _batter.RebaseXWhileSwinging = false;
                HbFeetBefore();
                HbSwitch(_batter, LoadClip(_hbPart == HbPart.Leg ? HbLegClipName : HbBackClipName),
                    HbStart, (HbMoment - HbStart) / HbLead, _batter.BasePos, 0.14f);
                HbFeetAlign();
                HbFeetFix();   // 次のポーズのコマを待たず、いまの絵から足を構えの場所へ（避け始めの前後で足が飛ばない）
            }
            if (_hbStage == 1 && t >= _hbHit)
            {
                _hbStage = 2; _batter.Speed = HbAfterSpeed; _hbBallInit = false; _ballT = -1f;
                float side = _batter.Mirrored ? -1f : 1f;
                _hbBallV = _hbPart == HbPart.Leg ? new Vector3(0.9f * side, 0.9f, 1.5f) : new Vector3(0.7f * side, 1.0f, 1.7f);
                if (!_hbHitSoundDone) { _hbHitSoundDone = true; KokoSim.Unity.Audio.MatchSfx.PlayHitByPitch(_hbPart == HbPart.Leg); }
            }
            if (!_hbUmp && t >= _hbHit + 0.15f)
            {
                _hbUmp = true;
                var clip = LoadClip(UmpireTimeClipName);
                if (clip != null) HbSwitch(_umpire, clip, 1.0f, 1.35f, _umpire.BasePos, 0.2f);
            }
            // 歩き出す向きを一塁へ（収録は真横へ歩く。右打者は向きを合わせればそのまま一塁方向・左打者は鏡映なので歩きながら回す）
            if (_hbStage == 2)
            {
                float want = HbWalkWeight() * HbWalkTurnDeg, d = want - _hbTurned;
                if (Mathf.Abs(d) > 0.01f)
                {
                    var g = _batter.Go.transform;
                    var piv = g.parent.InverseTransformPoint(_batter.Animator.GetBoneTransform(HumanBodyBones.Hips).position); piv.y = 0f;
                    var q = Quaternion.Euler(0f, d, 0f); var lp = g.localPosition; var off = lp - piv; off.y = 0f; var r = piv + q * off; r.y = lp.y;
                    g.localPosition = r; g.localRotation = q * g.localRotation; _hbTurned = want;
                }
            }
            if (_hbStage == 3) HbWalkOff(dt);
            else if (_hbStage == 2 && t >= _hbEnd) HbBeginWalkOff();
            // 次のセットへ飛ばず、立ったまま見守る
            if (_pitcher.Clip == _pitchClip && _pitcher.Time > 5.85f) _pitcher.Speed = 0f;
        }

        // ── 毎コマ: 骨を動かした後（ポーズを書き直したコマだけ） ─────

        private void HbAfter(bool stepped, float dt)
        {
            if (!_hbOn) return;
            float since = _hbT - _hbHit;
            bool batterPosed = stepped && _batter.PoseAdvanced && _hbStage >= 1;
            if (batterPosed) { GroundFix(_batter); for (int k = 0; k < 2; k++) _hbRaw[k] = HbFoot(k); }
            if (stepped) foreach (var b in _hbBlends) if (b.A.PoseAdvanced) HbApplyBlend(b);
            if (batterPosed && _hbStage < 3) HbFeetFix();
            if (batterPosed && _hbPart == HbPart.Arm && _hbStage == 2) HbHoldArm();
            if (batterPosed) HbBatterHands();
            if (stepped && _umpire.PoseAdvanced && _hbUmp)
            {
                float hu = Ssr(0.35f, 0.7f, since) * (1f - Ssr(1.9f, 2.4f, since));
                HbHand(_umpire.Animator, true, HandShapes.Halt, hu); HbHand(_umpire.Animator, false, HandShapes.Halt, hu);
            }
            if (stepped && _pitcher.PoseAdvanced) HbApology(since);
            if (stepped && _catcher.PoseAdvanced) HbLookAtBatter(since);
            HbBat(stepped, dt);
            HbBall(dt);
            if (HbRecordForTest && batterPosed) HbRecord(since);
        }

        /// <summary>手の形の表を当てる。向きは手のひらから見た成分なので、体格・左右・鏡映に依らない。</summary>
        internal static void HbHand(Animator an, bool left, Vector3[] shape, float w)
        {
            if (w <= 0f || an == null) return;
            int o = (int)(left ? HumanBodyBones.LeftThumbProximal : HumanBodyBones.RightThumbProximal);
            var hd = an.GetBoneTransform(left ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand); if (hd == null) return;
            var b = new Transform[15];
            for (int i = 0; i < 15; i++) { b[i] = an.GetBoneTransform((HumanBodyBones)(o + i)); if (b[i] == null) return; }
            var up = (b[6].position - hd.position).normalized;
            var lat = Vector3.ProjectOnPlane(b[3].position - b[12].position, up).normalized; var nr = Vector3.Cross(up, lat);
            // 握る側: 中指の先が手首へ近づくほう
            var d0 = b[8].position - b[6].position;
            if ((b[6].position + Quaternion.AngleAxis(60f, Vector3.Cross(up, nr)) * d0 - hd.position).sqrMagnitude
                > (b[6].position + Quaternion.AngleAxis(-60f, Vector3.Cross(up, nr)) * d0 - hd.position).sqrMagnitude) nr = -nr;
            for (int f = 0; f < 5; f++) for (int k = 0; k < 3; k++)
            {
                var t = b[f * 3 + k]; var v = shape[f * 3 + k]; var want = (up * v.x + lat * v.y + nr * v.z).normalized; Vector3 cur;
                if (k < 2) cur = b[f * 3 + k + 1].position - t.position;
                else if (t.childCount > 0) cur = t.GetChild(0).position - t.position;
                else cur = t.rotation * (Quaternion.Inverse(b[f * 3 + 1].rotation) * (t.position - b[f * 3 + 1].position));   // 先の骨が無い素体: 中節と同じ軸とみなす
                if (cur.sqrMagnitude < 1e-10f) continue;
                DuelIk.RotateAround(t, t.position, Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(cur, want), w));
            }
        }

        private static Vector3[] HbMix(Vector3[] a, Vector3[] b, float w)
        {
            var r = new Vector3[15];
            for (int i = 0; i < 15; i++) r[i] = Vector3.Slerp(a[i], b[i], w);
            return r;
        }

        /// <summary>打者の両手の形: 握る→当たって驚く→縮こまる→離す→力を抜いて歩く。</summary>
        private void HbBatterHands()
        {
            if (_hbStage == 3) { HbHand(_batter.Animator, true, HandShapes.Rest, 1f); HbHand(_batter.Animator, false, HandShapes.Rest, 1f); return; }
            float c = _batter.Time, walk = Ssr(4.3f, 4.8f, c); var an = _batter.Animator;
            float hit = Ssr(HbMoment - 0.02f, HbMoment + 0.08f, c), shut = Ssr(HbMoment + 0.12f, HbMoment + 0.4f, c);
            // 左手（先にバットを離す）
            var l = HbMix(HbMix(HandShapes.Grip, HandShapes.Startle, hit), HandShapes.Protect, shut * (_hbPart == HbPart.Arm ? 1f : 0.35f));
            HbHand(an, true, HbMix(l, HandShapes.Rest, walk), 1f);
            // 右手（バットを持ち、離す瞬間に開く）
            var r = HbMix(HbMix(HandShapes.Grip, HandShapes.Open, Ssr(HbDrop - 0.08f, HbDrop + 0.08f, c)), HandShapes.Rest, Ssr(HbDrop + 0.2f, HbDrop + 0.6f, c));
            if (_hbPart == HbPart.Arm)
                r = HbMix(r, HbMix(HandShapes.Grip, HandShapes.Rest, 0.62f), Ssr(1.65f, 1.95f, c) * (1f - Ssr(4.2f, 4.6f, c)));
            HbHand(an, false, HbMix(r, HandShapes.Rest, walk), 1f);
        }

        /// <summary>右手で左の上腕を押さえ、左腕は体の前へ曲げる。</summary>
        private void HbHoldArm()
        {
            float c = _batter.Time, w = Ssr(1.45f, 1.85f, c) * (1f - Ssr(4.3f, 4.8f, c)); if (w <= 0f) return;
            var an = _batter.Animator; Transform B(HumanBodyBones x) => an.GetBoneTransform(x); float m = MirrorSign(_batter);
            var lu = B(HumanBodyBones.LeftUpperArm); var ll = B(HumanBodyBones.LeftLowerArm); var lh = B(HumanBodyBones.LeftHand);
            var ru = B(HumanBodyBones.RightUpperArm); var rl = B(HumanBodyBones.RightLowerArm); var rh = B(HumanBodyBones.RightHand);
            var right = (ru.position - lu.position).normalized; var up = (B(HumanBodyBones.Neck).position - B(HumanBodyBones.Hips).position).normalized;
            var fwd = Vector3.Cross(right, up) * m;
            // 背中を丸めて、当たった肩をすくめる
            var sp = B(HumanBodyBones.Spine); sp.rotation = Quaternion.AngleAxis(16f * w * m, right) * sp.rotation;
            var wave = 0.012f * Mathf.Sin(_hbT * 16f) * (1f - Ssr(2.4f, 3.4f, c));   // さする
            DuelIk.TwoBoneIk(lu, ll, lh, Vector3.Lerp(lh.position, B(HumanBodyBones.Hips).position + up * 0.20f + fwd * 0.20f + right * 0.02f, w), 0f, -right + up * -0.6f);
            var grip = Vector3.Lerp(lu.position, ll.position, 0.45f) + fwd * 0.09f + up * wave;
            var mid = B(HumanBodyBones.RightMiddleProximal);
            var cur = Quaternion.LookRotation(mid.position - rh.position, up); var want = Quaternion.LookRotation(-right * 0.9f + up * 0.35f, up);
            rh.rotation = Quaternion.Slerp(Quaternion.identity, want * Quaternion.Inverse(cur), w) * rh.rotation; var hr = rh.rotation;
            var wrist = grip - (HandCenter(rh, mid) - rh.position);
            DuelIk.TwoBoneIk(ru, rl, rh, Vector3.Lerp(rh.position, wrist, w), 0f, right * 0.5f - up * 0.8f + fwd * 0.4f);
            rh.rotation = hr;
        }

        /// <summary>投手: 帽子のつばに手をやって頭を下げる。</summary>
        private void HbApology(float since)
        {
            float a = HbApologyAt, w = Ssr(a, a + 0.35f, since) * (1f - Ssr(a + 1.0f, a + 1.4f, since)); if (w <= 0f) return;
            var an = _pitcher.Animator; Transform B(HumanBodyBones x) => an.GetBoneTransform(x); float m = MirrorSign(_pitcher);
            var ru = B(HumanBodyBones.RightUpperArm); var lu = B(HumanBodyBones.LeftUpperArm);
            var right = Vector3.ProjectOnPlane(ru.position - lu.position, Vector3.up).normalized;
            float bow = Ssr(a + 0.2f, a + 0.5f, since) * (1f - Ssr(a + 0.85f, a + 1.25f, since));
            foreach (var (b, deg) in new[] { (HumanBodyBones.Spine, 12f), (HumanBodyBones.Chest, 8f), (HumanBodyBones.Neck, 16f) })
            { var x = B(b); if (x != null) x.rotation = Quaternion.AngleAxis(deg * bow * m, right) * x.rotation; }
            var head = B(HumanBodyBones.Head); var hf = head.TransformDirection(_pitcher.HeadFwdLocal).normalized; var hu = head.TransformDirection(_pitcher.HeadUpLocal).normalized;
            var hr = Vector3.Cross(hu, hf) * m; var brim = head.position + hf * 0.16f + hu * 0.17f + hr * 0.05f;
            var rh = B(HumanBodyBones.RightHand); var tip = B(HumanBodyBones.RightIndexDistal) ?? B(HumanBodyBones.RightMiddleProximal);
            var mid = B(HumanBodyBones.RightMiddleProximal);
            var cur = Quaternion.LookRotation(mid.position - rh.position, hu); var want = Quaternion.LookRotation(-hr * 0.7f + hu * 0.6f + hf * 0.15f, hu);
            rh.rotation = Quaternion.Slerp(Quaternion.identity, want * Quaternion.Inverse(cur), w) * rh.rotation; var rot = rh.rotation;
            HbHand(an, false, HandShapes.Pinch, w);
            DuelIk.TwoBoneIk(ru, B(HumanBodyBones.RightLowerArm), rh,
                Vector3.Lerp(rh.position, brim - ((tip.position + (B(HumanBodyBones.RightThumbDistal) ?? tip).position) * 0.5f - rh.position), w),
                0f, hr * 0.9f - hu * 0.5f + hf * 0.3f);
            rh.rotation = rot;
        }

        /// <summary>捕手は打者のほうを見る。</summary>
        private void HbLookAtBatter(float since)
        {
            float w = Ssr(0.15f, 0.45f, since); if (w <= 0f) return;
            var head = _catcher.Animator.GetBoneTransform(HumanBodyBones.Head); var neck = _catcher.Animator.GetBoneTransform(HumanBodyBones.Neck);
            var f = Vector3.ProjectOnPlane(head.TransformDirection(_catcher.HeadFwdLocal), Vector3.up);
            var to = Vector3.ProjectOnPlane(_batter.Animator.GetBoneTransform(HumanBodyBones.Chest).position - head.position, Vector3.up);
            float d = Mathf.Clamp(Vector3.SignedAngle(f, to, Vector3.up), -65f, 65f) * w;
            neck.rotation = Quaternion.AngleAxis(d * 0.5f, Vector3.up) * neck.rotation;
            head.rotation = Quaternion.AngleAxis(d * 0.5f, Vector3.up) * head.rotation;
        }

        /// <summary>バット: 両手→右手だけ→手を離れて地面へ（落ちながら寝て、太いほうが先に着いて軽く跳ねて止まる）。</summary>
        private void HbBat(bool stepped, float dt)
        {
            if (_bat == null || _hbStage < 1) return;
            var rt = _root.transform; float half = _cal.BatLengthM * 0.5f; var rhT = _batter.Animator.GetBoneTransform(HumanBodyBones.RightHand);
            var fist = Fist(rhT, HumanBodyBones.RightMiddleProximal);
            float c = _batter.Time;
            if (!_hbBatHand)
            {
                if (c < 1.0f || !stepped) return;
                _hbBatHand = true; _hbBatAxisL = Quaternion.Inverse(rhT.rotation) * (_bat.transform.rotation * Vector3.up); _hbHandPrev = rt.InverseTransformPoint(fist); return;
            }
            if (!_hbBatDown)
            {
                if (!stepped && _bat.activeSelf) return;
                var ax = (rhT.rotation * _hbBatAxisL).normalized; var center = fist + ax * (half - 0.07f);
                var now = rt.InverseTransformPoint(fist); var vel = (now - _hbHandPrev) * PoseFps; _hbHandPrev = now;
                _bat.transform.SetPositionAndRotation(center, Quaternion.FromToRotation(Vector3.up, ax)); _bat.SetActive(true);
                if (c < HbDrop) return;
                _hbBatDown = true; _hbBatP = rt.InverseTransformPoint(center); _hbBatAxis = rt.InverseTransformDirection(ax);
                _hbBatV = Vector3.ClampMagnitude(vel, 1.2f) * 0.6f; _hbBatT = 0f; return;
            }
            _bat.SetActive(true); _hbBatT += dt;
            _hbBatV.y -= 9.8f * dt; _hbBatP += _hbBatV * dt;
            var flat = new Vector3(_hbBatAxis.x, 0f, _hbBatAxis.z); if (flat.sqrMagnitude < 1e-3f) flat = new Vector3(-0.6f, 0f, -0.8f); flat.Normalize();
            float low = Mathf.Abs(_hbBatAxis.y) * half + 0.035f;
            _hbBatAxis = Vector3.RotateTowards(_hbBatAxis, flat, (_hbBatP.y < low + 0.02f ? 7f : 3.2f) * dt, 0f).normalized;
            low = Mathf.Abs(_hbBatAxis.y) * half + 0.035f;
            if (_hbBatP.y < low) { _hbBatP.y = low; _hbBatV.y = Mathf.Abs(_hbBatV.y) > 0.8f ? -_hbBatV.y * 0.22f : 0f; _hbBatV.x *= 0.7f; _hbBatV.z *= 0.7f; }
            _bat.transform.SetPositionAndRotation(rt.TransformPoint(_hbBatP), Quaternion.FromToRotation(Vector3.up, rt.TransformDirection(_hbBatAxis)));
        }

        /// <summary>球: 飛んでくる線を体の点へ寄せ、当たったら跳ね返って地面に落ちて転がる。</summary>
        private void HbBall(float dt)
        {
            if (_ball == null) return;
            if (_hbStage < 2)
            {
                if (_hbT <= 0f) return;
                float u = Mathf.Clamp01(_hbT / _hbHit);
                var p = BallPointAt(_hbT);
                _ball.transform.localPosition = p + (HbContact() - BallPointAt(_hbHit)) * (u * u * u); return;
            }
            _ball.transform.SetParent(_root.transform, true); _ball.SetActive(true);
            // 当たる点は**絵に出ているポーズ**の体から採る（骨を動かす前の姿勢から採ると、ポーズのコマが進んだぶん体からずれる）
            if (!_hbBallInit) { _hbBallInit = true; _hbBallP = HbContact(); }
            _hbBallV.y -= 9.8f * dt; _hbBallP += _hbBallV * dt;
            if (_hbBallP.y < 0.04f)
            {
                _hbBallP.y = 0.04f;
                if (Mathf.Abs(_hbBallV.y) > 0.5f) { _hbBallV.y = -_hbBallV.y * 0.38f; _hbBallV.x *= 0.75f; _hbBallV.z *= 0.75f; }
                else { _hbBallV.y = 0f; float k = Mathf.Exp(-1.8f * dt); _hbBallV.x *= k; _hbBallV.z *= k; }
            }
            _ball.transform.localPosition = _hbBallP;
        }

        // ── テスト・撮影用の窓 ─────────────────────────────────────

        internal bool HbRecordForTest;
        internal readonly List<HbSample> HbSamplesForTest = new();

        internal struct HbSample
        {
            public float Since, ClipTime;
            public Vector3 FootL, FootR, RawL, RawR, Hips, Ball;
            public int Stage;
        }

        private void HbRecord(float since)
        {
            HbSamplesForTest.Add(new HbSample
            {
                Since = since, ClipTime = _batter.Time, Stage = _hbStage,
                FootL = HbFoot(0), FootR = HbFoot(1), RawL = _hbRaw[0], RawR = _hbRaw[1],
                Hips = HbHips(_batter), Ball = _ball != null ? _ball.transform.localPosition : Vector3.zero,
            });
        }

        /// <summary>死球の収録（Type03/04・球審のタイム）が揃っているか（無い端末では場面が始まらない）。</summary>
        internal bool HbAssetsAvailableForTest => LoadClip(HbBackClipName) != null && LoadClip(HbLegClipName) != null && LoadClip(UmpireTimeClipName) != null;
        internal bool HbActiveForTest => _hbOn;
        internal int HbStageForTest => _hbOn ? _hbStage : -1;
        /// <summary>球を離してからの秒（場面の時計）。</summary>
        internal float HbTimeForTest => _hbT;
        internal float HbHitTimeForTest => _hbHit;
        internal float HbEndTimeForTest => _hbEnd;
        internal string HbPartForTest => _hbPart.ToString();
        internal Vector3 HbBatterHipsForTest => HbHips(_batter);
        internal float HbBatterRightEdgeForTest() => HbBatterRightEdge();

        /// <summary>打者の足（左・右）のステージローカル位置。</summary>
        internal (Vector3 Left, Vector3 Right) HbBatterFeetForTest() => (HbFoot(0), HbFoot(1));

        /// <summary>
        /// 球の表面から打者の体の表面までの距離[m]（負＝めり込み）。体は CPU スキニング（BakeMesh）した三角形で測る＝
        /// 骨の筒の近似でなく、絵に出ている体そのもの。頂点だけで測ると、粗いメッシュの面の真ん中が遠く出る。
        /// </summary>
        internal float HbBallToBodySurfaceForTest()
        {
            if (_ball == null || _batter?.Go == null) return float.NaN;
            var c = _ball.transform.position;
            float best = float.MaxValue;
            var tmp = new Mesh();
            var verts = new List<Vector3>(); var tris = new List<int>();
            foreach (var smr in _batter.Go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (!smr.gameObject.activeInHierarchy || smr.sharedMesh == null) continue;
                smr.BakeMesh(tmp);
                var m = smr.transform.localToWorldMatrix;
                tmp.GetVertices(verts); tris.Clear(); tmp.GetTriangles(tris, 0);
                for (int i = 0; i + 2 < tris.Count; i += 3)
                {
                    var a = m.MultiplyPoint3x4(verts[tris[i]]); var b = m.MultiplyPoint3x4(verts[tris[i + 1]]); var d = m.MultiplyPoint3x4(verts[tris[i + 2]]);
                    float q = (HbClosestOnTriangle(c, a, b, d) - c).sqrMagnitude;
                    if (q < best) best = q;
                }
            }
            Object.DestroyImmediate(tmp);
            return Mathf.Sqrt(best) - HbBallRadiusM;
        }

        /// <summary>点 p から三角形 abc への最近点（Ericson, Real-Time Collision Detection）。</summary>
        private static Vector3 HbClosestOnTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            var ab = b - a; var ac = c - a; var ap = p - a;
            float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0f && d2 <= 0f) return a;
            var bp = p - b; float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0f && d4 <= d3) return b;
            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0f && d1 >= 0f && d3 <= 0f) return a + ab * (d1 / (d1 - d3));
            var cp = p - c; float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0f && d5 <= d6) return c;
            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0f && d2 >= 0f && d6 <= 0f) return a + ac * (d2 / (d2 - d6));
            float va = d3 * d6 - d5 * d4;
            if (va <= 0f && d4 - d3 >= 0f && d5 - d6 >= 0f) return b + (c - b) * ((d4 - d3) / ((d4 - d3) + (d5 - d6)));
            float den = 1f / (va + vb + vc);
            return a + ab * (vb * den) + ac * (vc * den);
        }

        private Mesh _hbBake;
        private readonly List<Vector3> _hbVerts = new();
        private readonly List<int> _hbTris = new();

        /// <summary>
        /// 骨から見積もった当たる点を、絵に出ている体の表面（CPU スキニングした三角形）へ寄せる。球の中心は表面から外へ
        /// 球の半径ぶん（へこみ <see cref="HbDentM"/> を引く）。骨の線からの距離は部位・体格・服で違うので、
        /// 見積もりの数字でなく表面に合わせる。メッシュが引けないときは見積もりのまま。
        /// </summary>
        private Vector3 HbSnapToSurface(Vector3 estimateLocal)
        {
            if (_batter?.Go == null) return estimateLocal;
            var e = _root.transform.TransformPoint(estimateLocal);
            float best = float.MaxValue; var bestPt = e;
            _hbBake ??= new Mesh();
            foreach (var smr in _batter.Go.GetComponentsInChildren<SkinnedMeshRenderer>(false))
            {
                if (smr.sharedMesh == null) continue;
                smr.BakeMesh(_hbBake);
                var m = smr.transform.localToWorldMatrix;
                _hbBake.GetVertices(_hbVerts); _hbTris.Clear(); _hbBake.GetTriangles(_hbTris, 0);
                for (int i = 0; i + 2 < _hbTris.Count; i += 3)
                {
                    var q = HbClosestOnTriangle(e, m.MultiplyPoint3x4(_hbVerts[_hbTris[i]]), m.MultiplyPoint3x4(_hbVerts[_hbTris[i + 1]]), m.MultiplyPoint3x4(_hbVerts[_hbTris[i + 2]]));
                    float d = (q - e).sqrMagnitude;
                    if (d < best) { best = d; bestPt = q; }
                }
            }
            if (best == float.MaxValue) return estimateLocal;
            var n = e - bestPt;
            n = n.sqrMagnitude < 1e-8f ? _root.transform.forward : n.normalized;
            return _root.transform.InverseTransformPoint(bestPt + n * (HbBallRadiusM - HbDentM));
        }

        private const float HbDentM = 0.012f;

        private const float HbBallRadiusM = 0.037f;

        /// <summary>歩き出しの向き: 腰の動き（ステージローカル・水平）と、打者から一塁へ向かう向きのなす角[度]。</summary>
        internal static float HbAngleToFirstForTest(Vector3 walk, Vector3 batter)
        {
            float f = (float)KokoSim.Engine.Match.Field.FieldGeometry.StandardBaseDistanceM;
            var to = new Vector3(f * 0.70710678f - batter.x, 0f, f * 0.70710678f - batter.z); walk.y = 0f;
            return Vector3.Angle(walk, to);
        }

        /// <summary>バットの根元（ノブ側）から右手の握りまでの距離[m]。手にあれば小さい。</summary>
        internal float HbBatToHandForTest()
        {
            if (_bat == null || _batter?.Animator == null) return float.NaN;
            var rhT = _batter.Animator.GetBoneTransform(HumanBodyBones.RightHand);
            var fist = Fist(rhT, HumanBodyBones.RightMiddleProximal);
            var ax = _bat.transform.up; float half = _cal.BatLengthM * 0.5f;
            var a = _bat.transform.position - ax * half; var b = _bat.transform.position + ax * half;
            var ab = b - a; float t = Mathf.Clamp01(Vector3.Dot(fist - a, ab) / ab.sqrMagnitude);
            return Vector3.Distance(fist, a + ab * t);
        }

        /// <summary>打者の主な骨の位置（ステージローカル）。次の打者の最初の1コマが、ふだんの構えと同じかを比べる。</summary>
        internal Vector3[] HbBatterPoseForTest()
        {
            var bones = new[] { HumanBodyBones.Hips, HumanBodyBones.Chest, HumanBodyBones.Head, HumanBodyBones.LeftHand, HumanBodyBones.RightHand,
                HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot };
            var r = new Vector3[bones.Length + 1];
            for (int i = 0; i < bones.Length; i++) r[i] = _root.transform.InverseTransformPoint(_batter.Animator.GetBoneTransform(bones[i]).position);
            r[bones.Length] = _root.transform.InverseTransformPoint(_bat.transform.position);
            return r;
        }

        internal bool HbBallHeldForTest => _ballHeld;
        internal float PitcherTimeForTest => _pitcher != null ? _pitcher.Time : -1f;
        internal float PitcherSpeedForTest => _pitcher != null ? _pitcher.Speed : -1f;
        internal bool BatActiveForTest => _bat != null && _bat.activeSelf;

        /// <summary>撮影・ログ用の1行。</summary>
        internal string HbpDiagForCapture()
            => string.Format(CultureInfo.InvariantCulture, "hbp part={0} stage={1} t={2:F2} hit={3:F2} end={4:F2}", _hbPart, _hbStage, _hbT, _hbHit, _hbEnd);
    }
}
