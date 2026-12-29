using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline.Playback;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 落下点に入って待ち、上から降ってくるフライを頭の上で両手で捕る。
    ///
    /// <para>旧は空中の球をどれも「高さ1.40m」で選んでいたので、待って捕るフライは毎回、横へ踏み込んで片腕を伸ばす
    /// 収録（<c>Catching_TypeL</c>＝ライナーの形）になっていた。ここは<b>球の落ちてくる角度</b>で分け、急に落ちてくる球だけ
    /// 頭上で待つ収録にする。走りながら捕る球・浅い球（ライナー）は従来の選び方のまま。</para>
    ///
    /// <para>頭の上で捕る球は、落下点の手前（本塁側）でグラブの高さを通る（降下角30度なら約2.8m手前）。球は曲げず、
    /// <b>体の側</b>を球の通り道の真下へ置く。寄せは落下点へ走る区間に混ぜる＝待っている間に体が滑らない。
    /// engine の位置・時刻・判定には触れない（絵だけ）。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>立って見上げ、両手を頭の上に構えて待ち、捕って胸へ下ろす収録（購入パックの捕手のフライ。頭のしゃがみは使わない）。</summary>
        private const string UnderFlyClip = "AA_Baseball_Catcher_Catching_Fly_Ball";

        // 収録の中の時刻（実測 2026-12-28・0.05s刻み）。両手が上がり始める 0.75s・上がり切る 1.60s・
        // グラブに球の重みが掛かって右手が添う 3.05s・胸へ下ろし始める 3.40s
        private const float UnderFlyRaiseFromClipT = 0.75f, UnderFlyRaisedClipT = 1.60f, UnderFlyMoment = 3.05f;

        /// <summary>捕る何秒前に、手を上げ切った所から捕る直前へつなぐか。収録は両手を上げたまま約1.5秒待つので、待ちを縮める。</summary>
        private const float UnderFlySettleSeconds = 0.35f;
        /// <summary>落下点に着く何秒前から手を上げ始めるか。</summary>
        private const float UnderFlyRaiseBeforeArriveSeconds = 0.20f;
        /// <summary>収録を流し始めるのは捕る何秒前か（下限・上限）。上限は手を上げる区間を全部使う長さ。</summary>
        private const float UnderFlyLeadMin = 0.55f, UnderFlyLeadMax = UnderFlyRaisedClipT - UnderFlyRaiseFromClipT + UnderFlySettleSeconds;
        /// <summary>これより短い先行では手を上げる区間を挟まず、上げ切った形へ直接つなぐ（つなぎが2つ重なると姿勢が跳ぶ）。</summary>
        private const float UnderFlyRaiseLeadMin = 0.80f;
        /// <summary>走り・待機から収録へ／上げ切った所から捕る直前へ／捕った形から送球へ、のつなぎ[s]。</summary>
        private const float UnderFlyFadeSeconds = 0.30f, UnderFlySettleFadeSeconds = 0.20f, UnderFlyThrowFadeSeconds = 0.30f;

        /// <summary>体を寄せる速さの上限[m/s]。走る区間が短いときは早めに寄せ始める。</summary>
        private const float UnderFlyShiftMaxMps = 1.5f;
        /// <summary>寄せた体を engine の位置へ戻すのにかける時間[s]（次に動き出すとき）。</summary>
        private const float UnderFlyShiftOutSeconds = 0.8f;

#if UNITY_EDITOR
        private static bool UnderFlyOff => DuelTuning.UnderFlyOffForCapture;
#else
        private static bool UnderFlyOff => false;
