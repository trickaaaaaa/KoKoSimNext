using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline.Playback;
using UnityEngine;

namespace KokoSim.Unity.Match
{
    /// <summary>
    /// 横へそれた本塁への送球を捕った捕手が、本塁へ滑り込みながらグラブを伸ばしてタッチする（issue #3550）。
    /// 走って戻って立ったまま触ると「もっさりして緩慢」（オーナー指摘 2026-12-31「もっと必死に」）なので、内野手の滑り込んで捕る動き
    /// （<see cref="StartSlide"/>・design-18 §4.5-㊵）の体をそのまま使い、捕る代わりに触る。触る時刻は判定のまま。
    /// 間が短い（本塁の近くで捕った）ときは滑らず、踏み込んで触る従来の収録（<see cref="DefenderTagOut"/>）に任せる。
    /// </summary>
    public sealed partial class DuelStageRig
    {
        /// <summary>滑り込むのに要る、捕ってからタッチまでの秒の下限（これより短いと、切り返してから滑る間が無い）。</summary>
        private const float OlSlideMinSeconds = 0.56f;
        /// <summary>触ってから滑る距離[m]と、触る高さ[m]（滑り込む走者の足）、触ったまま止まっている秒。</summary>
        private const float OlGlideM = 0.20f, OlTagHeightM = 0.22f, OlHoldSeconds = 0.7f;

        /// <summary>アウトのとき、グラブが触る所へ先に着いて待っている秒（走者の足がそこへ滑り込んで来る）。</summary>
        private const float OlGloveFirstSeconds = 0.08f;

        /// <summary>検査・見比べ用: 滑り込みを出さない。</summary>
        internal static bool OffLineSlideOff;

        private void PlanOffLineTag(PlaybackPlay play)
        {
            if (_sl != null || OffLineSlideOff) return;
            foreach (var e in _tagEvents)
            {
                if (!e.OffLine || e.TTag - e.TCatch < OlSlideMinSeconds) continue;
                var a = FielderActor(e.Pos); if (a?.Animator == null) continue;
                var at = new Vector2(e.RunnerAt.x, e.RunnerAt.z);
                var from = SlFielderAt(play, e.Pos, e.TCatch);
                var dir = (at - from).normalized; if (dir.sqrMagnitude < 0.5f) continue;
                // 体を開く側: 滑る下半身の収録が、進む向きの左（右投げ）へ胸を開く形なので、それに合わせる
                var side = new Vector2(-dir.y, dir.x) * MirrorSign(a);
                var s = StartSlide(play, a, e.Pos, SlideResult.Tag, e.TTag - (e.HomeOut ? OlGloveFirstSeconds : 0f), at, dir, OlTagHeightM, 0f, 1f, side, OlGlideM);
                if (s == null) return;
                s.Hold = OlHoldSeconds;
                s.PoseEnd = s.TimeOf(SlOutTo);
                s.BackFrom = s.TimeOf(SlOutFrom); s.BackTo = s.PoseEnd;
                s.FootFrom = s.BackFrom; s.FootTo = s.BackFrom + 0.3f;
                return;
            }
        }
    }
}
