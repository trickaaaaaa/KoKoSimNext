using System;
using System.Collections.Generic;
using KokoSim.Engine.Career;

namespace KokoSim.Unity.Shell
{
    /// <summary>年度のまとめの、監督の能力1行。</summary>
    public sealed class YearSummarySkill
    {
        public string Name;
        /// <summary>絵の名前（ManagementScreen.uss の mn-ic--*・YearSummary.uss の ys-ic--*）。</summary>
        public string Picture;
        /// <summary>年度の始めと終わり（画面に出す整数）。</summary>
        public int Before, After;
        /// <summary>この能力が上がったイベント（「大敗からの学び ＋3」）。</summary>
        public List<string> Marks = new List<string>();
        public int Change => After - Before;
    }

    /// <summary>年度のまとめの、部費の1行[万円]。出るお金は負。</summary>
    public sealed class YearSummaryMoney
    {
        public string Name;
        public int Amount;
    }

    public sealed class YearSummaryView
    {
        /// <summary>「2028年度のまとめ」。</summary>
        public string Title = "";
        public List<YearSummarySkill> Skills = new List<YearSummarySkill>();
        public List<YearSummaryMoney> Money = new List<YearSummaryMoney>();
        public int FundsBefore, FundsAfter;
    }

    /// <summary>
    /// 年度のまとめ（設計書04 §1.1b・issue #3571・オーナー決定 2026-12-31「まとめの画面を1枚」）。3月の総括のあとに、
    /// 監督の1年分の成長と部費の決算を1枚で見せる。それまでは監督イベントの結果の行に混ざっていて、大敗したのに部費が増えたように見えた。
    /// 数字は engine が実際に動かした量の写し（<see cref="ManagerYearLog"/>・<see cref="YearSettlement"/>）。
    /// </summary>
    public static class YearSummaryService
    {
        /// <summary>見せ終わるまで立つ。ホームが会話の消化後に見て、画面を開く。</summary>
        public static bool Pending => View != null;

        public static YearSummaryView View { get; private set; }

        /// <summary>総括の直後に呼ぶ。</summary>
        public static void Raise(int endedYearIndex, ManagerYearLog year, Manager manager, YearSettlement settlement)
        {
            if (year?.Start == null || settlement == null) return;
            View = Build(SeasonClock.SeasonBaseYear + (endedYearIndex - 1), year, manager, settlement);
        }

        public static YearSummaryView Build(int calendarYear, ManagerYearLog year, Manager m, YearSettlement s)
        {
            var v = new YearSummaryView { Title = calendarYear + "年度のまとめ" };
            var now = ManagerYearLog.Snapshot(m);
            var names = new[] { ("打撃指導", "coach_batting"), ("投手指導", "coach_pitching"), ("守備指導", "coach_defense"), ("采配", "tactics"), ("育成眼", "eye"), ("名声", "fame") };
            for (var i = 0; i < names.Length; i++)
            {
                var row = new YearSummarySkill { Name = names[i].Item1, Picture = names[i].Item2, Before = Round(year.Start[i]), After = Round(now[i]) };
                foreach (var mark in year.Marks)
                {
                    var moved = Round(Of(mark.Moved, i));
                    if (moved > 0) row.Marks.Add(ManagerGrowthText.ShortTitle(mark.Type) + " +" + moved);
                }
                v.Skills.Add(row);
            }

            // 端数を持つ額は、足し引きが前後の部費とちょうど合うように後援会へ寄せる（経営の内訳と同じ）。
            v.FundsBefore = (int)Math.Floor(s.Before + 1e-9);
            v.FundsAfter = (int)Math.Floor(s.After + 1e-9);
            void Add(string name, double amount) { if (Round(amount) != 0) v.Money.Add(new YearSummaryMoney { Name = name, Amount = Round(amount) }); }
            Add("学校予算", s.SchoolBudget);
            Add("設備投資", s.Investment);
            Add("後援会", s.Boosters);
            Add("監督契約", s.ManagerContract);
            Add(KokoSim.Engine.Season.DisplayNames.Current.Koshien + "出場", s.KoshienBonus);
            Add("全国優勝", s.TitleBonus);
            Add("大会の報奨", s.Prize);
            Add("合宿", -s.Camps);
            Add("年契約", -s.Contracts);
            var gap = v.FundsAfter - v.FundsBefore;
            foreach (var row in v.Money) gap -= row.Amount;
            if (Math.Abs(gap) <= 2)
            {
                var spare = v.Money.Find(r => r.Name == "後援会") ?? v.Money.Find(r => r.Name == "学校予算");
                if (spare != null) spare.Amount += gap;
            }
            else
            {
                // 足りずに0で止まった年: 払えたのは手元にあった分だけ。出るお金を、実際に払えた額まで縮める。
                foreach (var name in new[] { "合宿", "年契約" })
                {
                    var row = v.Money.Find(r => r.Name == name);
                    if (row == null || gap <= 0) continue;
                    var unpaid = Math.Min(gap, -row.Amount);
                    row.Amount += unpaid;
                    gap -= unpaid;
                }
                v.Money.RemoveAll(r => r.Amount == 0);
            }
            return v;
        }

        private static double Of(ManagerSkillChange c, int i)
            => i == 0 ? c.Batting : i == 1 ? c.Pitching : i == 2 ? c.Defense : i == 3 ? c.Tactical : i == 4 ? c.TalentEye : 0.0;

        private static int Round(double v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);

        /// <summary>見終わった。</summary>
        public static void Clear() => View = null;
    }
}
