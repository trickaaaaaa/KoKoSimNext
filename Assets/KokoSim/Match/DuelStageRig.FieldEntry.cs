using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline.Playback;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 対決ビューから守備ビューへ移るときの、投手・捕手の立ち位置のずれ（design-18 §4.5-54）。
    /// 以前は切り替わってから0.3秒で消していたので、投手が最大で秒速24mで滑っていた。いまは、その野手が最初に動く区間の走りに混ぜて消す。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>ずれを混ぜた走りの、平均の速さの上限[m/s]。これで着けない分は、カメラが切り替わる瞬間に寄せておく。</summary>
        private const float EntryMaxAverageMps = 6.0f;
        /// <summary>走り出しのこの秒数前から、足を運び始める[s]。</summary>
        private const float EntryLeadSeconds = 0.4f;
        /// <summary>球に触る前に、ずれを消し終えておく余裕[s]。</summary>
        private const float EntrySettleSeconds = 0.05f;

        /// <summary>ずれを消す区間を決める。最初に動く区間（球に触るならその前まで）。動かず球にも触らない野手は、立っている所のままにする。</summary>
        private void PlanEntry(PlaybackPlay play, FieldPosition pos, float t0, ref FielderMotion m)
        {
            m.EntryT0 = t0; m.EntryT1 = float.PositiveInfinity;
            if (m.Entry.sqrMagnitude < 1e-4f) return;
            if (play.Moves != null && play.Moves.TryGetValue(pos, out var legs) && legs != null)
                foreach (var g in legs)
                    if (g.T1 > t0 + EntrySettleSeconds) { m.EntryT0 = Mathf.Max(t0, (float)g.T0 - EntryLeadSeconds); m.EntryT1 = (float)g.T1; break; }
            float touch = float.PositiveInfinity;
            foreach (var e in _catchEvents) if (e.Pos == pos && e.TCatch > t0) touch = Mathf.Min(touch, e.TCatch - EntrySettleSeconds);
            if (touch < m.EntryT1) { m.EntryT1 = Mathf.Max(touch, t0 + 0.01f); m.EntryT0 = Mathf.Min(m.EntryT0, m.EntryT1 - 0.01f); if (m.EntryT0 > t0 && m.EntryT1 - m.EntryT0 < 0.3f) m.EntryT0 = Mathf.Max(t0, m.EntryT1 - 0.3f); }
            if (float.IsPositiveInfinity(m.EntryT1)) return;
            // 走りと合わせて人の速さを超えるなら、着く所へ向かう線の上で、間に合う位置から始める
            PlaybackVec a = PlaybackEvaluator.FielderAt(play, pos, t0).Pos, b = PlaybackEvaluator.FielderAt(play, pos, m.EntryT1).Pos;
            var goal = new Vector2((float)b.X, (float)b.Y); var here = new Vector2((float)a.X, (float)a.Y);
            m.Entry = goal + Vector2.ClampMagnitude(here + m.Entry - goal, Mathf.Max((here - goal).magnitude, EntryMaxAverageMps * (m.EntryT1 - m.EntryT0))) - here;
        }

        /// <summary>
        /// 時刻 t に残っている立ち位置のずれ[m]。野手を engine の位置へ置くところは、走り・捕球・送球・タッチの窓を問わず
        /// <b>必ずこれを足す</b>（窓の中だけ足さないと、残りが1コマで跳ぶ）。
        /// </summary>
        private static Vector2 EntryOffsetAt(in FielderMotion st, float t)
            => float.IsPositiveInfinity(st.EntryT1) ? st.Entry
                : st.Entry * (1f - (float)PlaybackEvaluator.MoveEase(Mathf.InverseLerp(st.EntryT0, st.EntryT1, t)));

        /// <summary>ずれを消すために動く速さ[m/s]。足の運びに足す。</summary>
        private static Vector2 EntryVelocityAt(in FielderMotion st, float t)
            => (EntryOffsetAt(st, t + LocoSampleDt) - EntryOffsetAt(st, t - LocoSampleDt)) / (2f * LocoSampleDt);
    }
}
