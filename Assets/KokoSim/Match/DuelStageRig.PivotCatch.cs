using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 併殺で二塁に入り、内野の送球を受けて一塁へ投げる野手（6-4-3・4-6-3 など・design-18 §4.5-62）。
    /// 外野からの中継（<c>DuelStageRig.RelayCatch.cs</c>）と同じ半身の形で受け、同じ「軸足を置いて踏み出す」形で投げる。
    ///
    /// <para>違うのは足の運び。手本は日本のプロの試合（6-4-3・4-6-3 を計8本、1コマずつ読んだ）で、「走り込む → 受ける → 止める → 一塁へ押し返す」がひと続きになっている。
    /// <b>セカンド</b>は、速さを落としながら入り、グラブ側の足がベースに着くのと同時に受ける（体はまだベースの約0.8m手前）。投げる手の側の足をベースの向こうへ
    /// 出して勢いを止め（腰は手前に残る）、反対の足を一塁へ踏み出す。<b>ショート</b>は、走ってきた勢いのまま投げる手の側の足でベースを踏み、グラブ側の足を前へ
    /// 伸ばしながら受け、ベースの足を引き寄せて着き、一塁へ踏み出す。どちらも体は戻らず、だんだん止まる。</para>
    ///
    /// <para>以前は0.4秒前に着いて立って待ち、両足を大きく開いて二塁をまたぎ、どちらの足もベースを踏んでいなかった。送球は胸へ届かせる。アウトになった走者は、
    /// 野手と反対の側へ少しよけて走る。捕る・投げる・一塁に着く時刻は engine のまま。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>ショートが受けるとき、球の来る方から一塁のほうへ体を開いておく角度の上限[度]。</summary>
        private const float PivotCrossOpenDeg = 18f;
        /// <summary>セカンドが受けるとき、球の来る方から、走ってきた向きへ体を寄せておく割合（前へ出す足が体の内側へ入らない）。</summary>
        private const float PivotStepAlong = 0.6f;
        /// <summary>腰の通り道（割合 c → 走ってきた向きに測った、ベースからの距離[m]。負は手前）。だんだん止まる。</summary>
        private static readonly Vector2[] PivotStepBody = { new(0f, -0.52f), new(0.12f, -0.37f), new(0.27f, -0.20f), new(0.42f, -0.08f), new(0.80f, 0.02f) };
        private static readonly Vector2[] PivotCrossBody = { new(0f, 0.24f), new(0.17f, 0.47f), new(0.35f, 0.64f), new(0.50f, 0.73f), new(0.80f, 0.80f) };
        /// <summary>受ける瞬間の体の速さ[m/s]×持つ秒（上の通り道の始まりの傾き）。うまい選手ほど、勢いのまま入る。</summary>
        private const float PivotStepPace = 1.25f, PivotCrossPace = 1.35f;
        /// <summary>軸足（勢いを止める足）を着く所: セカンドはベースの向こう、ショートはベースの先（走ってきた向き・投げる向きの後ろ[m]）。</summary>
        private static readonly Vector2 PivotStepPlant = new Vector2(0.40f, 0f), PivotCrossPlant = new Vector2(0.68f, 0.12f);
        /// <summary>踏み出した足が着く所（軸足から、投げる向きへ・背中の側へ[m]）と、そこに着いたとき・離したときに腰が踏み出した足のどれだけ手前か[m]。</summary>
        private static readonly Vector2 PivotStrideTo = new Vector2(0.76f, 0.07f);
        private const float PivotHipsBehindM = 0.34f, PivotHipsReleaseM = 0.10f;
        /// <summary>球が着く何秒前から、受ける構えで足を運ぶか。その前は走る。</summary>
        private const float PivotReadySeconds = 0.36f;
        /// <summary>アウトになった走者が、二塁の手前で野手と反対の側へよける量[m]。受けてから <see cref="PivotRunnerContestSeconds"/> 以内に着く競ったプレーは、ベースの外側の角へ滑り込む。</summary>
        private const float PivotRunnerAsideM = 0.45f, PivotRunnerCornerM = 0.32f, PivotRunnerContestSeconds = 0.35f;
        /// <summary>球の来る方と半身の向きがこれより離れていたら、今までの捕り方[度]（左投げの二塁手など、背中で受けることになる）。</summary>
        private const float PivotMaxOffDeg = 140f;
        /// <summary>走る足から、決めた足の運びへつなぐ秒。</summary>
        private const float PivotFootSeconds = 0.12f;

        /// <summary>受けてから投げるまでがこれより短いプレーは、今までの動き[秒]。</summary>
        private const float PivotMinHoldSeconds = 0.38f;

        private struct PivotPlan
        {
            public bool On;
            public FieldPosition Who;
            public float TCatch, YawDeg;
            /// <summary>ショートの形（ベースを横切る）。false はセカンドの形（ベースの手前で止まる）。</summary>
            public bool Cross;
            /// <summary>走ってきた向き・受けるときの体の位置・振り始めるときの腰の位置・軸足と踏み出した足の着く所（ステージ XZ）。</summary>
            public Vector2 Along, Body, HipsEnd, HipsRelease, HipsAfter, Plant, Stride;
            /// <summary>両足の運び（グラブ側・投げる手の側）。時刻の順。</summary>
            public PivotStep[] GloveSteps, ThrowSteps;
        }

        private PivotPlan _pivot;

        /// <summary>二塁で受けて一塁へ投げる野手がいれば、立つ場所と送球の届く先を、ベースの横へ移したプレーを返す。</summary>
        private PlaybackPlay PivotPath(PlaybackPlay play)
        {
            _pivot = default;
            if (RelayHalfTurnOff || play?.Ball == null) return play;
            foreach (var s in play.Ball)
            {
                if (!IsThrowSegment(s) || s is not EndpointBallSegment eb || eb.ToBase != "second") continue;
                if (s.ToRole is not (FieldPosition.SecondBase or FieldPosition.Shortstop) || s.FromRole is not { } from || from == s.ToRole || IsOutfield(from)) continue;
                var who = s.ToRole.Value; float tc = (float)s.T1;
                var next = NextThrowBy(play, who, tc);
                if (next is not EndpointBallSegment { ToBase: "first" } || next.T0 - tc > RelayThrowWithinSeconds || next.T0 - tc < PivotMinHoldSeconds) continue;
                if (ScatteredBeyondArms(eb) || ArriveBefore(play, who, tc) > tc - RelaySettledSeconds) continue;
                if (!ForcedAtSecond(play)) continue;   // 二塁で取れずに投げ直すプレーは、併殺の動きではない
                var fp = PlaybackEvaluator.FielderAt(play, who, tc).Pos;
                if ((new Vector2((float)fp.X, (float)fp.Y) - SecondBag).magnitude > 0.6f) continue;

                float mir = ThrowsLeftNow(who) ? -1f : 1f;   // 体が左投げに切り替わるのはこの後
                float ball = BackAzimuth(s), side = TargetAzimuth(next) + 90f * mir;
                if (Mathf.Abs(Mathf.DeltaAngle(ball, side)) > PivotMaxOffDeg) continue;
                var start = PivotStartOf(play, who, tc, out float runFrom);
                var along = SecondBag - start; if (along.magnitude < 1.5f || runFrom > tc - 0.6f) continue;   // もう二塁の近くにいる（走り込まない）
                bool cross = who == FieldPosition.Shortstop; along.Normalize(); float hold = (float)(next.T0 - tc);
                float yaw = cross ? ball + Mathf.Clamp(Mathf.DeltaAngle(ball, side), -PivotCrossOpenDeg, PivotCrossOpenDeg) : Mathf.LerpAngle(ball, AzimuthDeg(along), PivotStepAlong);
                var thr = next.At(next.T1 - next.T0); var dir = (new Vector2((float)thr.X, (float)thr.Y) - SecondBag).normalized; var outer = new Vector2(-dir.y, dir.x);
                Vector2 At(float ahead, float aim = 0f, float right = 0f) => SecondBag + along * ahead + dir * aim + new Vector2(along.y, -along.x) * (right * mir);   // 走ってきた向き・投げる向き・走る体の右
                float pace = (cross ? PivotCrossPace : PivotStepPace) / hold, enter = (cross ? PivotCrossBody : PivotStepBody)[0].y, readyAt = enter - pace * PivotReadySeconds, swing = PsSwingSeconds(hold, cross);
                var stand = At(enter);
                var plant = cross ? At(PivotCrossPlant.x, -PivotCrossPlant.y) : At(PivotStepPlant.x);
                var stride = plant + dir * PivotStrideTo.x + outer * (PivotStrideTo.y * mir);
                float T(float c) => tc + c * hold; float tr = tc + hold, swingAt = tr - swing, aim = AzimuthDeg(dir), run = AzimuthDeg(along);
                PivotStep Step(float lift, float land, Vector3 to, float toes, float height, float heel = 0f) => new PivotStep(lift, land, to, toes, height, heel);
                var push = Step(swingAt - 0.06f, tr - 0.01f, Ground(plant + dir * 0.06f), aim + 32f * mir, 0f, 48f);   // 後ろの足: 踵を上げながら内側へ回し、地面を押す
                var after = Step(tr + 0.03f, tr + 0.46f, PsFoot(stride - outer * (0.28f * mir) + dir * 0.24f, 0f), aim - 6f * mir, 0.15f);   // 投げ終えた勢いで、後ろの足が前へ出る
                Vector3 On(Vector2 at) => PsFoot(at, BagThickM); Vector3 Ground(Vector2 at) => PsFoot(at, 0f);
                _pivot = new PivotPlan
                {
                    On = true, Who = who, TCatch = tc, YawDeg = yaw, Cross = cross, Along = along, Body = stand, Plant = plant, Stride = stride, HipsEnd = stride - dir * PivotHipsBehindM, HipsRelease = stride - dir * PivotHipsReleaseM, HipsAfter = stride - outer * (0.12f * mir) + dir * 0.10f,
                    GloveSteps = cross
                        ? new[] { Step(0f, 0f, Ground(At(readyAt + 0.25f, 0f, -0.15f)), yaw, 0f), Step(tc - 0.15f, tc + 0.05f, Ground(At(0.50f, 0.20f, -0.04f)), aim + 30f * mir, 0.06f), Step(T(0.15f), T(0.46f), Ground(At(0.50f, 0.20f, -0.04f)), aim + 58f * mir, 0f),
                                  Step(T(0.50f), swingAt, Ground(stride), aim + 26f * mir, 0.08f), Step(tr - 0.04f, tr + 0.35f, Ground(stride), aim + 4f * mir, 0f) }
                        : new[] { Step(0f, 0f, Ground(At(readyAt + 0.28f, 0f, -0.12f)), run, 0f), Step(tc - 0.19f, tc - 0.01f, On(At(-0.12f, 0f, -0.13f)), run, 0.07f), Step(T(0.06f), T(0.38f), On(At(-0.12f, 0f, -0.13f)), aim + 104f * mir, 0f),
                                  Step(T(0.40f), swingAt, Ground(stride), aim + 26f * mir, 0.09f), Step(tr - 0.04f, tr + 0.35f, Ground(stride), aim + 4f * mir, 0f) },
                    ThrowSteps = cross
                        ? new[] { Step(0f, 0f, Ground(At(readyAt - 0.20f, 0f, 0.09f)), yaw, 0f), Step(tc - 0.34f, tc - 0.16f, On(At(-0.06f, 0f, 0.06f)), yaw + 14f * mir, 0.07f), Step(T(0.18f), T(PsPlantBy(true)), Ground(plant), aim + 96f * mir, 0.05f), push, after }
                        : new[] { Step(0f, 0f, Ground(At(readyAt - 0.12f, 0f, 0.10f)), run, 0f), Step(tc - 0.35f, tc - 0.20f, Ground(At(-0.66f, 0f, 0.11f)), run, 0.06f), Step(tc - 0.05f, T(PsPlantBy(false)), Ground(plant), aim + 98f * mir, 0.11f), push, after },
                };
                float away = Vector2.Dot(plant - SecondBag, outer) > 0f ? -1f : 1f;

                var legs = new System.Collections.Generic.List<PlaybackMove>();
                foreach (var m in play.Moves[who])
                    if (m.T0 < tc && (new Vector2((float)m.To.X, (float)m.To.Y) - SecondBag).magnitude < 0.6f) 
                    {
                        // 受けた次のコマで投げる動きに替わるまで、体を止めない
                        AddPivotRun(legs, start, stand, runFrom, tc, pace); float on = 1.2f / PoseFps; var ahead = At(CqCurve(cross ? PivotCrossBody : PivotStepBody, on / hold));
                        legs.Add(new PlaybackMove(tc, tc + on, new PlaybackVec(ahead.x, ahead.y), MoveProfile.Linear));
                    }
                    else legs.Add(m);
                var moves = new System.Collections.Generic.Dictionary<FieldPosition, System.Collections.Generic.IReadOnlyList<PlaybackMove>>();
                foreach (var kv in play.Moves) moves[kv.Key] = kv.Key == who ? legs : kv.Value;
                var balls = new System.Collections.Generic.List<PlaybackBallSegment>(play.Ball);
                balls[balls.IndexOf(s)] = eb.WithEnd(new TimelinePoint(stand.x, stand.y));
                var runners = new System.Collections.Generic.List<PlaybackRunner>();
                foreach (var rn in play.Runners)
                {
                    var segs = new System.Collections.Generic.List<PlaybackRun>(rn.Segs); int last = segs.Count - 1;
                    if (last >= 0 && EndsOutAtSecond(segs[last]))
                    {
                        float aside = away * (segs[last].T1 > tc + PivotRunnerContestSeconds ? PivotRunnerAsideM : PivotRunnerCornerM);
                        segs[last] = segs[last] with { To = new PlaybackVec(SecondBag.x + outer.x * aside, SecondBag.y + outer.y * aside) };
                    }
                    runners.Add(rn with { Segs = segs });
                }
                return play with { Moves = moves, Ball = balls, Runners = runners };
            }
            return play;
        }

        /// <summary>二塁でアウトになる走者がいるか。</summary>
        private static bool ForcedAtSecond(PlaybackPlay play)
        {
            foreach (var rn in play.Runners) if (rn.Segs.Count > 0 && EndsOutAtSecond(rn.Segs[rn.Segs.Count - 1])) return true;
            return false;
        }

        private static bool EndsOutAtSecond(PlaybackRun leg) => leg.OutAtEnd && (new Vector2((float)leg.To.X, (float)leg.To.Y) - SecondBag).magnitude < 0.3f;

        /// <summary>二塁へ走り始める位置と時刻。</summary>
        private static Vector2 PivotStartOf(PlaybackPlay play, FieldPosition who, float tc, out float from)
        {
            from = float.PositiveInfinity;
            foreach (var m in play.Moves[who])
                if (m.T0 < tc && (new Vector2((float)m.To.X, (float)m.To.Y) - SecondBag).magnitude < 0.6f) { from = (float)m.T0; break; }
            if (float.IsInfinity(from)) return SecondBag;
            var at = PlaybackEvaluator.FielderAt(play, who, from).Pos;
            return new Vector2((float)at.X, (float)at.Y);
        }

        /// <summary>
        /// 二塁への走り込み: 加速 → 走る → 速さを落としながら、受ける瞬間に <paramref name="endSpeed"/> で <paramref name="to"/> を通る（止まって待たない）。
        /// </summary>
        private static void AddPivotRun(System.Collections.Generic.List<PlaybackMove> legs, Vector2 from, Vector2 to, float t0, float t1, float endSpeed)
        {
            float span = t1 - t0, up = Mathf.Min(0.35f, span * 0.25f), down = Mathf.Min(0.75f, span * 0.45f), length = (to - from).magnitude;
            float top = (length - endSpeed * down * 0.5f) / (span - up * 0.5f - down * 0.5f);   // 走る速さ（3つの区間の道のりの合計が合うように）
            if (top < endSpeed) { legs.Add(new PlaybackMove(t0, t1, new PlaybackVec(to.x, to.y), MoveProfile.Linear)); return; }
            const int parts = 16; float last = t0;
            for (int i = 1; i <= parts; i++)
            {
                float t = span * i / parts, left = span - t;
                float gone = t < up ? top * t * t / (2f * up) : left > down ? top * (t - up * 0.5f) : length - endSpeed * left - (top - endSpeed) * left * left / (2f * down);
                var at = from + (to - from) * (gone / length);
                legs.Add(new PlaybackMove(last, t0 + t, new PlaybackVec(at.x, at.y), MoveProfile.Linear)); last = t0 + t;
            }
        }

        /// <summary>この送球を受けるのが、二塁で受けて一塁へ投げる野手か。</summary>
        private bool IsPivotCatch(FieldPosition who, float tc) => _pivot.On && who == _pivot.Who && Mathf.Abs(tc - _pivot.TCatch) < 1e-3f;

        // ── 中継と共通 ──

        /// <summary><paramref name="who"/> が <paramref name="tc"/> に受けたあと、最初に投げる送球。無ければ null。</summary>
        private static PlaybackBallSegment NextThrowBy(PlaybackPlay play, FieldPosition who, float tc)
        {
            PlaybackBallSegment next = null;
            foreach (var s in play.Ball)
                if (IsThrowSegment(s) && s.FromRole == who && s.T0 >= tc - 1e-3 && (next == null || s.T0 < next.T0)) next = s;
            return next;
        }

        /// <summary>半身のまま腕だけでは受けられない逸れ方か（ワンバウンドも）。</summary>
        private static bool ScatteredBeyondArms(EndpointBallSegment eb)
            => eb.HasScatter && (eb.ScatterIsShortHop || Mathf.Abs((float)eb.ScatterVerticalM) > RelayReachUpDownM || Mathf.Abs((float)eb.ScatterLateralM) > RelayReachSideM);

        /// <summary>送球が来る方の方位[度]。</summary>
        private static float BackAzimuth(PlaybackBallSegment s)
        {
            var from = s.At(0.0); var at = s.At(s.T1 - s.T0);
            return Mathf.Atan2((float)(from.X - at.X), (float)(from.Y - at.Y)) * Mathf.Rad2Deg;
        }

        /// <summary>送球の届く先の方位[度]。</summary>
        private static float TargetAzimuth(PlaybackBallSegment s)
        {
            var at = s.At(0.0); var to = s.At(s.T1 - s.T0);
            return Mathf.Atan2((float)(to.X - at.X), (float)(to.Y - at.Y)) * Mathf.Rad2Deg;
        }

        /// <summary>検査用: その野手の骨と、世界の座標 → ステージの座標。</summary>
        internal Animator PivotAnimatorForTest => FielderActor(_pivot.Who)?.Animator;
        internal Vector3 StagePointForTest(Vector3 world) => _root.transform.InverseTransformPoint(world);

        /// <summary>検査用: 二塁で受けて一塁へ投げる予定（野手・捕る時刻・踏む点）。無ければ false。</summary>
        internal bool PivotForTest(out FieldPosition who, out float tCatch, out Vector2 bag)
        {
            who = _pivot.Who; tCatch = _pivot.TCatch; bag = SecondBag;
            return _pivot.On;
        }
    }
}
