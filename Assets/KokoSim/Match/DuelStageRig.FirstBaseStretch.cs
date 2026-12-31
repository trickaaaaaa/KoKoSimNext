using System.Collections.Generic;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 一塁手が送球を受ける絵。後ろ足（投げる手の側）をベースの縁に置いたまま送球の方へ伸びて捕り、捕った勢いで1歩寄って止まる。
    ///
    /// <para>旧はベースをまたいで立ち（近いほうの足でも縁から約12cm離れる）、捕った0.45秒後に投球前のしゃがんだ構えへ
    /// 1コマで戻って本塁を向いていた（1試合に約12回・オーナー指摘 2026-12-28）。</para>
    ///
    /// <para>捕った後は場面で分ける。ほかに走者がいない・3アウト目なら、手元のグラブを見て球を取り出しにいく。走者が残っていれば、
    /// 先頭の走者へ肩を向けて、すぐ投げられる形で止まる。</para>
    ///
    /// <para>engine の位置・時刻・判定には触れない（絵だけ）。捕ってから一塁手が投げる・動く場面は従来どおり。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>伸びて捕る収録。グラブの側の足を踏み出し、投げる手の側の足が後ろに残る＝一塁手の足の形。
        /// <c>1st_baseman_Catching</c> は踏み出す足が逆なので使わない。</summary>
        private const string StretchClip = "AA_Baseball_Defender_3rd_baseman_Catching";
        /// <summary>伸びた形から、後ろ足が前へ寄って体が起きる収録（伸びて捕る形がほぼ同じ）。続けて流すと投げる構えになる。</summary>
        private const string StretchRiseClip = "AA_Baseball_Defender_Catching_TypeL";
        /// <summary>片足に体重を乗せて立ち、手元のグラブを見て、投げる手を球へ持っていく収録。</summary>
        private const string StretchEaseClip = "AA_Baseball_Defender_Catched_Type04";

        // 収録の中の位置（アクターのローカル・右/前[m]。実測 2026-12-28）: 捕る瞬間のグラブと後ろ足のつま先、待つ構えのつま先
        private static readonly Vector2 StretchGlove = new Vector2(-0.631f, 0.307f), StretchToe = new Vector2(0.62f, -0.19f), StretchToeWaiting = new Vector2(0.44f, 0.07f);

        /// <summary>伸び切った形で止めておく秒。</summary>
        private const float StretchHoldSeconds = 0.10f;
        private const float StretchRiseClipT = 0.50f, StretchRiseFadeSeconds = 0.15f;
        /// <summary>捕った何秒後に、球を取り出す収録へ移るか（後ろ足が宙にある間につなぐ）。</summary>
        private const float StretchEaseAtSeconds = 0.30f;
        private const float StretchEaseClipT = 0.72f, StretchEaseFadeSeconds = 0.35f;
        /// <summary>送球へひねった体を、内野の側（走者がいれば走者の側）へ向け直すのにかける秒。</summary>
        private const float StretchTurnSeconds = 0.55f;
        /// <summary>伸びて届く高さ[m]。外れた送球（高い・ショートバウンド）は従来の収録で捕り、捕った後だけここの動きにする。</summary>
        private const float StretchLowM = 0.75f, StretchHighM = 1.40f;
        /// <summary>着いた直後に、足をベースの縁へ合わせる速さの下限[m/s]。着いてすぐ捕る場面では、捕る
        /// <see cref="StretchAlignByS"/> 秒前に合い切る速さまで上げる。</summary>
        private const float StretchAlignMps = 2.4f, StretchAlignByS = 0.12f;
        /// <summary>塁に着くのが捕る間際の場面で、着く位置のどれだけ手前[m]から後ろ足をベースへ合わせ始めるか。</summary>
        private const float StretchEarlyHoldM = 0.45f;
        /// <summary>足が合ったとみなすずれ[m]。以後は毎コマ、ずれをそのまま打ち消す。</summary>
        private const float StretchAlignedM = 0.02f;
        /// <summary>片足が浮いたとみなす、両足の高さの差[m]。</summary>
        private const float StretchFootLiftM = 0.015f;

        // 描かれている一塁ベース（tools/stadium-gen.py の BASE_XY・BASE_SZ）。見やすさのため実物（0.381m）より大きく、
        // 外側の辺が塁線に乗る＝中心は塁線の内側にある。engine の塁の位置（塁線の交点）とは違う
        private const float FirstBagLineXY = 19.4f, FirstBagHalfM = 0.28f;
        private static readonly Vector2 BagAlong = new Vector2(0.70710678f, 0.70710678f), BagInfield = new Vector2(-0.70710678f, 0.70710678f);
        private static readonly Vector2 FirstBagCenter = new Vector2(FirstBagLineXY, FirstBagLineXY) + BagInfield * FirstBagHalfM;
        /// <summary>つま先の骨から靴の側面まで[m]。</summary>
        private const float ShoeHalfWidthM = 0.05f;

