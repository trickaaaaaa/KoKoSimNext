using System.Collections.Generic;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 本塁のクロスプレーの捕手（issue #3555）。送球へ正対して捕り、走って戻り、捕手のタッチの収録（しゃがんだ形から左へ倒れ込んで
    /// グラブを地面に伸ばす）で触り、アウトなら立ち上がって球を高く見せる。捕る少し前からタッチの後まで、捕手の収録・位置・向きを
    /// ここだけで決める（<see cref="StepHomeTag"/>）。捕る時刻・タッチの時刻・球の道は engine のまま。
    ///
    /// <para>以前は、グラブだけを球へ向けていたので一塁側へそれると背中を向けて捕り、内野手の滑り込み捕球の体を借りて触っていた。
    /// 二塁・三塁の盗塁で、捕手の送球を受ける野手も同じ動きをする（issue #3617）。走者と送球の来る向きの関係は本塁と同じなので、塁を原点に回した
    /// 座標（走者は (-1,+1) の側から来る）で組み、置くときだけステージの座標へ戻す（<see cref="HomeTagTrack.World"/>）。
    ///
    /// 本塁を低い角度のアップで見せると崩れて見えた（オーナー指摘 2026-12-31「なんで正対して捕球しないのか」「足が崩れてる」「肘が変」）。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>捕手のタッチの収録。触る瞬間の秒・その瞬間のグラブの位置（収録の頭の立ち位置から 右/前[m]）・球を見せ終える秒。</summary>
        private const string HtClip = "AA_Baseball_Catcher_Tag_Out";
        private const float HtTouchOut = 0.60f, HtTouchSafe = 0.55f, HtShowEnd = 2.0f;
        private static readonly Vector2 HtGloveOut = new(-1.08f, 0.47f), HtGloveSafe = new(-0.97f, 0.53f);
        /// <summary>収録の体の進み方（秒, 右, 前, 向き[度]）。その場で流す代わりに、立ち位置をこの通りに動かす（グラブが地面で滑らない）。実測 2026-12-31。</summary>
        private static readonly Vector4[] HtRoot =
        {
            new(0.20f, -0.046f, -0.036f, 5f), new(0.30f, -0.133f, -0.036f, 6f), new(0.35f, -0.191f, -0.028f, 7f), new(0.40f, -0.256f, -0.015f, 10f),
            new(0.45f, -0.325f, 0.003f, 14f), new(0.50f, -0.393f, 0.023f, 17f), new(0.55f, -0.454f, 0.044f, 16f), new(0.60f, -0.503f, 0.062f, 10f),
            new(0.65f, -0.541f, 0.075f, 0f), new(0.70f, -0.568f, 0.087f, -10f), new(0.75f, -0.586f, 0.097f, -17f), new(0.80f, -0.596f, 0.106f, -20f),
            new(0.90f, -0.596f, 0.120f, -18f), new(1.00f, -0.576f, 0.126f, -14f), new(1.10f, -0.540f, 0.123f, -13f), new(1.20f, -0.483f, 0.124f, -14f),
            new(1.30f, -0.418f, 0.129f, -13f), new(1.40f, -0.358f, 0.134f, -12f), new(1.50f, -0.314f, 0.130f, -13f), new(1.60f, -0.284f, 0.112f, -16f),
            new(1.70f, -0.264f, 0.083f, -18f), new(1.80f, -0.251f, 0.042f, -18f), new(1.90f, -0.240f, -0.006f, -18f), new(2.00f, -0.230f, -0.051f, -17f),
        };
        /// <summary>
        /// 三塁側で捕ったときは、走者がすぐ前を通る。本塁へ戻らず、捕ったその場から走者の足へグラブを下ろす（オーナー指摘 2026-12-31
        /// 「そのまま下にタッチすればいい」）。野手のタッチの収録（<see cref="DefenderTagOut"/>）で腰を落とし、グラブは走者へ寄せる。
        /// 球を捕る点を送球の来る方へ出す量[m]・腰を落としたまま手を伸ばして届く距離[m]・触ったあとの速さ・流し終える秒。
        /// </summary>
        private const float HtFrontAheadM = 0.5f, HtFrontReachM = 0.62f, HtFrontAfterRate = 0.6f, HtFrontEnd = 1.75f;
        /// <summary>同・触ってよい走者の体の範囲（本塁の中心から三塁線の側へ[m]。アウトは滑ってくる足〜腰、セーフは着いた走者の足〜胸）と、その高さ[m]。</summary>
        private const float HtFrontOutFromM = 0.50f, HtFrontOutToM = 1.15f, HtFrontOutH = 0.32f, HtFrontSafeFromM = -0.45f, HtFrontSafeToM = 0.40f, HtFrontSafeH = 0.42f;
        /// <summary>同・盗塁で触ってよい範囲（塁の中心から走者の来る側へ[m]。滑ってくる足先〜すね。アウトは足がまだ手前にある）と、手を伸ばして届く距離[m]。
        /// 走者の体に寄りすぎると、受け手の体が走者に重なって見える。HtStealBackOffM＝セーフのあと、起き上がりながら塁から下がる量[m]。</summary>
        private const float HtStealBackOffM = 0.35f, HtStealOutFromM = 0.35f, HtStealOutToM = 0.55f, HtStealSafeFromM = 0.15f, HtStealSafeToM = 0.40f, HtStealReachM = 0.78f;
        /// <summary>同・真下より少しだけ本塁寄りに触る量[m]（走者は本塁へ流れている）。</summary>
        private const float HtFrontInsideM = 0.15f;
        /// <summary>同・走者のほうへ向く角度の範囲[度]と、左へ倒れ込んでセーフのときに触るすねの位置[m]。</summary>
        private const float HtFrontYawMin = -30f, HtFrontYawMax = 60f, HtSafeShinM = 0.25f;
        /// <summary>捕る構えに入る秒（捕る何秒前か）・その前に捕る場所へ着いておく秒・捕った形を見せる秒。</summary>
        private const float HtCatchLead = 0.40f, HtArriveLead = 0.30f, HtCatchShow = 0.03f;
        /// <summary>倒れ込みにかける秒の下限と上限、収録を速めてよい倍率の上限。</summary>
        private const float HtLungeMin = 0.14f, HtLungeMax = 0.30f, HtRateMax = 1.5f;
        /// <summary>走って戻るのに要る距離[m]と秒の下限（これより短ければ、その場から倒れ込む）。</summary>
        private const float HtRunMinM = 0.6f, HtRunMinSeconds = 0.12f;
        /// <summary>タッチのときに体を向けてよい範囲[度]（グラウンドの正面から、三塁側が負）。</summary>
        private const float HtYawMin = -35f, HtYawMax = 60f;
        /// <summary>捕る立ち位置が本塁の中心からグラブの側へこれ[m]より外れていたら、正面へ下ろすタッチにする。</summary>
        private const float HtFrontSideM = 0.35f;
        /// <summary>アウトのとき、グラブが触る所へ先に着いて待っている秒。触ったあと受け持つ秒。</summary>
        private const float HtGloveFirst = 0.06f, HtHoldOut = 2.2f, HtHoldSafe = 1.1f, HtHoldCatch = 0.5f;

        /// <summary>触ったあと投げるとき、投げ始めるまで見せる秒・投げ始めてから離すまでの下限の秒・それまでに収録を進めておく秒（片ひざで起きた形）。</summary>
        private const float HtTurnToThrow = 0.22f, HtBeforeThrow = 0.62f, HtThrowMin = 0.50f, HtRisenClip = 1.38f;

        private sealed class HomeTagTrack
        {
            public FieldPosition Who; public float Mirror;
            public bool Home = true; public Vector2 Bag; public float Turn;   // 本塁か・塁の位置・座標を回す角度[度]（本塁は0）
            public Vector2 World(Vector2 p) => Bag + HtTurn(p, Turn);
            public Vector2 Local(Vector2 p) => HtTurn(p - Bag, -Turn);
            public float TCatch, TIn, TArrive, TRun, TLunge, TTouch, TEnd;   // TArrive＝捕る立ち位置に着く
            public int Anchor; public Vector3 Glove;                    // 捕る収録と、捕る瞬間のグラブの場所
            public Vector2 C, R, L, Back; public float CatchYaw, RunYaw, Yaw; // 捕る立ち位置・走り終わり・倒れ込みの基準（収録の頭の立ち位置）・球の来る向き
            public bool Tag, Out, Run, Front, CloseUp; public float Head, Rate, After = 1f, VEnd, Touch, RunnerT1, TagSeconds, SpareShown;   // CloseUp＝アップで見せる（際どいプレーだけ）
            public Vector3 Reach; public float ThrowYaw = float.NaN, TThrow; public FieldThrowEvent Throw; // グラブを寄せる先（正面へ下ろすとき）・触ったあと投げる向きと投げ始め
            public int Phase = -1; public float YawIn = float.NaN;
            public bool HasLast, HasLeft; public Vector2 Last, Left;    // 最後に置いた所と、受け持ちを終えたときの engine の位置との差
        }
        private HomeTagTrack _ht;

        private static Vector2 HtTurn(Vector2 v, float yawDeg)
        {
            float a = yawDeg * Mathf.Deg2Rad, c = Mathf.Cos(a), s = Mathf.Sin(a);
            return new Vector2(v.x * c + v.y * s, -v.x * s + v.y * c);
        }

        private static Vector3 HtRootAt(float clip) => HtRootAt(HtRoot, clip);

        private static Vector3 HtRootAt(Vector4[] root, float clip)
        {
            if (clip <= root[0].x) return new Vector3(root[0].y, root[0].z, root[0].w);
            for (int i = 1; i < root.Length; i++)
                if (clip <= root[i].x)
                {
                    float k = Mathf.InverseLerp(root[i - 1].x, root[i].x, clip); var v = Vector4.Lerp(root[i - 1], root[i], k);
                    return new Vector3(v.y, v.z, v.w);
                }
            var e = root[root.Length - 1]; return new Vector3(e.y, e.z, e.w);
        }

        /// <summary>
        /// 本塁へのタッチの送球を受ける捕手の道を、送球へ正対して捕れる立ち位置へ差し替える（捕る時刻は変えない）。捕ったあとの動きは
        /// <see cref="StepHomeTag"/> が決めるので外す。対象でなければ <paramref name="play"/> をそのまま返す。
        /// </summary>
        private PlaybackPlay HomeTagPath(PlaybackPlay play)
        {
            _ht = null; if (play.Ball == null || LoadClip(HtClip) == null) return play;
            EndpointBallSegment thr = null; foreach (var b in play.Ball) if (b is EndpointBallSegment { Kind: BallSegmentKind.Throw, TagSeconds: not null } e) thr = e;
            if (thr?.ToRole is not { } who) return play;
            bool home = who == FieldPosition.Catcher; var frame = new HomeTagTrack { Who = who, Home = home };
            if (!home)
            {
                // 盗塁の塁: 滑り込む走者の来る側から、座標の向きを決める
                PlaybackRun slide = null; foreach (var r in play.Runners) foreach (var s in r.Segs) if (s.Slide) slide = s;
                if (slide == null) return play;
                var side = StealSide(slide); frame.Bag = new Vector2((float)slide.To.X, (float)slide.To.Y); frame.Turn = Mathf.Atan2(side.x, side.y) * Mathf.Rad2Deg + 45f;
            }
            float tc = (float)thr.T1, mir = ThrowsLeftNow(who) ? -1f : 1f; var end = thr.At(thr.T1 - thr.T0); var from = thr.At(0.0);
            var ball = frame.Local(new Vector2((float)end.X, (float)end.Y)); var back = frame.Local(new Vector2((float)from.X, (float)from.Y)) - ball; if (back.magnitude < 3f) return play;
            float yaw = Mathf.Atan2(back.x, back.y) * Mathf.Rad2Deg, h = ThrowCatchHeightM;
            if (thr.HasScatter && (thr.ScatterIsShortHop || Mathf.Abs((float)thr.ScatterVerticalM) >= ThrowScatterHeightPickM)) h = (float)thr.ScatterArrivalHeightM;
            // グラブの側へそれた球は腕を横へ伸ばし、反対側は体ごと正面へ回り込む
            float gloveSide = HtTurn(ball, -yaw).x * -mir; string want = h < 0.65f ? "TypeF" : h > 1.5f ? "TypeU" : gloveSide > OffLineCatchM ? "TypeL" : "TypeR";
            int anchor = System.Array.FindIndex(FieldCatchAnchors, x => x.Clip.EndsWith("Catching_" + want)); if (anchor < 0) return play;
            if (want == "TypeL") ball += back.normalized * HtFrontAheadM;   // 走者の通り道のそばで捕る
            var an = FieldCatchAnchors[anchor]; var c = ball - HtTurn(new Vector2(an.GloveX * mir, an.GloveZ), yaw);
            _ht = new HomeTagTrack
            {
                Who = who, Home = home, Bag = frame.Bag, Turn = frame.Turn, Mirror = mir, TagSeconds = (float)thr.TagSeconds.Value, TCatch = tc, TIn = tc - Mathf.Min(HtCatchLead, an.Moment), Anchor = anchor, C = c, R = c, L = c, Back = back.normalized, CatchYaw = yaw,
                Glove = new Vector3(ball.x, Mathf.Clamp(h, an.GloveY - CatchGloveDropMaxM, an.GloveY + CatchGloveRiseMaxM), ball.y), TRun = tc + HtCatchShow, TLunge = float.PositiveInfinity, TTouch = float.PositiveInfinity, TEnd = tc + HtHoldCatch,
            };
            var legs = new List<PlaybackMove>(); float arrive = tc - HtArriveLead, free = 0f;
            if (play.Moves != null && play.Moves.TryGetValue(who, out var old) && old != null) foreach (var m in old) if (m.T0 < thr.T0 - 1e-3) { legs.Add(m); free = Mathf.Max(free, (float)m.T1); }
            float dist = (frame.Local(SlFielderAt(play with { Moves = WithMoves(play, who, legs) }, who, Mathf.Max(free, (float)thr.T0))) - c).magnitude;
            float go = Mathf.Max(free, Mathf.Min((float)thr.T0 + 0.2f, arrive - dist / 4.5f)); arrive = Mathf.Max(arrive, Mathf.Min(go + 0.15f, tc - 0.05f));
            var cw = frame.World(c); legs.Add(new PlaybackMove(Mathf.Min(go, arrive - 0.05f), arrive, new PlaybackVec(cw.x, cw.y))); _ht.TArrive = arrive;
            return play with { Moves = WithMoves(play, who, legs) };
        }

        private static IReadOnlyDictionary<FieldPosition, IReadOnlyList<PlaybackMove>> WithMoves(PlaybackPlay play, FieldPosition who, IReadOnlyList<PlaybackMove> legs)
        {
            var moves = new Dictionary<FieldPosition, IReadOnlyList<PlaybackMove>>(); if (play.Moves != null) foreach (var kv in play.Moves) moves[kv.Key] = kv.Value;
            moves[who] = legs; return moves;
        }

        /// <summary>捕球の予定のうち、この捕手の分を書き換える（収録は <see cref="StepHomeTag"/> が流すので譲り、球を収める場所だけ残す）。</summary>
        private void PlanHomeTagCatch(ref FieldCatchEvent e)
        {
            if (_ht == null || e.Pos != _ht.Who || Mathf.Abs(e.TCatch - _ht.TCatch) > 0.01f || e.Kind != FieldCatchKind.Catch) return;
            e.SkipClip = true; e.Anchor = _ht.Anchor; var gw = _ht.World(new Vector2(_ht.Glove.x, _ht.Glove.z)); e.Point = new Vector3(gw.x, _ht.Glove.y, gw.y); e.BodyShift = Vector2.zero; e.TStart = _ht.TIn;
        }

        /// <summary>タッチの予定から、走って戻る区間と倒れ込みを決める（<see cref="BuildFieldTagPlan"/> の後）。</summary>
        private void PlanHomeTag()
        {
            var s = _ht; if (s == null) return;
            for (int i = 0; i < _tagEvents.Count; i++)
            {
                var e = _tagEvents[i]; if (e.Pos != s.Who || Mathf.Abs(e.TCatch - s.TCatch) > 0.01f) continue;
                if (s.Tag) { s.TEnd = Mathf.Min(s.TEnd, e.TStart); continue; }   // 続く走者へのタッチは、そちらの芝居に譲る
                s.Tag = true; s.Out = s.Home ? e.HomeOut : e.Caught; e.Fired = true; var touch = s.Local(new Vector2(e.RunnerAt.x, e.RunnerAt.z)); _tagEvents[i] = e; s.SpareShown = HomeOutSpare(s, e.TTag); s.CloseUp = s.Home && HomePlayCloseUpAllowed && (!s.Out || s.SpareShown <= HpCloseOutSeconds);
                s.TTouch = e.TTag - (s.Out ? HtGloveFirst : 0f); float span = s.TTouch - s.TRun;
                float lunge = Mathf.Clamp(span, HtLungeMin, HtLungeMax); s.TLunge = s.TTouch - lunge; s.RunnerT1 = e.RunnerT1;
                s.Front = s.C.x < -HtFrontSideM || s.Mirror < 0f;   // 左投げの捕手は、グラブが走者と反対の側へ倒れ込むことになる＝いつも正面で触る
                s.After = s.Front ? HtFrontAfterRate : 1f; s.Touch = s.Front ? DefenderTagOut.Moment : s.Out ? HtTouchOut : HtTouchSafe;
                s.Rate = Mathf.Clamp(0.24f / lunge, 1f, HtRateMax); s.Head = s.Touch - lunge * s.Rate;
                if (s.Front)
                {
                    var line = new Vector2(-0.7071f, 0.7071f); float along = (-s.C.x - HtFrontInsideM) * 1.4142f; along = !s.Home ? s.Out ? Mathf.Clamp(along, HtStealOutFromM, HtStealOutToM) : Mathf.Clamp(along, HtStealSafeFromM, HtStealSafeToM) : s.Out ? Mathf.Clamp(along, HtFrontOutFromM, HtFrontOutToM) : Mathf.Clamp(along, HtFrontSafeFromM, HtFrontSafeToM);
                    var to = line * along; var gap = to - s.C;
                    if (s.Home) s.L = s.C + gap.normalized * Mathf.Max(0f, gap.magnitude - HtFrontReachM);
                    else { s.L = to + (-gap.normalized - s.Back).normalized * HtStealReachM; gap = to - s.L; }   // 走者の後ろ側（球の来る向きと反対）から触る＝走者の前をふさがない
                    s.Yaw = Mathf.Clamp(Mathf.Atan2(gap.x, gap.y) * Mathf.Rad2Deg, HtFrontYawMin, HtFrontYawMax); s.Reach = new Vector3(to.x, s.Out ? HtFrontOutH : HtFrontSafeH, to.y);
                }
                else
                {
                    // 触る所へグラブが届く立ち位置のうち、捕った所から近い向きを選ぶ。セーフは、もう本塁に着いた走者の手前のすねに触る
                    var at = s.Out || !s.Home ? touch : new Vector2(HtSafeShinM, -HtSafeShinM); var glove = s.Out ? HtGloveOut : HtGloveSafe; float best = float.MaxValue;
                    for (float yaw = HtYawMin; yaw <= HtYawMax + 0.1f; yaw += 5f)
                    {
                        var l = at - HtTurn(glove, yaw); float cost = (HtBody(s, l, yaw, s.Head) - s.C).magnitude + Mathf.Abs(yaw) * 0.006f;
                        if (cost < best) { best = cost; s.Yaw = yaw; s.L = l; }
                    }
                }
                var start = HtBody(s, s.L, s.Yaw, s.Head); var way = start - s.C; float run = s.TLunge - s.TRun, d = way.magnitude; s.Run = d > HtRunMinM && run > HtRunMinSeconds; s.R = start;
                if (s.Run)
                {
                    // 走り終わりの勢いのまま倒れ込む: 残りは倒れ込みながら滑る
                    float dr = d / (1f + 0.8f * lunge / run); s.VEnd = 1.6f * dr / run; s.R = s.C + way * (dr / d); s.RunYaw = Mathf.Atan2(way.x, way.y) * Mathf.Rad2Deg;
                }
                else { s.R = s.C; s.TLunge = Mathf.Max(s.TRun, s.TLunge); }
                s.TEnd = s.TTouch + (s.Out ? HtHoldOut : HtHoldSafe);
            }
            // 触ったあと別の塁へ投げるなら、倒れ込んだ形を見せてから投げ始める（投げ始めの収録の頭は捨てる・離す時刻はそのまま）
            for (int i = 0; i < _throwEvents.Count; i++)
            {
                var th = _throwEvents[i]; if (th.From != s.Who || th.TRelease < s.TCatch) continue;
                if (s.Tag) { th.TFire = Mathf.Max(th.TFire, Mathf.Min(s.TTouch + HtBeforeThrow, th.TRelease - HtThrowMin)); _throwEvents[i] = th; if (!s.Front && s.Out) s.After = Mathf.Clamp((HtRisenClip - s.Touch) / Mathf.Max(0.05f, th.TFire - s.TTouch), 1f, 2.2f); }
                s.TEnd = Mathf.Min(s.TEnd, th.TFire); s.TThrow = th.TFire;
                if (s.Tag && float.IsNaN(s.ThrowYaw)) { s.Throw = th; s.ThrowYaw = HtThrowYaw(s, th.TFire); }
            }
        }

        private static Vector2 HtBody(HomeTagTrack s, Vector2 origin, float yaw, float clip) { if (s.Front) return origin; var r = HtRootAt(clip); return origin + HtTurn(new Vector2(r.x * s.Mirror, r.y), yaw); }

        /// <summary>捕手をこの場面が受け持っているあいだ、収録・位置・向きを置く。受け持っていなければ false。</summary>
        private bool StepHomeTag(FieldPosition pos, Actor a, float t, ref FielderMotion st)
        {
            var s = _ht; if (s == null || pos != s.Who || t < s.TIn) return false;
            if (t >= s.TEnd) { if (s.Phase >= 0) { s.Phase = -1; if (st.CatchUntil <= t) { st.CatchUntil = t; st.CatchEvent = -1; st.Ladder = -1; st.FadeIntoLadder = true; } } return false; }
            int phase = t < s.TRun || !s.Tag ? 0 : s.Run && t < s.TLunge ? 1 : t < s.TLunge ? 0 : 2; Vector2 p; float yaw, clip = s.Head + (t - s.TLunge) * s.Rate;
            if (s.Phase < 0) s.YawIn = st.Started ? st.Yaw - s.Turn : s.CatchYaw;
            // 送球が短い（スクイズ）と、構えに入る時刻にはまだ立ち位置へ向かっている＝着くまでは動いている所に置く（88cm 跳んでいた・issue #3537）
            if (phase == 0) { p = t < s.TArrive ? s.Local(SlFielderAt(_fieldPlay, s.Who, t)) : s.C; yaw = Mathf.LerpAngle(s.YawIn, s.CatchYaw, Ssr(s.TIn, s.TIn + 0.18f, t)); }
            else if (phase == 1)
            {
                float k = Mathf.InverseLerp(s.TRun, s.TLunge, t); p = Vector2.Lerp(s.C, s.R, k * (0.4f + 0.6f * k));
                yaw = Mathf.LerpAngle(s.CatchYaw, s.RunYaw, Ssr(0f, 0.45f, k)); 
            }
            else
            {
                if (clip > s.Touch) clip = s.Touch + (clip - s.Touch) / s.Rate * s.After;
                clip = Mathf.Min(clip, HtEndClip(s)); float k = Mathf.InverseLerp(s.TLunge, s.TTouch, t), left = (1f - k) * (1f - k);
                p = HtBody(s, s.L, s.Yaw, clip) + (s.R - HtBody(s, s.L, s.Yaw, s.Head)) * (s.Run ? left : 1f - Ssr(0f, 1f, k));
                yaw = Mathf.LerpAngle(s.Run ? s.RunYaw : s.CatchYaw, s.Yaw, Ssr(0f, 0.7f, k)) + (s.Front ? 0f : HtRootAt(clip).z * s.Mirror * Ssr(0f, 0.7f, k));
            }
            if (phase == 2 && !s.Home && !s.Out) p += (s.Front ? -s.Back * 1.6f : s.L.normalized) * (HtStealBackOffM * Ssr(s.TTouch + 0.25f, s.TTouch + 0.95f, t));   // 走者がベースの上に立つ
            // 触ったあと投げるなら、起き上がりながら投げる先へ向き直る（投げ始めてから回すと、振りかぶりの間は三塁を向いていた）
            if (phase == 2 && !float.IsNaN(s.ThrowYaw)) yaw = Mathf.LerpAngle(yaw, s.ThrowYaw - s.Turn, Ssr(s.TTouch + HtTurnToThrow, s.TThrow, t));
            if (phase != s.Phase)
            {
                s.Phase = phase; SetRootMotion(a, false); a.RootDrivenY = false; var an = FieldCatchAnchors[s.Anchor];
                if (phase == 0) CrossfadeActorToClip(a, LoadClip(an.Clip), Mathf.Max(0f, an.Moment - (s.TCatch - t)), 0f, 0.12f);
                else if (phase == 1) CrossfadeActorToClip(a, LoadClip(LocoLadder[1].Name), 0.1f, 0f, 0.09f);
                else CrossfadeActorToClip(a, LoadClip(s.Front ? DefenderTagOut.Clip : HtClip), clip, HtEndClip(s), 0.09f);
                a.HoldSeconds = 5f; a.HoldAtEnd = false; a.Holding = false;
            }
            a.Speed = phase == 1 ? Mathf.Clamp(s.VEnd / LocoLadder[1].VClip, 1.2f, 2.0f) : phase == 2 ? t < s.TTouch ? s.Rate : s.After : 1f;
            p = s.World(p); yaw += s.Turn;
            st.Yaw = yaw; st.Started = true; st.Ladder = int.MinValue; st.ThrowYawRate = 0f; st.CatchUntil = t; st.StartUntil = 0f; st.StartClip = -1;
            s.HasLast = true; s.Last = p; PlaceFielder(a, p.x, p.y, yaw); return true;
        }

        /// <summary>正面へ下ろすタッチで、グラブを走者の足へ寄せる（ポーズが進んだコマだけ・捕球の寄せと同じ作法）。</summary>
        private void PoseHomeTag(float t)
        {
            var s = _ht; if (s is not { Tag: true, Front: true } || t < s.TLunge || t >= s.TEnd) return; var a = FielderActor(s.Who); if (a?.Animator == null || !a.PoseAdvanced) return;
            float w = Ssr(s.TLunge + 0.05f, s.TTouch - 0.02f, t) * (1f - Ssr(s.TTouch + 0.22f, s.TTouch + 0.55f, t));
            if (w > 0f) { var r = s.World(new Vector2(s.Reach.x, s.Reach.z)); DuelCatcherPose.ReachMittDeepLean(a.Animator, _root.transform.TransformPoint(new Vector3(r.x, s.Reach.y, r.y)), w); }
        }

        /// <summary>受け持ちを終えたあと、体を engine の位置へゆっくり返す（触った所から捕った所へ1コマで跳ばない）。</summary>
        private void HomeTagLeavePlace(Actor a, ref float x, ref float z)
        {
            var s = _ht; if (s is not { HasLast: true } || _fieldT < s.TEnd || a != FielderActor(s.Who)) return;
            if (!s.HasLeft) { s.HasLeft = true; s.Left = s.Last - new Vector2(x, z); }
            float w = 1f - Ssr(s.TEnd + 0.8f, s.TEnd + 1.6f, _fieldT); var off = s.Left;
            if (!float.IsNaN(s.ThrowYaw))   // 踏み出しも収録の通りに
            {
                Vector3 r0 = HtRootAt(CatcherThrowRoot, HtThrowClip(s, s.TThrow)), r = HtRootAt(CatcherThrowRoot, HtThrowClip(s, _fieldT)); off += HtTurn(new Vector2((r.x - r0.x) * s.Mirror, r.y - r0.y), s.Throw.Yaw);
            }
            x += off.x * w; z += off.y * w;
        }

        private static float HtThrowClip(HomeTagTrack s, float t) => (t - s.Throw.TStart) * s.Throw.Rate;
        private static float HtThrowYaw(HomeTagTrack s, float t) => s.Throw.Yaw + HtRootAt(CatcherThrowRoot, HtThrowClip(s, t)).z * s.Mirror;

        /// <summary>触ったあとの送球の体の向き（収録のひねりを足す）。対象でなければ false。</summary>
        private bool HomeTagThrowYaw(FieldPosition pos, float t, out float yaw)
        {
            yaw = 0f; var s = _ht; if (s == null || pos != s.Who || float.IsNaN(s.ThrowYaw) || t < s.TThrow) return false;
            yaw = HtThrowYaw(s, t); return true;
        }

        /// <summary>タッチの収録を止める秒。左へ倒れ込む収録は、アウトなら球を見せるまで、本塁のセーフなら触った形で止める。盗塁のセーフは片ひざまで起きる（走者がベースの上に立つので、場所を空ける）。</summary>
        private static float HtEndClip(HomeTagTrack s) => s.Front ? HtFrontEnd : s.Out ? HtShowEnd : s.Home ? HtTouchSafe + 0.04f : HtRisenClip;

        /// <summary>検査用: 描かれている走者の腰の位置（ステージの座標）。<paramref name="label"/>＝engine の走者の名札（走3 など）。</summary>
        internal Vector3 RunnerHipsForTest(string label)
        {
            for (int i = 0; i < _fieldPlay.Runners.Count && i < _runnerCast.Count; i++)
                if (_fieldPlay.Runners[i].Label == label) return _root.transform.InverseTransformPoint(_runnerCast[i].Animator.GetBoneTransform(HumanBodyBones.Hips).position);
            return Vector3.zero;
        }

        /// <summary>検査用: 描かれている捕手の腰の向き[度]と位置（ステージの座標）・球審がいま流している収録の名前。</summary>
        internal float HomeTagHipsYawForTest(out Vector3 at) => HipsYawForTest(FieldPosition.Catcher, out at);
        internal float TagHipsYawForTest(out Vector3 at) => HipsYawForTest(_ht?.Who ?? FieldPosition.Catcher, out at);   // 盗塁では塁で受ける野手
        private float HipsYawForTest(FieldPosition who, out Vector3 at)
        {
            var a = FielderActor(who); var hips = a.Animator.GetBoneTransform(HumanBodyBones.Hips); at = _root.transform.InverseTransformPoint(hips.position);
            return DrawnBodyYaw(a, out float yaw, out _) ? yaw : float.NaN;
        }
        internal Vector2 HomeTagShoulderLineForTest()
        {
            var an = FielderActor(FieldPosition.Catcher).Animator; var v = _root.transform.InverseTransformVector(an.GetBoneTransform(HumanBodyBones.LeftUpperArm).position - an.GetBoneTransform(HumanBodyBones.RightUpperArm).position);
            return new Vector2(v.x, v.z);
        }
        internal bool HomeTagThrowForTest(out float tFire, out float tRelease, out float yaw)
        {
            tFire = tRelease = yaw = 0f; if (_ht == null) return false;
            foreach (var th in _throwEvents) if (th.From == _ht.Who && th.TRelease > _ht.TTouch) { tFire = th.TFire; tRelease = th.TRelease; yaw = th.Yaw; return true; }
            return false;
        }
        internal string HomeUmpireClipForTest => _umpire?.Clip != null ? _umpire.Clip.name : "";

        /// <summary>検査用: 捕手を受け持つ場面の時刻（捕る・触る）と、捕る瞬間に送球の来る向き[度]。無ければ false。</summary>
        internal bool HomeTagForTest(out float tCatch, out float tTouch, out float throwYaw, out bool isOut)
        { tCatch = _ht?.TCatch ?? 0f; tTouch = _ht?.TTouch ?? 0f; throwYaw = _ht == null ? 0f : _ht.CatchYaw + _ht.Turn; isOut = _ht?.Out ?? false; return _ht is { Tag: true }; }
    }
}
