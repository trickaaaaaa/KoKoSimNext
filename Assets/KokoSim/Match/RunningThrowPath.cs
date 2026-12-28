using System;
using System.Collections.Generic;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 走りながら一塁へ投げる野手の通り道（issue #3288）。engine が印を付けたプレー（<see cref="PlaybackPlay.RunningThrowBy"/>）だけ、
    /// 捕る前は弧を描いて走る勢いのまま捕球点へ入り（捕る少し前から緩める）、捕った後は一塁側へ弧を描いて進みながら投げ、
    /// 投げた後は数歩流れて止まる通り道に作り直す。<b>捕る・投げる・一塁に着く時刻は engine の値のまま</b>（区間の時刻は触らない）。
    /// 送球の出発点だけ、絵の投げる位置（捕球点から数m進んだ所）へ移す。乱数は使わない（決定論）。
    /// </summary>
    public static class RunningThrowPath
    {
        /// <summary>作り直した結果。<see cref="Active"/>=false なら対象外（プレーはそのまま）。</summary>
        public struct Plan
        {
            public bool Active;
            public FieldPosition Who;
            public float TCatch;      // 捕る時刻（ゴロの区間の終わり＝engine の値）
            public float TRelease;    // 投げる時刻（送球の区間の始まり＝engine の値）
            public float TEnd;        // 流れて止まる時刻
            public float MovedM;      // 捕ってから投げるまでに進んだ距離[m]
            public bool BareHand;     // 素手でつかむ（engine の印 PlaybackPlay.BareHandPickup・issue #3291）
            public Vector2 BallAt;    // 捕る瞬間の球の位置（x=一塁側・y=中堅側）
            public float BallHeight;  // 素手でつかむ球の中心の高さ[m]（転がる球は engine では高さ0なので、掌に収まる高さまで上げる）
            public float Hold => TRelease - TCatch;
            public static Plan None => default;
        }

        /// <summary>走り出しから最高速までの秒。</summary>
        public const float AccelSeconds = 0.4f;
        /// <summary>捕る何秒前から緩め始めるか（オーナー指定 2026-12-26「捕る0.45秒前から少し緩める」）。</summary>
        public const float SlowSeconds = 0.45f;
        /// <summary>捕る瞬間の速さ（最高速に対する割合）。試作 0.72 では、かがんだ足が体の速さに負けて滑った。</summary>
        public const float CatchSpeedRatio = 0.6f;
        /// <summary>投げる瞬間の速さ[m/s]（捕った後はここへ向けて落とす）。</summary>
        public const float ReleaseSpeedMps = 3.4f;
        /// <summary>投げた後に流れる秒（この間に止まる）。</summary>
        public const float AfterSeconds = 0.85f;
        /// <summary>捕る時点で一塁側へ膨らませておく向き[度]（近づく弧の終わりの向き）。</summary>
        public const float InTurnDeg = 18f;
        /// <summary>捕ってから投げるまでに一塁の向きへ回る割合（残りは投げた後の流れ）。</summary>
        public const float TurnToFirstRatio = 0.7f;
        /// <summary>素手でつかむとき、体が球の横を通る間隔[m]（投げる手の側へ球を置く・オーナー承認の試作の値）。</summary>
        public const float BareHandSideM = 0.26f;
        /// <summary>素手でつかむ瞬間、球が体の前にある距離[m]（同上）。</summary>
        public const float BareHandAheadM = 0.34f;
        /// <summary>地面の球を素手でつかむとき、掌の中心（＝球の中心）が来る高さ[m]。</summary>
        public const float BareHandMinBallHeightM = 0.05f;
        /// <summary>刻み[秒]（守備ビューの描画より細かく）。</summary>
        public const double StepSeconds = 1.0 / 60.0;

        /// <summary>
        /// 印の付いたプレーの通り道を作り直す。対象外・必要な区間が無いときはそのまま返す（<paramref name="plan"/>.Active=false）。
        /// 素手でつかむ場面（issue #3291）は、球が投げる手の横・少し前へ来る所を体が通り抜ける（<paramref name="leftThrower"/>＝左投げは左右が逆）。
        /// </summary>
        public static PlaybackPlay Apply(PlaybackPlay play, out Plan plan, bool leftThrower = false)
        {
            plan = Plan.None;
            if (play?.Ball == null || play.RunningThrowBy is not { } who) return play;
            if (!play.Moves.TryGetValue(who, out var legs) || legs == null || legs.Count == 0) return play;

            // 最初の送球（その野手から一塁）と、その直前のゴロの区間（終わり＝捕る時刻）
            int ti = -1;
            EndpointBallSegment thr = null, roll = null;
            for (int i = 0; i < play.Ball.Count; i++)
            {
                if (!(play.Ball[i] is EndpointBallSegment eb)) continue;
                if (eb.Kind == BallSegmentKind.Throw) { thr = eb; ti = i; break; }
                if (eb.Kind == BallSegmentKind.Roll || eb.Kind == BallSegmentKind.Bounce) roll = eb;
            }
            if (thr == null || thr.FromRole != who || roll == null) return play;
            double tc = roll.T1, tr = thr.T0;
            if (tr < tc - 1e-6) return play;

            // 近づく道: 捕る前の最後のレッグの頭から捕球点まで
            PlaybackMove leg = null;
            foreach (var m in legs) if (m.T0 < tc - 1e-6) leg = m;
            if (leg == null) return play;
            var p0 = V(PlaybackEvaluator.FielderAt(play, who, leg.T0).Pos);
            var p2 = V(PlaybackEvaluator.FielderAt(play, who, tc).Pos);
            float L = (p2 - p0).magnitude;
            double T = tc - leg.T0;
            if (L < 0.3f || T < 0.3) return play;   // ほとんど動かない＝作り直す道が無い（engine の位置のまま）

            var to = thr.At(thr.T1 - thr.T0);
            var target = new Vector2((float)to.X, (float)to.Y);
            var h0 = (p2 - p0) / L;
            float turnAll = Vector2.SignedAngle(h0, (target - p2).normalized);   // 進む向き→一塁（反時計が正）
            var hc = Rot(h0, Mathf.Clamp(turnAll, -1f, 1f) * InTurnDeg);         // 捕る時点の進む向き（一塁側へ膨らむ）
            var be = roll.At(roll.T1 - roll.T0);
            var ballAt = new Vector2((float)be.X, (float)be.Y);
            bool bare = play.BareHandPickup;
            if (bare)
            {
                var handSide = new Vector2(hc.y, -hc.x) * (leftThrower ? -1f : 1f);
                p2 = ballAt - handSide * BareHandSideM - hc * BareHandAheadM;
                L = (p2 - p0).magnitude;
            }
            var p1 = p2 - hc * L * 0.5f;                                          // 2次ベジェの制御点

            // 近づく弧を弧長で刻む
            var arc = new List<Vector2>(101);
            var len = new List<float>(101);
            float sum = 0f;
            for (int i = 0; i <= 100; i++)
            {
                float u = i / 100f;
                var q = (1 - u) * (1 - u) * p0 + 2 * u * (1 - u) * p1 + u * u * p2;
                if (i > 0) sum += (q - arc[i - 1]).magnitude;
                arc.Add(q);
                len.Add(sum);
            }

            var outLegs = new List<PlaybackMove>();
            foreach (var m in legs) if (m.T1 <= leg.T0 + 1e-6) outLegs.Add(m);

            // 速さ: 加速 → 一定 → 捕る SlowSeconds 前から CatchSpeedRatio へ緩める。面積が弧長になる最高速を解く
            float slow = (float)Math.Min(SlowSeconds, T * 0.5);
            float acc = (float)Math.Min(AccelSeconds, T * 0.4);
            Func<double, double> rel = t => Math.Min(1.0, t / acc)
                * (t > T - slow ? 1.0 - (1.0 - CatchSpeedRatio) * (t - (T - slow)) / slow : 1.0);
            int n = Math.Max(1, (int)Math.Ceiling(T / StepSeconds));
            double d = T / n, area = 0;
            for (int i = 0; i < n; i++) area += rel((i + 0.5) * d) * d;
            double vmax = sum / area, dist = 0;
            for (int i = 0; i < n; i++)
            {
                dist += rel((i + 0.5) * d) * d * vmax;
                var at = i == n - 1 ? p2 : AtLen(arc, len, (float)dist);   // 最後は捕球点ちょうど（engine の位置）
                outLegs.Add(new PlaybackMove(leg.T0 + i * d, leg.T0 + (i + 1) * d, X(at), MoveProfile.Linear));
            }

            // 捕った後: 勢いのまま一塁側へ弧を描いて進みながら投げ、投げた後は流れて止まる
            var pos = p2;
            double v0 = vmax * CatchSpeedRatio, tEnd = tr + AfterSeconds;
            float left = Vector2.SignedAngle(hc, (target - p2).normalized);
            var relPos = pos;
            double hold = Math.Max(1e-3, tr - tc);
            for (double t = tc; t < tEnd - 1e-9; t += StepSeconds)
            {
                double k = Math.Min(1.0, (t - tc) / hold);
                float ease = (float)(k * k * (3 - 2 * k));
                var h = Rot(hc, left * TurnToFirstRatio * ease);
                // 投げるまでは捕る速さ→投げる速さへ、投げた後は止まるまで滑らかに落とす
                double v = t < tr
                    ? v0 + (ReleaseSpeedMps - v0) * k
                    : ReleaseSpeedMps * SmoothDown((t - tr) / (tEnd - tr));
                double t1 = Math.Min(tEnd, t + StepSeconds);
                pos += h * (float)(v * (t1 - t));
                outLegs.Add(new PlaybackMove(t, t1, X(pos), MoveProfile.Linear));
                if (t1 <= tr + 1e-6) relPos = pos;
            }

            var moves = new Dictionary<FieldPosition, IReadOnlyList<PlaybackMove>>();
            foreach (var kv in play.Moves) moves[kv.Key] = kv.Key == who ? outLegs : kv.Value;

            // 捕ってから投げるまでの持ち運び区間は手が持つので消す。送球の出発点は絵の投げる位置へ（時刻は engine のまま）
            var ball = new List<PlaybackBallSegment>(play.Ball);
            for (int i = 0; i < ti; i++)
            {
                if (ball[i] is EndpointBallSegment e2 && e2.T0 >= tc - 1e-6 && e2.Kind != BallSegmentKind.Throw)
                {
                    ball.RemoveAt(i);
                    i--;
                    ti--;
                }
            }
            ball[ti] = thr.WithStart(new TimelinePoint(relPos.x, relPos.y));

            plan = new Plan
            {
                Active = true, Who = who, TCatch = (float)tc, TRelease = (float)tr, TEnd = (float)tEnd,
                MovedM = (relPos - p2).magnitude, BareHand = bare, BallAt = ballAt, BallHeight = Mathf.Max((float)be.H, BareHandMinBallHeightM),
            };
            return play with { Moves = moves, Ball = ball };
        }

        /// <summary>1→0 へ滑らかに落とす（u=0 で 1・傾き0から始めず速さを保ったまま落とし、u=1 で傾き0で止まる）。</summary>
        private static double SmoothDown(double u)
        {
            u = Math.Max(0.0, Math.Min(1.0, u));
            return (1.0 - u) * (1.0 - u);
        }

        private static Vector2 V(PlaybackVec p) => new Vector2((float)p.X, (float)p.Y);
        private static PlaybackVec X(Vector2 p) => new PlaybackVec(p.x, p.y);

        private static Vector2 Rot(Vector2 v, float deg)
        {
            float r = deg * Mathf.Deg2Rad, c = Mathf.Cos(r), s = Mathf.Sin(r);
            return new Vector2(v.x * c - v.y * s, v.x * s + v.y * c);
        }

        private static Vector2 AtLen(List<Vector2> a, List<float> l, float s)
        {
            for (int i = 1; i < a.Count; i++)
                if (l[i] >= s) return Vector2.Lerp(a[i - 1], a[i], Mathf.InverseLerp(l[i - 1], l[i], s));
            return a[a.Count - 1];
        }
    }
}
