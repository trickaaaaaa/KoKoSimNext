using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 外野からの送球を中継する内野手が、投げる先へグラブ側の肩を向けた半身で受けて、そのまま投げる（issue #3642・design-18 §4.5-61）。
    ///
    /// <para>球はほぼ真後ろから来て、捕ってから0.5〜0.9秒で前へ投げる。以前は塁の送球と同じ「しゃがんで片手を伸ばす」収録で受けていたので、
    /// グラブを球へ向けると投げる肩が的を向き、捕ってから半周以上回っていた。</para>
    ///
    /// <para>受ける形は、投げる収録の出だし（両手を胸の前で合わせて立つ）をそのまま使う＝捕ったあと姿勢を変えずに投げる動きへ入れる。
    /// グラブは腕だけで球へ運び、体の向きは戻さない。捕る時刻・投げる時刻・球の道筋・立つ場所は engine のまま。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>受けた後に投げる収録（<see cref="StepThrowAnchor"/>）と同じ。</summary>
        private const string RelayClip = "AA_Baseball_Defender_Pass_the_ball_type03";
        /// <summary>構えて待つ間の、収録の中の時刻[秒]（両手を胸で合わせ、足を開いて立っている所）。待つ間はここをゆっくり進む。</summary>
        private const float RelayHold = 0.47f, RelayMoment = 0.50f;
        /// <summary>受けてから軸足を踏むまでの下限[秒]と、軸足を踏んでから離すまでの速回しの上限。これより短い中継は、ふつうの送球で投げる。</summary>
        private const float RelayPlantMinSeconds = 0.15f, RelayStepMaxRate = 1.6f;
        /// <summary>球が着く何秒前から構えるか。中継の位置に着いたらすぐ構え、長くてもこの秒まで。</summary>
        private const float RelayReadyMaxSeconds = 1.20f;
        /// <summary>受ける瞬間に、球の来る方から投げる先へ体を回しておく角度の上限[度]。これより回すと、グラブの腕が胸の前を越えられない。</summary>
        private const float RelayTurnMaxDeg = 70f;
        /// <summary>球の来る方と投げる先がこれより開いているときだけ[度]（横へ投げる中継は、今の捕り方のほうが早い）。</summary>
        private const float RelayBehindDeg = 110f;
        /// <summary>球が着く何秒前までに立ち止まっているか。走りながら受けるときは今の捕り方。</summary>
        private const float RelaySettledSeconds = 0.30f;
        /// <summary>受けてからこれより長く持つプレーは対象外[秒]（投げる先を探している間で、中継ではない）。</summary>
        private const float RelayThrowWithinSeconds = 1.8f;
        /// <summary>構えてから半身へ向き終えるまでの秒と、球が着く何秒前までに必ず向き終えるか。</summary>
        private const float RelayTurnSeconds = 0.40f, RelayFacedBeforeSeconds = 0.10f;
        /// <summary>顔: 捕ってから投げる先へ移し終えるまでの秒と、投げる何秒前から収録の顔へ返すか。</summary>
        private const float RelayLookSeconds = 0.25f, RelayLookBackSeconds = 0.15f;

        /// <summary>半身のまま腕だけで受けられる逸れの上限[m]（上下・左右）。これより逸れた送球とワンバウンドは、今の捕り方（掬う・伸び上がる・横へ寄る）。</summary>
        private const float RelayReachUpDownM = 0.45f, RelayReachSideM = 0.50f;

        /// <summary>受けた形から投げる構えへ: 腕と上体をつなぐ秒と、体を回す速さの上限[度/秒]（ふつうの送球は720度/秒で閉じる）。</summary>
        private const float RelayToThrowBlendSec = 0.20f, RelayToWindupDegPerSec = 240f;

        /// <summary>受けた形から投げる形へつなぐ秒。軸足を踏むまで（<paramref name="untilPlant"/>）につなぎ終える＝踏んだ足を滑らせない。</summary>
        private static float RelayBlendSeconds(float untilPlant) => Mathf.Clamp(untilPlant, 0.10f, RelayToThrowBlendSec);

        /// <summary>半身で受けて、いま投げ始めた野手（姿勢のつなぎを1回だけ頼む）。</summary>
        private FieldPosition? _relayToThrow;

        /// <summary>見比べ・検査用: 半身で受けるのを切る。</summary>
        internal static bool RelayHalfTurnOff;

        private static int RelayAnchor => System.Array.FindIndex(FieldCatchAnchors, x => x.Approach == CatchApproach.Relay);

        /// <summary>半身で受ける高さ[m]。逸れの付いた送球は、来た高さ。</summary>
        private static float RelayCatchHeight(EndpointBallSegment eb) => eb.HasScatter ? (float)eb.ScatterArrivalHeightM : ThrowCatchHeightM;

        /// <summary>
        /// この送球を受ける野手が、半身で受ける中継か。<paramref name="yawDeg"/>＝受けるときの体の向き[度]。
        /// 塁で受ける送球・逸れた送球・受けて投げない送球は対象外。
        /// </summary>
        private bool IsRelayCatch(PlaybackPlay play, PlaybackBallSegment seg, FieldPosition who, float tc, out float yawDeg)
        {
            yawDeg = 0f;
            if (IsPivotCatch(who, tc)) { yawDeg = _pivot.YawDeg; return true; }   // 併殺で二塁に入った野手（立つ場所と向きは PivotPath で決めてある）
            if (RelayHalfTurnOff || seg is not EndpointBallSegment eb || !string.IsNullOrEmpty(eb.ToBase)) return false;
            if (seg.FromRole is not { } from || !IsOutfield(from) || IsOutfield(who)) return false;
            if (ScatteredBeyondArms(eb)) return false;
            var next = NextThrowBy(play, who, tc);
            if (next == null || next.T0 - tc > RelayThrowWithinSeconds || ArriveBefore(play, who, tc) > tc - RelaySettledSeconds) return false;
            float ball = BackAzimuth(seg), target = TargetAzimuth(next);
            if (Mathf.Abs(Mathf.DeltaAngle(ball, target)) < RelayBehindDeg) return false;
            // グラブ側の肩が投げる先を向く体の向き＝右投げは的の右へ90度、左投げは左へ90度
            float side = target + 90f * MirrorSign(FielderActor(who));
            yawDeg = ball + Mathf.Clamp(Mathf.DeltaAngle(ball, side), -RelayTurnMaxDeg, RelayTurnMaxDeg);
            return true;
        }

        /// <summary>半身で受けたあと、まだ投げ終えていない野手か。</summary>
        private bool AfterRelayCatch(FieldPosition who, float t)
        {
            foreach (var e in _catchEvents)
                if (e.Relay && e.Pos == who && t >= e.TCatch - 1e-3f && t < e.HoldUntil + 1e-3f) return true;
            return false;
        }

        /// <summary>半身で受けて、投げる構えへ体を回している間か（的へ開き始めたら、ふつうの送球と同じ速さで開く）。</summary>
        private bool RelayClosing(FieldPosition who, float t)
        {
            if (!AfterRelayCatch(who, t)) return false;
            foreach (var e in _throwEvents)
                if (e.From == who && e.Fired && t < e.TRelease) return t < e.TRelease - e.Anchor.OpenSeconds - 1f / PoseFps;
            return false;
        }

        /// <summary>
        /// 半身で受けた中継が投げる予定。6-6-3 と同じく、収録に入っている体の回転と足の運びのまま投げる＝軸足を地面に置いて体を真横にし、反対の足を
        /// 投げる先へ踏み出し、腰から回って離す（オーナー指摘 2027-01-02「体の軸が投げる方向と合っていない・無理やり合わせているように見える」。
        /// ふつうの内野の送球は、足を横へ開いたまま体だけを外から的へ回している）。捕る・離す時刻は engine のまま。
        /// </summary>
        private StepThrowPlan PlanRelayThrow(ref PlaybackPlay play)
        {
            if (play?.Ball == null) return default;
            foreach (var s in play.Ball)
            {
                if (!IsThrowSegment(s) || s is not EndpointBallSegment || s.ToRole is not { } who || !IsRelayCatch(play, s, who, (float)s.T1, out _)) continue;
                EndpointBallSegment thr = null;
                foreach (var n in play.Ball) if (n is EndpointBallSegment e && IsThrowSegment(n) && n.FromRole == who && n.T0 >= s.T1 - 1e-3 && (thr == null || n.T0 < thr.T0)) thr = e;
                float window = (float)(thr.T0 - s.T1), stride = StepReleaseT - StepPlantT, plant = Mathf.Clamp(window - stride, RelayPlantMinSeconds, StepLeadSeconds);
                if (window - plant < stride / RelayStepMaxRate && !IsPivotCatch(who, (float)s.T1)) return default;
                // 長く持つ中継は、投げる直前まで構えて待つ（踏んでから離すまでは収録の速さ）
                var p = new StepThrowPlan { On = true, Relay = true, Who = who, TCatch = (float)s.T1, TRelease = (float)thr.T0 };
                p.TStep = p.TRelease - Mathf.Min(stride, window - plant);
                p.Rate = stride / (p.TRelease - p.TStep);
                p.TStart = p.TStep - StepPlantT / p.Rate;
                p.TFire = Mathf.Max(p.TStep - StepLeadSeconds, p.TCatch + 1f / PoseFps);
                var end = thr.At(thr.T1 - thr.T0); var at = PlaybackEvaluator.FielderAt(play, who, p.TStep).Pos; var stand = new Vector2((float)at.X, (float)at.Y);
                p.Target = new Vector3((float)end.X, ThrowCatchHeightM, (float)end.Y);
                p.ThrowDir = (new Vector2(p.Target.x, p.Target.z) - stand).normalized;
                p.TargetYaw = AzimuthDeg(p.ThrowDir);
                float mir = ThrowsLeftNow(who) ? -1f : 1f;
                p.Toe = stand + RotateYaw(StepYawAt(p, StepPlantT, mir), new Vector2(StepToeLocal.x * mir, StepToeLocal.y));   // いま立っている所に軸足を置く
                if (IsPivotCatch(who, p.TCatch))
                {
                    // 走ってきた勢いを軸足で止め、反対の足を一塁へ踏み出して投げる（DuelStageRig.PivotCatch.cs・PivotSnap.cs）。体の位置は腰の通り道で決める
                    p.Snap = true; p.TFire = p.TCatch + 1f / PoseFps; p.TStep = p.TCatch; p.TStart = p.TCatch - 1f; p.Toe = _pivot.Plant;
                    p.Rate = (StepReleaseT - PsClipWhip) / PsWhipSeconds;
                }
                // 送球の出発点だけ、絵の投げる位置（踏み出した先）へ移す。時刻は engine のまま
                var release = p.Toe + p.ThrowDir * StepReleaseAheadM;
                var ball = new System.Collections.Generic.List<PlaybackBallSegment>(play.Ball);
                ball[ball.IndexOf(thr)] = thr.WithStart(new TimelinePoint(release.x, release.y));
                play = play with { Ball = ball };
                return p;
            }
            return default;
        }

        /// <summary>球が着く何秒前に構えるか＝中継の位置に着いた時（長くても <see cref="RelayReadyMaxSeconds"/>）。</summary>
        private float RelayReadySeconds(PlaybackPlay play, FieldPosition who, float tc) => IsPivotCatch(who, tc) ? PivotReadySeconds : Mathf.Min(RelayReadyMaxSeconds, tc - ArriveBefore(play, who, tc));

        /// <summary>半身へ向き終えるまでの秒。</summary>
        private static float RelayTurnBy(float untilCatch) => Mathf.Max(1f / PoseFps, Mathf.Min(RelayTurnSeconds, untilCatch - RelayFacedBeforeSeconds));

        /// <summary>検査用: 胸の向き[度]（左右の肩を結ぶ線の正面。左投げは鏡写しなので逆）と、グラブの中心（ステージの座標）。</summary>
        internal float FielderChestYawForTest(FieldPosition pos)
        {
            var a = FielderActor(pos); var d = a.Animator.GetBoneTransform(HumanBodyBones.LeftUpperArm).position - a.Animator.GetBoneTransform(HumanBodyBones.RightUpperArm).position;
            return Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg + 90f * MirrorSign(a);
        }
        internal Vector3 GloveCenterForTest(FieldPosition pos) => _root.transform.InverseTransformPoint(DuelCatcherPose.MittCenter(FielderActor(pos).Animator));

        /// <summary>検査用: 半身で受ける予定（野手・球が着く時刻・構え始める時刻）。</summary>
        internal (FieldPosition Pos, float TCatch, float TStart)[] RelayCatchesForTest()
        {
            var list = new System.Collections.Generic.List<(FieldPosition, float, float)>();
            foreach (var e in _catchEvents) if (e.Relay) list.Add((e.Pos, e.TCatch, e.TStart));
            return list.ToArray();
        }

        /// <summary>
        /// 構えている間は顔で球を追い、捕ったら投げる先を見る。体は半身のまま。姿勢を書き直したコマだけ呼ぶ（<see cref="FixFielderCatchPose"/> の後）。
        /// </summary>
        private void PoseRelayCatch(float t)
        {
            foreach (var e in _catchEvents)
            {
                if (!e.Relay || !e.Fired) continue;
                float release = float.PositiveInfinity; var target = Vector3.zero;
                foreach (var th in _throwEvents)
                    if (th.From == e.Pos && th.TRelease > e.TCatch && th.TRelease < release) { release = th.TRelease; target = th.SegEnd; }
                if (_stepThrow.On && _stepThrow.Relay && _stepThrow.Who == e.Pos) release = _stepThrow.TStep;   // 軸足を踏んだ後の顔は、投げる動きの側が持つ
                if (t >= release) continue;
                var a = FielderActor(e.Pos);
                if (a?.Animator == null || !a.PoseAdvanced) continue;
                float w = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(e.TStart, e.TStart + RelayTurnSeconds, t)) * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(release - RelayLookBackSeconds, release, t)));
                if (w <= 0f) continue;
                var ball = PlaybackEvaluator.BallAt(_fieldPlay, Mathf.Min(t, e.TCatch));
                var at = ball is { } b ? new Vector3((float)b.X, Mathf.Max((float)b.H, 1f), (float)b.Y) : e.Point;
                float u = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(e.TCatch, e.TCatch + RelayLookSeconds, t));
                // 左投げは体ごと鏡写し＝鏡を外した空間で首を回す
                var node = a.Mirrored ? a.MirrorNode : null; var plain = Matrix4x4.identity; var scale = Vector3.one;
                if (node != null) { var seen = node.localToWorldMatrix; scale = node.localScale; node.localScale = Vector3.one; plain = node.localToWorldMatrix * seen.inverse; }
                try
                {
                    var head = a.Animator.GetBoneTransform(HumanBodyBones.Head).position;
                    Vector3 To(Vector3 stage) => (plain.MultiplyPoint3x4(_root.transform.TransformPoint(stage)) - head).normalized;
                    TurnHeadTo(a, Vector3.Slerp(To(at), To(new Vector3(target.x, ThrowCatchHeightM, target.z)), u), w);
                }
                finally { if (node != null) node.localScale = scale; }
            }
        }
    }
}