#endif

        /// <summary>落下点で待つ飛球の予定（<see cref="FieldCatchEvent"/> の一部）。</summary>
        private struct UnderFlyPlan
        {
            public bool On;
            public float ShiftFrom, ShiftFull;   // 体を寄せ始める／寄せ切る時刻
            public float ShiftOutFrom;           // 次に engine が動かし始める時刻（無ければ正の無限大＝寄せたまま）
            public float SettleAt;               // 手を上げ切った所から捕る直前へつなぐ時刻
            public bool Settled;
        }

        /// <summary>時刻 <paramref name="tLocal"/> の球が落ちてくる角度[度]（水平＝0・真下＝90）。</summary>
        internal static float DescentDeg(PlaybackBallSegment seg, double tLocal)
        {
            var a = seg.At(System.Math.Max(0.0, tLocal - 0.1));
            var b = seg.At(tLocal);
            double run = System.Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
            return (float)(System.Math.Atan2(a.H - b.H, run) * Mathf.Rad2Deg);
        }

        /// <summary>この飛球を頭の上で待って捕るか（純関数・乱数なし）。</summary>
        private static bool PicksUnderFly(CatchApproach approach, PlaybackBallSegment seg, double tLocal)
            => !UnderFlyOff && approach == CatchApproach.Still && DescentDeg(seg, tLocal) >= DuelTuning.UnderFlyMinDescentDeg;

        /// <summary>
        /// 落ちてくる球がグラブの高さを通る時刻。<see cref="AerialGloveCrossLocalT"/> と違い、水平に離れても遡る
        /// （体の側を球の下へ寄せるので、球を放物線から外さずに済む）。
        /// </summary>
        private static double UnderFlyCrossLocalT(PlaybackBallSegment seg, double gloveY, double endLocal)
        {
            double t = endLocal;
            while (t > 0.0 && seg.At(t).H < gloveY) t -= 0.005;
            return System.Math.Max(0.0, t);
        }

        /// <summary>胸を球の来る方へ向けて立ったとき、グラブが捕球点の真下に来るための体の寄せ（ステージ XZ）。</summary>
        private static Vector2 UnderFlyBodyShift(Vector2 catchPoint, PlaybackVec fielder, Vector2 ballDir, FieldCatchAnchor an, float mirror)
        {
            // 収録の胸の向きは捕る瞬間に +Z から0度（実測）＝体の向きがそのまま球の来る方
            float yaw = Mathf.Atan2(-ballDir.x, -ballDir.y);
            float gx = an.GloveX * mirror, gz = an.GloveZ;
            float c = Mathf.Cos(yaw), s = Mathf.Sin(yaw);
            var glove = new Vector2(gx * c + gz * s, -gx * s + gz * c);
            return catchPoint - new Vector2((float)fielder.X, (float)fielder.Y) - glove;
        }

        /// <summary>予定に、体を寄せる区間と収録の頭出しを入れる。</summary>
        private static void PlanUnderFly(ref FieldCatchEvent e, PlaybackPlay play, bool called)
        {
            float tc = e.TCatch, arrive = float.NegativeInfinity, legFrom = 0f, next = float.PositiveInfinity;
            if (play.Moves != null && play.Moves.TryGetValue(e.Pos, out var legs) && legs != null)
                foreach (var m in legs)
                {
                    // 落下点へ入る移動は、球が落ちる時刻（捕る瞬間の少し後）までに終わるもののうち最後
                    if (m.T0 < tc && m.T1 > arrive) { arrive = (float)m.T1; legFrom = (float)m.T0; }
                    if (m.T0 >= tc && m.T0 < next) next = (float)m.T0;
                }

            float wait = float.IsNegativeInfinity(arrive) ? UnderFlyLeadMax : tc - arrive + UnderFlyRaiseBeforeArriveSeconds;
            // 声をかける野手は、着いたらこの収録で立って見上げて待つ（両手を上げたまま待つ約1.5秒を全部使う。その間の腕は PoseFlyCall が広げる）
            float lead = Mathf.Clamp(wait, UnderFlyLeadMin, called ? UnderFlyMoment - UnderFlyRaiseFromClipT : UnderFlyLeadMax);
            bool raise = !called && lead >= UnderFlyRaiseLeadMin;
            e.TStart = tc - lead;
            e.ClipHead = raise ? UnderFlyRaisedClipT - (lead - UnderFlySettleSeconds) : UnderFlyMoment - lead;
            e.LateClip = true;
            e.ClipRate = 1f;

            // 一歩も動かない野手は、手を上げ始めるまでに歩いて入る
            float full = float.IsNegativeInfinity(arrive) ? e.TStart : Mathf.Min(arrive, tc - 1f / PoseFps);
            // なめらかに寄せる（smoothstep）ので、最大の速さは平均の1.5倍
            float need = 1.5f * e.BodyShift.magnitude / UnderFlyShiftMaxMps;
            float from = float.IsNegativeInfinity(arrive) ? full - need : Mathf.Min(legFrom, full - need);
            e.UnderFly = new UnderFlyPlan
            {
                On = true,
                ShiftFrom = Mathf.Max(0f, from),
                ShiftFull = Mathf.Max(0.01f, full),
                ShiftOutFrom = next,
                SettleAt = raise ? tc - UnderFlySettleSeconds : float.PositiveInfinity,
            };
        }

        /// <summary>落下点で待つ飛球の、いまの体の寄せの割合（0〜1）。</summary>
        private float UnderFlyShiftWeight(FieldCatchEvent e, float t)
        {
            var u = e.UnderFly;
            if (t < u.ShiftFull) return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(u.ShiftFrom, u.ShiftFull, t));
            // 捕った後はその場に居続ける。次に動き出すとき（落とした球を拾いに行く・持って歩く）に engine の位置へ戻す
            float outFrom = u.ShiftOutFrom;
            foreach (var th in _throwEvents)
                if (th.From == e.Pos && th.TFire >= e.TCatch - 1e-3f && th.TFire < outFrom) outFrom = Mathf.Max(outFrom, th.TRelease);
            return t < outFrom ? 1f : 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(outFrom, outFrom + UnderFlyShiftOutSeconds, t));
        }

        /// <summary>
        /// 落下点で待つ飛球の体の寄せの速さ（ステージ XZ[m/s]）。走りの段はこれを足した速さで選ぶ＝寄せるぶんも足で運ぶ。
        /// </summary>
        private Vector2 UnderFlyShiftVelocity(FieldPosition pos, float ta, float tb)
        {
            var v = Vector2.zero;
            foreach (var e in _catchEvents)
                if (e.UnderFly.On && e.Pos == pos)
                    v += e.BodyShift * (UnderFlyShiftWeight(e, tb) - UnderFlyShiftWeight(e, ta));
            return v / Mathf.Max(1e-4f, tb - ta);
        }

        /// <summary>手を上げ切った所から、捕る直前の形へつなぐ（同じ収録の中の飛び。両手を上げたまま待つ区間を縮める）。</summary>
        private void SettleUnderFly(ref FieldCatchEvent e, float t)
        {
            e.UnderFly.Settled = true;
            var a = FielderActor(e.Pos);
            var clip = LoadClip(UnderFlyClip);
            if (a == null || clip == null || a.Clip != clip) return;   // 途中で別の芝居に替わっていたら何もしない
            CrossfadeActorToClip(a, clip, UnderFlyMoment - (e.TCatch - t), 0f, UnderFlySettleFadeSeconds, 1f, sameClip: true);
            a.Speed = 1f;
            a.HoldSeconds = CatchHoldSeconds;
        }

        /// <summary>捕った後、収録（胸へ下ろして楽に立つ）を流しておく終わりの時刻。次の動き出しが先ならそこまで。</summary>
        private static float UnderFlyCatchUntil(FieldCatchEvent e, AnimationClip clip)
            => e.Kind == FieldCatchKind.Drop
                ? e.TCatch + CatchHoldSeconds   // 落とした野手は、球を拾いに走る
                : Mathf.Max(e.TCatch + CatchHoldSeconds, Mathf.Min(e.TCatch + clip.length - UnderFlyMoment, e.UnderFly.ShiftOutFrom));

        /// <summary>落下点で待って捕った飛球を、いま手にしている野手か（送球へのつなぎと、的への向き直りをゆっくりにする）。</summary>
        private bool HoldsUnderFly(FieldPosition pos, float t)
        {
            foreach (var e in _catchEvents)
                if (e.UnderFly.On && e.Kind == FieldCatchKind.Catch && e.Pos == pos && t >= e.TCatch - 1e-3f && t < e.TCatch + 2f) return true;
            return false;
        }

        /// <summary>頭上の捕球から送球の収録へのつなぎ[s]。すぐ投げるときは、離す瞬間の前半までに移り切る。</summary>
        private static float UnderFlyThrowFade(float t, float release) => Mathf.Min(UnderFlyThrowFadeSeconds, Mathf.Max(0f, release - t) * 0.5f);

        /// <summary>検査用: 落下点で待つ飛球の予定（野手・収録を流し始める時刻・捕る時刻・寄せ切る時刻・寄せる量・捕球点・芝居の種類）。</summary>
        internal (FieldPosition Pos, float TStart, float TCatch, float ShiftFull, Vector2 Shift, Vector3 Point, string Kind)[] UnderFlyPlanForTest()
        {
            var r = new System.Collections.Generic.List<(FieldPosition, float, float, float, Vector2, Vector3, string)>();
            foreach (var e in _catchEvents)
                if (e.UnderFly.On) r.Add((e.Pos, e.TStart, e.TCatch, e.UnderFly.ShiftFull, e.BodyShift, e.Point, e.Kind.ToString()));
            return r.ToArray();
        }

        /// <summary>検査用: その野手のグラブの手・投げる手・頭の位置（足元からの相対・stage の向き。右手系の x＝一塁側）。</summary>
        internal (Vector3 Glove, Vector3 Throw, Vector3 Head) FielderHandsForTest(FieldPosition pos)
        {
            var a = FielderActor(pos);
            if (a?.Animator == null) return default;
            Vector3 At(HumanBodyBones b) => _root.transform.InverseTransformPoint(a.Animator.GetBoneTransform(b).position)
                                            - new Vector3(StagePos(a).x, 0f, StagePos(a).z);
            return (At(HumanBodyBones.LeftHand), At(HumanBodyBones.RightHand), At(HumanBodyBones.Head));
        }

        /// <summary>撮影レシピの probes 用: 落下点で待つ飛球の予定。</summary>
        public string UnderFlyDiagForCapture()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var p in UnderFlyPlanForTest())
                sb.Append(System.FormattableString.Invariant(
                    $"{p.Pos}:{p.Kind} 始め={p.TStart:F2} 捕る={p.TCatch:F2} 寄せ切る={p.ShiftFull:F2} 寄せ={p.Shift.magnitude:F2}m "));
            return sb.Length == 0 ? "-" : sb.ToString();
        }
    }
}
