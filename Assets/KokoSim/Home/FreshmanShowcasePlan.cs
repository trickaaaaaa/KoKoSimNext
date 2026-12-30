using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Season;
using KokoSim.Unity.Players;
using KokoSim.Unity.Shell;

namespace KokoSim.Unity.Home
{
    /// <summary>
    /// 新入部員のお披露目の時間割と中身（表示だけ・選手の能力や乱数には触れない）。
    /// 名札は下の段から順に降り、最後の1枚（いちばん上の段）だけ溜めて落ちる。全員同じ演出にする＝
    /// 当たり外れの差を付けない（2026-12-30 オーナー決定「新入生は全員が宝」）。
    /// </summary>
    public static class FreshmanShowcasePlan
    {
        // ── 名札が降ってくる場面[秒] ──
        public const float FallSec = 0.40f;
        public const float LastFallSec = 0.56f;
        /// <summary>落ち始めてから着くまでの割合（残りは跳ね返り）。</summary>
        public const float LandAt01 = 0.62f;
        private const float FirstDrop = 0.35f;
        private const float LastHold = 0.52f;
        private const float LitHold = 1.15f;

        // ── 1人を開く場面[秒] ──
        /// <summary>打撃力・走力・守備力・投手力のリールが止まる時刻。</summary>
        public static readonly float[] ReelStops = { 0.42f, 0.57f, 0.72f, 0.87f };
        /// <summary>一番の武器が出る時刻。</summary>
        public const float GemAt = 1.50f;
        /// <summary>能力の紙に替わる時刻。</summary>
        public const float SheetAt = 2.50f;

        /// <summary>カーソルがこの秒数だけ止まったら開く（通り過ぎただけの部員は開かない）。</summary>
        public const float DwellSec = 0.12f;

        /// <summary>落ち始める時刻。<paramref name="order"/> は落ちる順（0＝いちばん下の段）。だんだん速くなる。</summary>
        public static float DropStart(int order, int count)
        {
            var t = FirstDrop;
            for (var k = 0; k < order; k++) t += System.Math.Max(0.07f, 0.13f - 0.008f * (k + 1));
            return order == count - 1 ? t + LastHold : t;
        }

        public static float FallSecOf(int order, int count) => order == count - 1 ? LastFallSec : FallSec;

        /// <summary>名札が着く時刻。</summary>
        public static float LandTime(int order, int count) => DropStart(order, count) + FallSecOf(order, count) * LandAt01;

        /// <summary>名簿と右の1人の画面へ移る時刻（最後の1枚が着いて、全員が虹に変わった後）。</summary>
        public static float MainTime(int count) => LandTime(count - 1, count) + LitHold;

        /// <summary>名札の高さ（0＝置き場所・負＝上）。落ちて、少し跳ねて、止まる。</summary>
        public static float FallY(float t01, float from, float bounce)
        {
            if (t01 <= 0f) return -from;
            if (t01 >= 1f) return 0f;
            if (t01 < LandAt01) { var u = t01 / LandAt01; return -from * (1f - (float)System.Math.Pow(u, 2.2)); }
            var b = (t01 - LandAt01) / (1f - LandAt01);
            return -bounce * 4f * b * (1f - b);
        }

        /// <summary>お披露目する部員＝在籍の1年生（名簿の並び順）。</summary>
        public static List<PlayerRow> Freshmen()
            => new PlayerListState().BuildView().Rows.Where(r => r.GradeYear == 1).OrderBy(r => r.Index).ToList();

        /// <summary>この部員がスカウトで来た子なら、思い出す手がかりと交わした約束。違えば null。</summary>
        public static ScoutRecall Scouted(PlayerRow row)
        {
            var p = new PlayerListState().At(row.Index);
            var c = ScoutService.JoinedCandidateOf(p);
            if (c == null) return null;
            var recall = new ScoutRecall
            {
                Hometown = PrefectureNames.JapaneseOf(c.PrefectureId),
                Visits = c.Visits,
                Blurb = ScoutModel.BlurbText(c, ScoutBlurbPhrasesProvider.Default),
            };
            if (p.PromiseStatus == ScoutPromiseStatus.None) return recall;
            recall.Promise = ScoutPromises.Label(p.Promise);
            recall.PromiseBroken = p.PromiseStatus == ScoutPromiseStatus.Broken;
            recall.PromiseNote = p.PromiseStatus == ScoutPromiseStatus.Active ? ScoutPromises.DeadlineLabel(p.Promise)
                : recall.PromiseBroken ? "破った" : "守った";   // 寮の約束は入部した日に決着している
            return recall;
        }

        /// <summary>
        /// その部員の一番の武器＝画面に出る個別能力のうち最も高いもの（同点は並びの先）。守備位置や投手向きは示さない。
        /// </summary>
        public static AbilityBar Gem(PlayerDetailView v)
        {
            AbilityBar best = null;
            foreach (var a in v.FielderAbilities.Concat(v.PitcherAbilities))
                if (best == null || a.Value > best.Value) best = a;
            return best;
        }
    }

    /// <summary>スカウトで来た子を思い出す手がかり（秋から冬にスカウト画面で見ていた物）と、交わした約束。</summary>
    public sealed class ScoutRecall
    {
        public string Hometown = "";
        public int Visits;
        public string Blurb = "";
        /// <summary>約束の短い名前（約束が無ければ空）。</summary>
        public string Promise = "";
        /// <summary>約束の期限。決着していれば「守った」「破った」。</summary>
        public string PromiseNote = "";
        public bool PromiseBroken;
    }
}
