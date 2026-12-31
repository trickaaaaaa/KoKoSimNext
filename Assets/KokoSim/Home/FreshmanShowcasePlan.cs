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
    /// 全員同じ見せ方にする＝当たり外れの差を付けない（2026-12-30 オーナー決定「新入生は全員が宝」）。
    /// </summary>
    public static class FreshmanShowcasePlan
    {
        /// <summary>名簿の1行・能力の1つが出てくる長さ[秒]。</summary>
        public const float RowSec = 0.26f, ItemSec = 0.28f;

        /// <summary>カーソルがこの秒数だけ止まったら開く（通り過ぎただけの部員は開かない）。</summary>
        public const float DwellSec = 0.12f;

        /// <summary>名簿の <paramref name="row"/> 行目（0＝いちばん上）が出始める時刻[秒]。</summary>
        public static float RowAt(int row) => 0.12f + 0.055f * row;

        /// <summary>名簿が出そろう時刻[秒]。</summary>
        public static float ListSec(int count) => RowAt(count - 1) + RowSec;

        /// <summary>
        /// 能力の紙の <paramref name="item"/> 番目が出始める時刻[秒]。最初の4つ（打撃力・走力・守備力・投手力）は
        /// 1つずつ目で追える間隔、残りはまとめて続く。
        /// </summary>
        public static float ItemAt(int item) => item < 4 ? 0.12f * item : 0.50f + 0.012f * (item - 4);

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
