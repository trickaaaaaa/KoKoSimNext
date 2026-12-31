using System.Collections.Generic;
using KokoSim.Engine.Career;

namespace KokoSim.Unity.Shell
{
    /// <summary>
    /// 監督成長の節目（設計書04 §1.1b・issue #612）の文言の単一ソース。
    /// 年に複数の節目が起きても<b>語るのは1件</b>にする（クリックを増やさない）。
    /// 選ばれなかった節目のぶんは、年度のまとめの画面（<see cref="YearSummaryService"/>）に出る。
    /// </summary>
    public static class ManagerGrowthText
    {
        /// <summary>
        /// その年の会話に使う1件を選ぶ。<b>珍しい順・大きい順</b>＝甲子園 &gt; 名伯楽 &gt; 教え子の訪問 &gt;
        /// 名将 &gt; 大敗 &gt; 講習会。同率が無いので決定論（乱数を引かない）。
        /// 名伯楽の別れ（<see cref="ManagerGrowthEventType.MentorFarewell"/>）は別の会話で必ず語るので、ここには渡さない。
        /// </summary>
        public static ManagerGrowthEventType Lead(IReadOnlyList<ManagerGrowthNotice> notices)
        {
            var best = notices[0].Type;
            foreach (var n in notices) if (Rank(n.Type) < Rank(best)) best = n.Type;
            return best;
        }

        private static int Rank(ManagerGrowthEventType t)
        {
            switch (t)
            {
                case ManagerGrowthEventType.KoshienExperience: return 0;
                case ManagerGrowthEventType.MentorCoach: return 1;
                case ManagerGrowthEventType.ProObVisit: return 2;
                case ManagerGrowthEventType.FamousRivalLesson: return 3;
                case ManagerGrowthEventType.LessonFromBigLoss: return 4;
                default: return 5;
            }
        }

        /// <summary>指導力の分野の呼び名（「打撃」「投手」「守備走塁」。会話の {area}・結果行の「○○指導」）。</summary>
        public static string AreaLabel(CoachingArea a)
        {
            switch (a)
            {
                case CoachingArea.Batting: return "打撃";
                case CoachingArea.Pitching: return "投手";
                default: return "守備走塁";
            }
        }

        /// <summary>その分野の指導力の値（結果行を実際に動いた量で書くために前後を測る）。</summary>
        public static double CoachingOf(Manager m, CoachingArea a)
        {
            switch (a)
            {
                case CoachingArea.Batting: return m.CoachingBatting;
                case CoachingArea.Pitching: return m.CoachingPitching;
                default: return m.CoachingDefense;
            }
        }

        /// <summary>
        /// 講習会・大敗の振り返りで「その分野の何を学んだか」の1文（会話の {lesson}）。
        /// 具体的な中身を言い切ることで、指導力がなぜ上がったかが分かる（issue #1483）。
        /// </summary>
        public static string Lesson(CoachingArea a)
        {
            switch (a)
            {
                case CoachingArea.Batting: return "ボールを呼び込む間と、振り出しの順番";
                case CoachingArea.Pitching: return "下半身の使い方と、球数の割り振り";
                default: return "中継の声かけと、先の塁を読む目";
            }
        }

        /// <summary>data/events.yaml のイベントID。</summary>
        public static string EventId(ManagerGrowthEventType t)
        {
            switch (t)
            {
                case ManagerGrowthEventType.KoshienExperience: return "mgr_koshien_experience";
                case ManagerGrowthEventType.MentorCoach: return "mgr_mentor";
                case ManagerGrowthEventType.MentorFarewell: return "mgr_mentor_farewell";
                case ManagerGrowthEventType.ProObVisit: return "mgr_pro_ob";
                case ManagerGrowthEventType.FamousRivalLesson: return "mgr_rival_lesson";
                default: return "coaching_seminar";   // 講習会は実ゲームでは冬に本人へ聞く（年度末の総括には載らない）
            }
        }

        /// <summary>大敗からの学びの会話（その試合でいちばん悪かった分野で分かれる・issue #3571）。</summary>
        public static string BigLossEventId(CoachingArea a)
            => a == CoachingArea.Batting ? "mgr_big_loss_batting" : a == CoachingArea.Pitching ? "mgr_big_loss_pitching" : "mgr_big_loss_defense";

        /// <summary>節目の見出し（何があった年か。通知フィードの頭）。</summary>
        public static string Title(ManagerGrowthEventType t)
        {
            switch (t)
            {
                case ManagerGrowthEventType.KoshienExperience: return KokoSim.Engine.Season.DisplayNames.Current.Koshien + "の経験";
                case ManagerGrowthEventType.MentorCoach: return "名伯楽との出会い";
                case ManagerGrowthEventType.MentorFarewell: return "名伯楽との別れ";
                case ManagerGrowthEventType.ProObVisit: return "教え子の訪問";
                case ManagerGrowthEventType.FamousRivalLesson: return "名将との一戦";
                case ManagerGrowthEventType.LessonFromBigLoss: return "大敗からの学び";
                default: return "指導者講習会";
            }
        }

        /// <summary>年度のまとめの札に出す短い名前（「大敗からの学び」）。</summary>
        public static string ShortTitle(ManagerGrowthEventType t)
            => t == ManagerGrowthEventType.MentorCoach ? "名伯楽" : t == ManagerGrowthEventType.CoachingSeminar ? "講習会" : Title(t);

        /// <summary>
        /// そのイベントで動いた能力を並べる（「打撃指導」「＋3」）。<b>年度末の自然な伸び・名声・部費の決算は混ぜない</b>（issue #3571。
        /// 1年分の動きは年度のまとめの画面 <see cref="YearSummaryService"/> が出す）。丸めて0になる動きは出さない。
        /// </summary>
        public static IReadOnlyList<(string Label, string Value)> Items(ManagerSkillChange moved)
        {
            var items = new List<(string, string)>();
            void Add(string label, double v)
            {
                if (System.Math.Abs(v) < 0.5) return;
                items.Add((label, (v >= 0 ? "＋" : "−") + System.Math.Round(System.Math.Abs(v)).ToString("0")));
            }
            Add("打撃指導", moved.Batting);
            Add("投手指導", moved.Pitching);
            Add("守備指導", moved.Defense);
            Add("采配", moved.Tactical);
            Add("育成眼", moved.TalentEye);
            return items;
        }

        /// <summary>通知フィードの1行（「大敗からの学び（投手指導 ＋3）」）。動かなかったら見出しだけ。</summary>
        public static string Feed(ManagerGrowthNotice n)
        {
            var items = Items(n.Moved);
            if (items.Count == 0) return Title(n.Type) + "。";
            var parts = new List<string>();
            foreach (var (label, value) in items) parts.Add(label + " " + value);
            return Title(n.Type) + "（" + string.Join("・", parts) + "）";
        }

        /// <summary>会話の最終行に出す結果行（監督指示 2026-08-19）。「投手指導が ＋3 上がった！」。動かなかったら null（結果行なし）。</summary>
        public static PresentedEffect Effect(ManagerGrowthNotice n)
        {
            var items = Items(n.Moved);
            if (items.Count == 0) return null;
            var parts = new List<string>();
            foreach (var (label, value) in items) parts.Add(label + "が " + value);
            return PresentedEffect.Good(string.Join("、", parts) + " 上がった！");
        }
    }
}
