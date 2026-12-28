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
        private float _hbBatT;
        private bool _hbBallInit;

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
        /// <summary>体の向きを一塁へ寄せる速さ[1/秒]（歩き出しの窓の中で効く）。</summary>
        private const float HbFaceRate = 4f;
        /// <summary>一塁ベースのステージ座標（x=一塁側・z=マウンド側）。</summary>
        private static readonly Vector2 HbFirstBase = new((float)KokoSim.Engine.Match.Field.FieldDiagramGeometry.First.X, (float)KokoSim.Engine.Match.Field.FieldDiagramGeometry.First.Y);
        private const float HbFootShare = 0.4f;      // 両足の寄せ: 右足（軸足）寄りの割合
        private const float HbFootFadeM = 0.25f;     // 足が地面を離れて動いた距離がこれに達したら差を消し切る
        private const float HbApologyAt = 1.15f;     // 投手が帽子へ手をやり始める（当たってから）

        // ── 開始・終了 ──────────────────────────────────────────────

        /// <summary>1球ぶんの死球の場面を予約する（<see cref="ScheduleReactions"/> から。flight＝球の到達）。</summary>
        private bool HbBegin(float flight, float plateY)
        {
            // 収録が揃わない環境（購入モーションの無い端末）は何もせず、呼び元が従来の1本へ落とす
            if (LoadClip(HbBackClipName) == null || LoadClip(HbLegClipName) == null || LoadClip(UmpireTimeClipName) == null) return false;
            _hbPart = plateY >= HbArmMinY ? HbPart.Arm : plateY >= HbBackMinY ? HbPart.Back : HbPart.Leg;
            _hbOn = true; _hbT = 0f; _hbHit = flight; _hbStage = 0;
            _hbUmp = _hbBatHand = _hbBatDown = _hbHitSoundDone = false;
            _hbBatT = 0f;
            _hbEnd = flight + (HbClipEnd - HbMoment) / HbAfterSpeed;
            _pitcher.EndAt = _pitcher.Clip.length - 0.02f;
            PendingResultHoldSeconds = _hbEnd - flight;
            // 足上げ・スイングの予約は、避ける動作と二重にならないよう捨てる
            _batterPreLoaded = false; _swingCountdown = -1f; _preLoadCountdown = -1f; _batTrailSwing = false;
            return true;
        }

        /// <summary>場面を終える（次の打席・中断・場面の差し替え）。球・バット・投手の打ち切りを元へ戻す。</summary>
        private void HbStop()
        {
            if (!_hbOn) return;
            bool ballMoved = _hbStage >= 2;
            _hbOn = false;
            _hbBlends.Clear();
            if (_pitcher != null) _pitcher.EndAt = _pitcher.DefaultEndAt;
            if (_bat != null) _bat.SetActive(true);   // 手放したバットは次の AlignBat が手元へ戻す
            if (ballMoved) HoldBallInHand();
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
            var b = new HbBlend { A = a, Dur = blend, Bones = new Transform[(int)HumanBodyBones.LastBone], Rot = new Quaternion[(int)HumanBodyBones.LastBone] };
            for (int i = 0; i < b.Bones.Length; i++)
            {
                b.Bones[i] = a.Animator.GetBoneTransform((HumanBodyBones)i);
                if (b.Bones[i] != null) b.Rot[i] = b.Bones[i].localRotation;
            }
            b.HipP = HbHips(a); b.HipR = Quaternion.Inverse(_root.transform.rotation) * b.Bones[0].rotation;
            _hbBlends.RemoveAll(x => x.A == a);
            var bp = a.BasePos; a.BasePos = basePos;
            SetActorClip(a, clip, seek, 0f); a.EndAt = clip.length - 0.02f; a.Speed = speed; a.Holding = false; a.HoldRemaining = 0f;
            a.BasePos = bp;
            if (a == _pitcher) GroundFix(a);
            _hbBlends.Add(b); HbApplyBlend(b);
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
            HbAlignTurnForTest = turn;
            var r = _hbFootFrom[1] - HbFoot(1); var l = _hbFootFrom[0] - HbFoot(0); r.y = l.y = 0f;
            var shift = Vector3.Lerp(r, l, HbFootShare);
            g.position += _root.transform.TransformVector(shift); GroundFix(_batter);
            for (int k = 0; k < 2; k++)
            {
                var now = HbFoot(k);
                _hbFootGap[k] = _hbFootFrom[k] - now; _hbFootPrev[k] = now; _hbRaw[k] = now; _hbFootLeft[k] = 1f;
            }
            if (b != null) { b.T = keep; HbApplyBlend(b); }
            _hbHipsPrev = HbHips(_batter);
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

        /// <summary>打者が向いている向き（ステージローカル・水平・単位）。左右の太ももの線から採る。</summary>
        private Vector3 HbFacing()
        {
            var an = _batter.Animator;
            var r = _root.transform.InverseTransformPoint(an.GetBoneTransform(HumanBodyBones.RightUpperLeg).position)
                  - _root.transform.InverseTransformPoint(an.GetBoneTransform(HumanBodyBones.LeftUpperLeg).position);
            return new Vector3(-r.z, 0f, r.x).normalized;
        }

        /// <summary>打者の腰から一塁へ向かう向き（ステージローカル・水平・単位）。</summary>
        private Vector3 HbToFirst()
        {
            var h = HbHips(_batter);
            return new Vector3(HbFirstBase.x - h.x, 0f, HbFirstBase.y - h.z).normalized;
        }

        private Vector3 _hbHipsPrev;

        /// <summary>歩いた分の動きを一塁へ向ける（収録の歩きは向きが一塁を指さない）。ポーズを書き直したコマごとに、足を測る前に。</summary>
        private void HbRedirectWalk()
        {
            var now = HbHips(_batter);
            float w = _hbStage == 2 && !HbDbgNoRedirect ? HbWalkWeight() : 0f;
            if (w > 0f)
            {
                var d = new Vector3(now.x - _hbHipsPrev.x, 0f, now.z - _hbHipsPrev.z);
                var want = Vector3.Lerp(d, HbToFirst() * d.magnitude, w);
                _batter.Go.transform.position += _root.transform.TransformVector(want - d);
                now = HbHips(_batter);
            }
            _hbHipsPrev = now;
        }

        private static float Ssr(float a, float b, float t) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, t));

        /// <summary>球が当たる体の点（stage-local）。投手側の表面。</summary>
        private Vector3 HbContact()
        {
            var an = _batter.Animator;
            Vector3 P(HumanBodyBones b) => _root.transform.InverseTransformPoint(an.GetBoneTransform(b).position);
            if (_hbPart == HbPart.Arm) return Vector3.Lerp(P(HumanBodyBones.LeftUpperArm), P(HumanBodyBones.LeftLowerArm), 0.45f) + new Vector3(0f, 0f, 0.07f);
            if (_hbPart == HbPart.Leg) return Vector3.Lerp(P(HumanBodyBones.LeftLowerLeg), P(HumanBodyBones.LeftFoot), 0.35f) + new Vector3(0f, 0f, 0.07f);
            return Vector3.Lerp(P(HumanBodyBones.Hips), P(HumanBodyBones.Chest), 0.75f) + new Vector3(0f, 0f, 0.13f);
        }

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
            // 歩き出す向きを一塁へ。体の向きを一塁へ寄せ続ける（歩いている間の位置は HbAfter が一塁へ向ける）
            if (_hbStage == 2)
            {
                float w = HbWalkWeight();
                if (w > 0f && !HbDbgNoYaw)
                {
                    float alpha = Vector3.SignedAngle(HbFacing(), HbToFirst(), Vector3.up) * w * (1f - Mathf.Exp(-HbFaceRate * dt));
                    float beta = _batter.Mirrored ? -alpha : alpha;   // 鏡映の親の中ではヨーの向きが逆
                    var g = _batter.Go.transform;
                    var piv = g.parent.InverseTransformPoint(_batter.Animator.GetBoneTransform(HumanBodyBones.Hips).position); piv.y = 0f;
                    var q = Quaternion.Euler(0f, beta, 0f); var lp = g.localPosition; var off = lp - piv; off.y = 0f; var r = piv + q * off; r.y = lp.y;
                    g.localPosition = r; g.localRotation = q * g.localRotation;
                }
            }
            // 次のセットへ飛ばず、立ったまま見守る
            if (_pitcher.Clip == _pitchClip && _pitcher.Time > 5.85f) _pitcher.Speed = 0f;
        }

        // ── 毎コマ: 骨を動かした後（ポーズを書き直したコマだけ） ─────

        private void HbAfter(bool stepped, float dt)
        {
            if (!_hbOn) return;
            float since = _hbT - _hbHit;
            bool batterPosed = stepped && _batter.PoseAdvanced && _hbStage >= 1;
            if (batterPosed) { HbRedirectWalk(); GroundFix(_batter); for (int k = 0; k < 2; k++) _hbRaw[k] = HbFoot(k); }
            if (stepped) foreach (var b in _hbBlends) if (b.A.PoseAdvanced) HbApplyBlend(b);
            if (batterPosed) HbFeetFix();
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

        internal float HbAlignTurnForTest;
        internal bool HbRecordForTest;
        internal static bool HbDbgNoYaw, HbDbgNoRedirect;
        internal readonly List<HbSample> HbSamplesForTest = new();

        internal struct HbSample
        {
            public float Since, ClipTime;
            public Vector3 FootL, FootR, RawL, RawR, Hips, Ball;
            public int Stage;
            public float GoYaw, HipLineYaw;
        }

        private void HbRecord(float since)
        {
            HbSamplesForTest.Add(new HbSample
            {
                Since = since, ClipTime = _batter.Time, Stage = _hbStage,
                FootL = HbFoot(0), FootR = HbFoot(1), RawL = _hbRaw[0], RawR = _hbRaw[1],
                Hips = HbHips(_batter), Ball = _ball != null ? _ball.transform.localPosition : Vector3.zero,
                GoYaw = _batter.Go.transform.localEulerAngles.y,
                HipLineYaw = Mathf.Atan2((HbFoot(1) - HbFoot(0)).x, (HbFoot(1) - HbFoot(0)).z) * Mathf.Rad2Deg,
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

        /// <summary>打者の足（左・右）のステージローカル位置。</summary>
        internal (Vector3 Left, Vector3 Right) HbBatterFeetForTest() => (HbFoot(0), HbFoot(1));

        /// <summary>
        /// 球の表面から打者の体の表面までの距離[m]（負＝めり込み）。体は蒸し焼き（BakeMesh）したスキンメッシュの
        /// 頂点で測る＝骨の筒の近似でなく、絵に出ている体そのもの。球の半径は <see cref="HbBallRadiusM"/>。
        /// </summary>
        internal float HbBallToBodySurfaceForTest()
        {
            if (_ball == null || _batter?.Go == null) return float.NaN;
            var c = _ball.transform.position;
            float best = float.MaxValue;
            var tmp = new Mesh();
            foreach (var smr in _batter.Go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (!smr.gameObject.activeInHierarchy || smr.sharedMesh == null) continue;
                smr.BakeMesh(tmp);
                var m = smr.transform.localToWorldMatrix;
                foreach (var v in tmp.vertices)
                {
                    float d = (m.MultiplyPoint3x4(v) - c).sqrMagnitude;
                    if (d < best) best = d;
                }
            }
            Object.DestroyImmediate(tmp);
            return Mathf.Sqrt(best) - HbBallRadiusM;
        }

        private const float HbBallRadiusM = 0.037f;

        internal string HbDumpForTest()
        {
            var an = _batter.Animator; string P(HumanBodyBones b) { var v = _root.transform.InverseTransformPoint(an.GetBoneTransform(b).position); return $"({v.x:F2},{v.y:F2},{v.z:F2})"; }
            var bp = _ball.transform.localPosition;
            var c = _ball.transform.position; float best = float.MaxValue; Vector3 bv = Vector3.zero; var tmp = new Mesh();
            foreach (var smr in _batter.Go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            { if (!smr.gameObject.activeInHierarchy || smr.sharedMesh == null) continue; smr.BakeMesh(tmp); var m = smr.transform.localToWorldMatrix;
              foreach (var v in tmp.vertices) { var w = m.MultiplyPoint3x4(v); float d = (w - c).sqrMagnitude; if (d < best) { best = d; bv = _root.transform.InverseTransformPoint(w); } } }
            Object.DestroyImmediate(tmp);
            return $"part={_hbPart} mirrored={_batter.Mirrored} ball=({bp.x:F2},{bp.y:F2},{bp.z:F2}) hips={P(HumanBodyBones.Hips)} chest={P(HumanBodyBones.Chest)} LUA={P(HumanBodyBones.LeftUpperArm)} LLA={P(HumanBodyBones.LeftLowerArm)} LUL={P(HumanBodyBones.LeftUpperLeg)} LLL={P(HumanBodyBones.LeftLowerLeg)} LF={P(HumanBodyBones.LeftFoot)} RLL={P(HumanBodyBones.RightLowerLeg)} RF={P(HumanBodyBones.RightFoot)} nearestVertex=({bv.x:F2},{bv.y:F2},{bv.z:F2}) dist={Mathf.Sqrt(best):F3}";
        }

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

        internal bool HbBallHeldForTest => _ballHeld;
        internal float PitcherTimeForTest => _pitcher != null ? _pitcher.Time : -1f;
        internal float PitcherSpeedForTest => _pitcher != null ? _pitcher.Speed : -1f;
        internal bool BatActiveForTest => _bat != null && _bat.activeSelf;

        /// <summary>撮影・ログ用の1行。</summary>
        internal string HbpDiagForCapture()
            => string.Format(CultureInfo.InvariantCulture, "hbp part={0} stage={1} t={2:F2} hit={3:F2} end={4:F2}", _hbPart, _hbStage, _hbT, _hbHit, _hbEnd);
    }
}