#if UNITY_EDITOR
        private static bool FirstBaseStretchOff => DuelTuning.FirstBaseStretchOffForCapture;
#else
        private static bool FirstBaseStretchOff => false;
#endif

        private enum StretchStage { None, Waiting, Rising, Done }

        /// <summary>このプレーで一塁手が受ける送球（1プレーに1つ＝打者走者を取る送球）。</summary>
        private struct StretchPlan
        {
            public bool On;
            /// <summary>後ろ足をベースに置いて伸びるか（外れた送球では false＝捕った後の動きだけ替える）。</summary>
            public bool Lock;
            /// <summary>ほかに走者が残る＝捕った後、すぐ投げられる形で止まる。</summary>
            public bool Ready;
            public float LegFrom, Arrive, TCatch;
            /// <summary>後ろ足をベースへ合わせ始める時刻。ふだんは着いた時（<see cref="Arrive"/>）。</summary>
            public float HoldFrom;
            public float TurnTo;             // 捕った後の体の向き[度]（右投げ。左投げは MirrorSign 込みで計算済み）
            public Vector2 Toe;              // 後ろ足のつま先を置く点（ステージ XZ）
            public Vector2 WaitShift;        // 待つ構えで足がベースに着く、engine の位置からの寄せ
            public Vector2 Shift;            // いまの寄せ
            public bool Locked, Aligned, StanceLeft;
            public float HeldAt;             // 前に足を合わせた時刻
            public Vector2 StanceAt;
            public StretchStage Stage;
        }

        private StretchPlan _stretch;
        /// <summary>このプレーの前のアウト数（<see cref="SetFieldOutsBefore"/>）。</summary>
        private int _fieldOutsBefore;

        /// <summary>打球プレーの前のアウト数を渡す（<see cref="BeginFieldPlay"/> の前に呼ぶ）。3アウト目なら、捕った後は力を抜く。</summary>
        public void SetFieldOutsBefore(int outs) => _fieldOutsBefore = outs;

        private static float AzimuthDeg(Vector2 v) => Mathf.Atan2(v.x, v.y) * Mathf.Rad2Deg;

        private static Vector2 RotateYaw(float deg, Vector2 local)
        {
            float r = deg * Mathf.Deg2Rad, c = Mathf.Cos(r), s = Mathf.Sin(r);
            return new Vector2(local.x * c + local.y * s, -local.x * s + local.y * c);
        }

        /// <summary>一塁手が受ける送球なら、予定を伸びて捕る形へ替える。<paramref name="e"/> は組み終えた捕球の予定。</summary>
        private void PlanFirstBaseStretch(ref FieldCatchEvent e, PlaybackPlay play, EndpointBallSegment seg)
        {
            if (FirstBaseStretchOff || seg == null || seg.Kind != BallSegmentKind.Throw) return;
            if (e.Pos != FieldPosition.FirstBase || e.Kind != FieldCatchKind.Catch) return;
            // けん制・走者を刺す送球（タッチの芝居）は対象外＝打者走者が一塁へ走る場面だけ
            if (!BatterRunsToFirst(play)) return;
            // 捕った後に一塁手が投げる・動く場面は従来どおり
            foreach (var b in play.Ball)
                if (b is EndpointBallSegment nb && nb.T0 >= seg.T1 - 1e-3 && nb.FromRole == FieldPosition.FirstBase) return;
            float arrive = float.NegativeInfinity, legFrom = 0f;
            if (play.Moves != null && play.Moves.TryGetValue(e.Pos, out var legs) && legs != null)
                foreach (var m in legs)
                {
                    if (m.T0 >= seg.T1 - 1e-3) return;
                    if (m.T1 > arrive) { arrive = (float)m.T1; legFrom = (float)m.T0; }
                }

            double dur = seg.T1 - seg.T0;
            var f0 = seg.At(0);
            var f1 = seg.At(dur);
            var from = new Vector2((float)f0.X, (float)f0.Y);
            var end = new Vector2((float)f1.X, (float)f1.Y);
            float mirror = MirrorSign(FielderActor(e.Pos));
            var back = (from - end).normalized;

            var plan = new StretchPlan
            {
                On = true, LegFrom = legFrom, Arrive = arrive, HoldFrom = arrive, TCatch = e.TCatch, Stage = StretchStage.Waiting,
                Ready = LeadRunnerAfter(play, out var leadAt),
            };
            // 走者が残る: 投げる側と反対の肩を先頭の走者へ。残らない: 送球の来た方とマウンドの間
            plan.TurnTo = plan.Ready
                ? AzimuthDeg(leadAt - end) + 90f * mirror
                : Mathf.LerpAngle(AzimuthDeg(back), AzimuthDeg(new Vector2(0f, MoundDistance) - end), 0.5f);

            float h = seg.HasScatter ? (float)seg.ScatterArrivalHeightM : ThrowCatchHeightM;
            plan.Lock = !seg.ScatterIsShortHop && h >= StretchLowM && h <= StretchHighM && !float.IsNegativeInfinity(arrive);
            if (plan.Lock)
            {
                Vector2 M(Vector2 v) => new Vector2(v.x * mirror, v.y);
                // 足は内野側の縁に添える＝体が走者の通り道（塁線）の内側に残る
                plan.Toe = FirstBagCenter + BagInfield * (FirstBagHalfM + ShoeHalfWidthM)
                           + BagAlong * Mathf.Clamp(Vector2.Dot(back, BagAlong) * FirstBagHalfM, -0.12f, 0.12f);
                // つま先からグラブまでの長さで、球の線の上に捕る点を取る（球は曲げない）
                var reach = M(StretchGlove) - M(StretchToe);
                float len = reach.magnitude * 0.96f;   // 伸び切りちょうどは狙わない（腕に余裕を残す）
                var w = end - plan.Toe;
                float wb = Vector2.Dot(w, back);
                float s = -wb + Mathf.Sqrt(Mathf.Max(0f, wb * wb - w.sqrMagnitude + len * len));
                var p = end + back * s;
                float yaw = AzimuthDeg(p - plan.Toe) - AzimuthDeg(reach);
                var fp = PlaybackEvaluator.FielderAt(play, e.Pos, seg.T1).Pos;
                var at = new Vector2((float)fp.X, (float)fp.Y);

                e.Anchor = FieldCatchAnchorIndex(StretchClip);
                var an = AnchorOf(e.Kind, e.Anchor);
                e.TCatch = plan.TCatch = (float)(seg.T0 + dur * (1.0 - s / System.Math.Max(1e-3, (end - from).magnitude)));
                // 姿勢は 12fps なので1コマ早く伸び切らせる（体は足の固定で進むため、ちょうどだと捕る瞬間に腕が届かない）
                e.TStart = e.TCatch - an.Moment - 1f / PoseFps;
                e.ClipHead = 0f;
                e.LateClip = true;   // 待つ向きから伸びる向きへ、少しずつ回す
                e.ClipRate = 1f;
                e.Point = new Vector3(p.x, Mathf.Clamp(h, an.GloveY - CatchGloveDropMaxM, an.GloveY + CatchGloveRiseMaxM), p.y);
                // 捕る瞬間の体の位置（向きを決めるのに使う）。寄せそのものは足の固定が受け持つ
                e.BodyShift = plan.Toe - RotateYaw(yaw, M(StretchToe)) - at;
                plan.WaitShift = plan.Toe - RotateYaw(AzimuthDeg(from - plan.Toe), M(StretchToeWaiting)) - at;
                // 塁へ走り込みながら伸び始める（バントで前へ出てから戻る一塁手）: 着くのを待つと捕るまで0.1秒しかなく、伸びるぶんの
                // 約85cm を1コマで動かしていた（issue #3536）。塁のすぐ手前から足を合わせ、体は収録の踏み出しどおりに進める
                if (e.TStart < arrive)
                    for (float t = Mathf.Max(legFrom, e.TStart); t < arrive; t += 1f / PoseFps)
                    {
                        var p0 = PlaybackEvaluator.FielderAt(play, e.Pos, t).Pos;
                        if ((new Vector2((float)p0.X, (float)p0.Y) - at).magnitude > StretchEarlyHoldM) continue;
                        plan.HoldFrom = t;
                        break;
                    }
            }
            e.Stretch = true;
            e.StretchLock = plan.Lock;
            _stretch = plan;
        }

        private static bool BatterRunsToFirst(PlaybackPlay play)
        {
            if (play.Runners == null) return false;
            foreach (var r in play.Runners)
                if (IsBatterArrivingAtFirst(r)) return true;
            return false;
        }

        /// <summary>プレーの後、塁に残る先頭の走者（打者走者を除く）。3アウト目・走者なしなら false。</summary>
        private bool LeadRunnerAfter(PlaybackPlay play, out Vector2 at)
        {
            at = default;
            int outs = _fieldOutsBefore;
            float best = -1f;
            foreach (var r in play.Runners)
            {
                if (r.Segs.Count == 0) continue;
                // 打者走者は一塁を駆け抜ける区間が後ろに付く＝アウトは最後の区間とは限らない
                bool outed = false;
                foreach (var s in r.Segs) outed |= s.OutAtEnd;
                if (outed) { outs++; continue; }
                var last = r.Segs[r.Segs.Count - 1];
                if (IsBatterRunner(r)) continue;
                var p = new Vector2((float)last.To.X, (float)last.To.Y);
                if (p.magnitude < 3f) continue;                         // 生還した
                float order = p.x < -1f ? 3f : p.y > 30f ? 2f : 1f;     // 三塁 > 二塁 > 一塁
                if (order > best) { best = order; at = p; }
            }
            return best > 0f && outs < 3;
        }

        private static bool IsBatterRunner(PlaybackRunner r) => r.Label.StartsWith("打", System.StringComparison.Ordinal);

        /// <summary>一塁手を置く直前に足す寄せ（<see cref="PlaceFielder"/> からだけ呼ぶ）。</summary>
        private Vector2 StretchShiftNow(Actor a)
        {
            if (!_stretch.On || !_stretch.Lock || _fieldPlay == null || !ReferenceEquals(FielderActor(FieldPosition.FirstBase), a)) return Vector2.zero;
            if (_stretch.Locked) return _stretch.Shift;
            // ベースへ走る区間に混ぜる＝着いてから足を置き直さない
            return _stretch.WaitShift * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(_stretch.LegFrom, _stretch.Arrive, _fieldT));
        }

        /// <summary>
        /// 足を地面に固定し、体のほうを動かす（毎コマ呼ぶ。同じ姿勢で2度呼んでも動かない）。
        /// 捕るまではベースの縁の後ろ足、捕った後は着いている方の足。
        /// </summary>
        private void HoldStretchFoot()
        {
            if (!_stretch.On || !_stretch.Lock || _fieldPlay == null || _fieldT < _stretch.HoldFrom) return;
            var a = FielderActor(FieldPosition.FirstBase);
            if (a?.Animator == null) return;
            if (!_stretch.Locked) { _stretch.Shift = StretchShiftNow(a); _stretch.Locked = true; _stretch.HeldAt = _fieldT; }
            Vector3 P(HumanBodyBones b) => _root.transform.InverseTransformPoint(a.Animator.GetBoneTransform(b).position);
            var right = P(HumanBodyBones.RightToes);
            var left = P(HumanBodyBones.LeftToes);
            Vector2 d;
            if (_fieldT <= _stretch.TCatch + StretchHoldSeconds)
            {
                d = _stretch.Toe - new Vector2(right.x, right.z);
                if (!_stretch.Aligned)
                {
                    if (d.magnitude <= StretchAlignedM) _stretch.Aligned = true;
                    else
                    {
                        float remain = Mathf.Max(0.02f, _stretch.TCatch - StretchAlignByS - _stretch.HeldAt);
                        float speed = Mathf.Max(StretchAlignMps, d.magnitude / remain);
                        d = Vector2.ClampMagnitude(d, speed * Mathf.Max(0f, _fieldT - _stretch.HeldAt));
                    }
                }
                _stretch.StanceLeft = false;
                _stretch.StanceAt = new Vector2(right.x, right.z) + d;
            }
            else
            {
                bool stanceLeft = _stretch.StanceLeft ? left.y < right.y + StretchFootLiftM : left.y < right.y - StretchFootLiftM;
                var foot = stanceLeft ? new Vector2(left.x, left.z) : new Vector2(right.x, right.z);
                if (stanceLeft != _stretch.StanceLeft) { _stretch.StanceLeft = stanceLeft; _stretch.StanceAt = foot; }
                d = _stretch.StanceAt - foot;
            }
            _stretch.HeldAt = _fieldT;
            if (d.sqrMagnitude < 1e-8f) return;
            _stretch.Shift += d;
            var move = new Vector3(d.x * MirrorSign(a), 0f, d.y);
            a.Go.transform.localPosition += move;
            a.BasePos += move;
        }

        /// <summary>捕った後の動き（体を起こす→止まる）を時刻どおりに流す。</summary>
        private void StepStretchAfterCatch(FieldCatchEvent e, float t)
        {
            var a = FielderActor(e.Pos);
            if (a == null) return;
            float since = t - e.TCatch;
            if (_stretch.Stage == StretchStage.Waiting)
            {
                // 外れた送球は、その収録の捕った形を見せ終えてから
                if (since < (_stretch.Lock ? StretchHoldSeconds : CatchHoldSeconds - 1f / PoseFps)) return;
                TurnAfterStretch(e.Pos);
                if (_stretch.Lock) PlayStretch(a, StretchRiseClip, StretchRiseClipT, StretchRiseFadeSeconds, 0f);
                else if (_stretch.Ready) PlayStretch(a, StretchRiseClip, StretchReadyClipT, StretchEaseFadeSeconds, 0f);
                else PlayStretch(a, StretchEaseClip, StretchEaseClipT, StretchEaseFadeSeconds, 0f);
                // 走者が残る場面は、起き上がる収録を最後まで流す＝球を胸に収めて足を開いた、投げられる形で止まる
                _stretch.Stage = _stretch.Lock && !_stretch.Ready ? StretchStage.Rising : StretchStage.Done;
            }
            else if (_stretch.Stage == StretchStage.Rising && since >= StretchEaseAtSeconds)
            {
                PlayStretch(a, StretchEaseClip, StretchEaseClipT, StretchEaseFadeSeconds, 1f);
                _stretch.Stage = StretchStage.Done;
            }
        }

        /// <summary>起き上がる収録のうち、投げられる形になっている時刻（外れた送球を捕った後に、そこへ直接つなぐ）。</summary>
        private const float StretchReadyClipT = 1.20f;

        private static void PlayStretch(Actor a, string name, float at, float fade, float fromSpeed)
        {
            var clip = LoadClip(name);
            if (clip == null) return;
            CrossfadeActorToClip(a, clip, at, clip.length - 1e-3f, fade, fromSpeed);
            a.Speed = 1f;
            a.HoldSeconds = float.MaxValue;   // 流し終えたら最後の形で止まる（投球前の構えへ戻らない）
        }

        private void TurnAfterStretch(FieldPosition pos)
        {
            if (!_loco.TryGetValue(pos, out var st)) return;
            st.ThrowYawTo = _stretch.TurnTo;
            st.ThrowYawRate = Mathf.Abs(Mathf.DeltaAngle(st.Yaw, _stretch.TurnTo)) / StretchTurnSeconds;
            _loco[pos] = st;
        }

        /// <summary>描かれている一塁ベースの縁までの水平距離[m]（上に乗っていれば 0）。</summary>
        internal static float DistanceToFirstBag(Vector2 p)
        {
            var d = p - FirstBagCenter;
            return new Vector2(Mathf.Max(0f, Mathf.Abs(Vector2.Dot(d, BagAlong)) - FirstBagHalfM),
                               Mathf.Max(0f, Mathf.Abs(Vector2.Dot(d, BagInfield)) - FirstBagHalfM)).magnitude;
        }

        /// <summary>検査・撮影用: 一塁手の受けの予定と、いまの姿勢。</summary>
        internal struct StretchPose
        {
            public bool On, Lock, Ready;
            public float Arrive, TCatch;
            public float BackFootToBagM;   // 後ろ足（投げる手の側）のつま先とベースの縁
            public float HipsM;            // 腰の高さ
            public Vector2 Body;
            public float YawDeg;
            public string Clip;
        }

        internal StretchPose FirstBaseStretchForTest()
        {
            var r = new StretchPose { On = _stretch.On, Lock = _stretch.Lock, Ready = _stretch.Ready, Arrive = _stretch.Arrive, TCatch = _stretch.TCatch };
            var a = FielderActor(FieldPosition.FirstBase);
            if (a?.Animator == null) return r;
            var toe = _root.transform.InverseTransformPoint(a.Animator.GetBoneTransform(HumanBodyBones.RightToes).position);
            var body = StagePos(a);
            r.BackFootToBagM = DistanceToFirstBag(new Vector2(toe.x, toe.z));
            r.HipsM = _root.transform.InverseTransformPoint(a.Animator.GetBoneTransform(HumanBodyBones.Hips).position).y;
            r.Body = new Vector2(body.x, body.z);
            r.YawDeg = _loco.TryGetValue(FieldPosition.FirstBase, out var st) ? st.Yaw : 0f;
            r.Clip = a.Clip != null ? a.Clip.name : "";
            return r;
        }

        /// <summary>撮影レシピの probes 用。</summary>
        public string FirstBaseStretchDiagForCapture()
        {
            var p = FirstBaseStretchForTest();
            return !p.On ? "-" : System.FormattableString.Invariant(
                $"着く={p.Arrive:F2} 捕る={p.TCatch:F2} 足を置く={p.Lock} 走者が残る={p.Ready} 後ろ足とベース={p.BackFootToBagM:F2}m 腰={p.HipsM:F2}m 体=({p.Body.x:F2},{p.Body.y:F2}) 向き={p.YawDeg:F0} {p.Clip.Replace("AA_Baseball_", "")}");
        }
    }
}
