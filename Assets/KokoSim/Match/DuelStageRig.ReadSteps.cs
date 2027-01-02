using System.Collections.Generic;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 弱いゴロの行方を読む間の、内野手の動き出し（オーナー指摘 2027-01-02「反応遅く見えちゃうね」）。判定では一歩目が最大0.4秒遅れる。
    /// その間を棒立ちで待たせると、打ってから0.8秒動かず、反応が遅く見えた。ふつうの反応の速さで低く構えたまま細かく動き出し、読めたら加速する。
    /// <para>着く時刻と場所は engine のまま＝判定・球・送球には触れない。遅い横の動きには、球を正面に見たまま動くシャッフルの収録が選ばれる。</para>
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>検査・見比べ用: 読む間を棒立ちで待つ（元の道）。</summary>
        internal static bool ReadStepsOff;

        /// <summary>これより短い遅れ[秒]は直さない。読む間に動く速さ[m/秒]（横へ＝シャッフルの収録の速さ・前へ＝小走り）・読む間に進む距離の上限（道のりに対する割合）・加速に使う秒。</summary>
        private const float RsMinReadS = 0.08f, RsSideMps = 1.7f, RsForwardMps = 2.4f, RsMaxShare = 0.35f, RsRampS = 0.22f, RsStepS = 0.05f;

        /// <summary>球のほうへ前に出るか、横へ動くかで、読む間の速さを決める。</summary>
        private static float ReadStepMps(PlaybackPlay play, float t, Vector2 from, Vector2 dir)
            => PlaybackEvaluator.BallAt(play, t) is { } b && Vector2.Dot((new Vector2((float)b.X, (float)b.Y) - from).normalized, dir) > 0.75f ? RsForwardMps : RsSideMps;

        /// <summary>一歩目が遅れた内野手の最初の道を、読む間の細かい動き→加速→（止まる道なら）減速に組み直す。</summary>
        private PlaybackPlay ReadStepsPath(PlaybackPlay play)
        {
            if (ReadStepsOff || play?.Ball == null || play.Ball.Count == 0 || play.Moves == null || play.SoftReadSeconds < RsMinReadS) return play;
            float read = (float)play.SoftReadSeconds, contact = (float)play.Ball[0].T1; Dictionary<FieldPosition, IReadOnlyList<PlaybackMove>> moves = null;
            FieldPosition? catcher = null; float caught = float.MaxValue; foreach (var b in play.Ball) if (b is EndpointBallSegment { FromRole: { } holder } e && e.T0 > contact + 0.05f) { catcher = holder; break; } else caught = (float)b.T1;
            foreach (var role in new[] { catcher, play.NearMissBy })
            {
                // 打球を追う内野手だけ（ベースへ入る野手などは、ふつうの反応で動いている）
                if (role is not { } who || IsOutfield(who) || who is FieldPosition.Pitcher or FieldPosition.Catcher || moves != null && moves.TryGetValue(who, out var done) && !ReferenceEquals(done, play.Moves[who])) continue;
                if (!play.Moves.TryGetValue(who, out var legs) || legs.Count == 0) continue;
                var leg = legs[0]; float t0 = (float)leg.T0, t1 = (float)leg.T1, run = t1 - t0;
                if (t0 - contact < 0.25f + read) continue;   // 遅れていない・もう早く動き出している
                if (leg.Profile == MoveProfile.Linear)
                {
                    if (Retime(play, who, legs, t0, read, caught) is { } eased) { moves ??= CopyMoves(play); moves[who] = eased; }
                    continue;
                }
                if (leg.Profile is not (MoveProfile.Trapezoid or MoveProfile.RunIn) || run < 0.3f) continue;
                var q = PlaybackEvaluator.FielderAt(play, who, t0).Pos; var from = new Vector2((float)q.X, (float)q.Y); var to = new Vector2((float)leg.To.X, (float)leg.To.Y); float d = (to - from).magnitude; if (d < 0.8f) continue;
                var dir = (to - from) / d; float v0 = Mathf.Min(ReadStepMps(play, t0, from, dir), d * RsMaxShare / read), ramp = Mathf.Min(RsRampS, run * 0.2f), brake = leg.Profile == MoveProfile.Trapezoid ? run * 0.15f : 0f;
                float top = (d - v0 * read - v0 * ramp * 0.5f) / (ramp * 0.5f + run - ramp - brake * 0.5f); if (top < v0) continue;
                float At(float u)   // 読み始めからの秒 → 進んだ距離
                {
                    if (u <= read) return v0 * u; u -= read; float s = v0 * read;
                    if (u <= ramp) return s + v0 * u + (top - v0) * u * u / (2f * ramp); s += (v0 + top) * 0.5f * ramp;
                    if (u <= run - brake) return s + top * (u - ramp); s += top * (run - brake - ramp); u -= run - brake;
                    return brake > 0f ? s + top * u - top * u * u / (2f * brake) : s + top * u;
                }
                var path = new List<PlaybackMove>(); float start = t0 - read, last = start;
                while (last < t1 - 1e-3f) { float t = Mathf.Min(t1, last + RsStepS); var p = t >= t1 - 1e-3f ? to : from + dir * At(t - start); path.Add(new PlaybackMove(last, t, new PlaybackVec(p.x, p.y), MoveProfile.Linear)); last = t; }
                for (int i = 1; i < legs.Count; i++) path.Add(legs[i]);
                moves ??= CopyMoves(play); moves[who] = path;
            }
            return moves == null ? play : play with { Moves = moves };
        }

        /// <summary>
        /// もう細かく刻んである道（走りながら捕って投げる野手など）: 通る場所はそのまま、前半の時刻だけを付け直す。読み始めから動き出し、
        /// 捕るよりだいぶ手前で元の時刻・速さへ戻る。
        /// </summary>
        private static List<PlaybackMove> Retime(PlaybackPlay play, FieldPosition who, IReadOnlyList<PlaybackMove> legs, float t0, float read, float caught)
        {
            int n = 1; while (n < legs.Count && legs[n].Profile == MoveProfile.Linear && legs[n].T0 - legs[n - 1].T1 < 0.01) n++;
            float join = t0 + Mathf.Min(0.6f, 0.4f * (Mathf.Min((float)legs[n - 1].T1, caught) - t0)); if (join - t0 < 0.15f) return null;
            Vector2 At(float t) { var q = PlaybackEvaluator.FielderAt(play, who, t).Pos; return new Vector2((float)q.X, (float)q.Y); }
            const int N = 24; var at = new Vector2[N + 1]; var len = new float[N + 1]; at[0] = At(t0);   // 元の道の、前半の形と道のり
            for (int i = 1; i <= N; i++) { at[i] = At(Mathf.Lerp(t0, join, i / (float)N)); len[i] = len[i - 1] + (at[i] - at[i - 1]).magnitude; }
            float total = len[N], span = join - t0 + read; if (total < 0.3f) return null;
            float v1 = Mathf.Min((At(join + 0.03f) - At(join - 0.03f)).magnitude / 0.06f, 2.9f * total / span);
            // 途中で遅くしない（遅くなると体が起き、また走り出すときに腰が自由落下より速く沈んだ）
            float v0 = Mathf.Min(ReadStepMps(play, t0, at[0], (at[N] - at[0]).normalized), Mathf.Max(0.5f * total / span, 0.5f * (3f * total / span - v1)));
            var path = new List<PlaybackMove>(); float start = t0 - read, last = start;
            while (last < join - 1e-3f)
            {
                float t = Mathf.Min(join, last + RsStepS), k = (t - start) / span, k2 = k * k, k3 = k2 * k, s = Mathf.Clamp(v0 * span * (k3 - 2f * k2 + k) + total * (3f * k2 - 2f * k3) + v1 * span * (k3 - k2), 0f, total);
                int i = 1; while (i < N && len[i] < s) i++; var p = Vector2.Lerp(at[i - 1], at[i], len[i] - len[i - 1] < 1e-5f ? 1f : (s - len[i - 1]) / (len[i] - len[i - 1]));
                path.Add(new PlaybackMove(last, t, new PlaybackVec(p.x, p.y), MoveProfile.Linear)); last = t;
            }
            foreach (var leg in legs) if (leg.T1 > join + 1e-3) path.Add(leg.T0 < join ? leg with { T0 = join } : leg);
            return path;
        }

        private static Dictionary<FieldPosition, IReadOnlyList<PlaybackMove>> CopyMoves(PlaybackPlay play) { var m = new Dictionary<FieldPosition, IReadOnlyList<PlaybackMove>>(); foreach (var kv in play.Moves) m[kv.Key] = kv.Value; return m; }

        /// <summary>【テスト用】動き出しの道を組み直したプレー。</summary>
        internal PlaybackPlay ReadStepsPathForTest(PlaybackPlay play) => ReadStepsPath(play);
    }
}
