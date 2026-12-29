// ViewModel層（設計書06 §3.2b）。選手1人の公式戦を、自校の戦績（MatchRecordBook）から引いて並べる。
// 選手一覧の［成績］「公式戦の歩み」と、選手分析の試合の表が同じ所を通る（issue #3454）。UnityEngine 非依存。
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;
using KokoSim.Unity.MatchResult;

namespace KokoSim.Unity.Players
{
    /// <summary>選手が出た公式戦1試合。</summary>
    public sealed class OfficialGame
    {
        public MatchRecord Record;
        public GameAppearance Appearance;
        /// <summary>その試合当時の学年。</summary>
        public int GradeYear;
    }

    /// <summary>「公式戦の歩み」の大会1つぶん（見出し＋試合の行）。</summary>
    public sealed class CareerCup
    {
        public int GradeYear;
        public string Title = "";
        /// <summary>学校の結果（「2回戦敗退」）。大会の結果の記録が無ければ勝敗の数（「1勝2敗」）。</summary>
        public string Result = "";
        /// <summary>当時の背番号（0＝記録が無い）。</summary>
        public int UniformNumber;
        /// <summary>その大会の成績（打率・打点・防御率・奪三振のうち、記録のある側だけ）。</summary>
        public List<StatCell> Summary = new List<StatCell>();
        /// <summary>試合（新しい順）。</summary>
        public List<CareerGameRow> Games = new List<CareerGameRow>();
    }

    /// <summary>「公式戦の歩み」の1試合1行。</summary>
    public sealed class CareerGameRow
    {
        public string Date = "";
        public string Round = "";
        /// <summary>相手の校名（列が狭いので「高校」は付けない）。</summary>
        public string Opponent = "";
        public string Score = "";
        public GameOutcome Outcome;
        public AppearanceView Appearance = new AppearanceView();
        public List<MatchResultPaCell> PlateAppearances = new List<MatchResultPaCell>();
        public IReadOnlyList<MatchRecordPitcher> Pitching = new MatchRecordPitcher[0];
        public MatchRecord Record;
    }

    public static class OfficialCareer
    {
        private static readonly CultureInfo Ci = CultureInfo.InvariantCulture;

        /// <summary>
        /// 選手が出た公式戦（古い順）。記録は選手を<b>名前</b>で持つので、いまの学年から逆算した在籍年度だけを見る
        /// ＝同じ名前の卒業生の試合を拾わない。出ていない試合・詳細の無い試合は挙げない。
        /// </summary>
        /// <param name="records">自校の戦績（<see cref="MatchRecordBook.ForSchool"/>）。</param>
        /// <param name="currentYear">いまの年度（<c>GameClock.YearIndex</c>）。</param>
        public static List<OfficialGame> GamesOf(IEnumerable<MatchRecord> records, string name, int grade, int currentYear)
        {
            var games = new List<OfficialGame>();
            foreach (var r in records)
            {
                var then = grade - (currentYear - r.Year);
                if (then < 1 || then > grade) continue;
                var a = GameAppearance.Find(r, name);
                if (a != null) games.Add(new OfficialGame { Record = r, Appearance = a, GradeYear = then });
            }
            return games;
        }

        /// <summary>
        /// 「公式戦の歩み」。大会ごとに区切り、新しい順。秋（地区予選〜神宮）と春は1つにまとめる
        /// （大会別の成績と同じ区切り）。夏の県大会と全国大会、春の全国大会は別。
        /// </summary>
        /// <param name="records">自校の戦績（勝敗の数は、本人が出ていない試合も数える）。</param>
        /// <param name="history">歴代大会結果。</param>
        /// <param name="number">当時の背番号を引く（学年・年度・区切り。0＝記録が無い）。</param>
        /// <param name="earnedRuns">その試合の自責点（記録が無ければ null）。</param>
        public static List<CareerCup> Cups(IReadOnlyList<MatchRecord> records, IReadOnlyList<OfficialGame> games,
            IEnumerable<TournamentHistoryEntry> history, System.Func<int, int, CupSeason, int> number,
            System.Func<MatchRecord, int?> earnedRuns)
        {
            var cups = new List<CareerCup>();
            foreach (var g in games.GroupBy(x => (x.Record.Year, Season: SeasonOf(x.Record.Kind))).Reverse())
            {
                var list = g.Reverse().ToList();
                cups.Add(new CareerCup
                {
                    GradeYear = list[0].GradeYear,
                    Title = TitleOf(g.Key.Season),
                    Result = ResultOf(records, history, g.Key.Year, g.Key.Season),
                    UniformNumber = number(list[0].GradeYear, g.Key.Year, g.Key.Season),
                    Summary = SummaryOf(list, earnedRuns),
                    Games = list.Select(RowOf).ToList(),
                });
            }
            return cups;
        }

        /// <summary>歩みの区切り。</summary>
        public enum CupSeason { SummerPref, SummerKoshien, Autumn, Senbatsu, Spring }

        public static CupSeason SeasonOf(TournamentKind kind) => kind switch
        {
            TournamentKind.Summer => CupSeason.SummerPref,
            TournamentKind.SummerKoshien => CupSeason.SummerKoshien,
            TournamentKind.SenbatsuKoshien => CupSeason.Senbatsu,
            TournamentKind.AutumnDistrict or TournamentKind.Autumn or TournamentKind.Regional or TournamentKind.Jingu => CupSeason.Autumn,
            TournamentKind.SpringDistrict or TournamentKind.Spring or TournamentKind.SpringRegional => CupSeason.Spring,
            _ => throw new System.ArgumentOutOfRangeException(nameof(kind), kind, "未対応の大会種別"),
        };

        /// <summary>大会別アーカイブの枠。春季大会は枠が無い（Q66）＝null。</summary>
        public static TournamentSlot? SlotOf(CupSeason s) => s switch
        {
            CupSeason.SummerPref => TournamentSlot.SummerPref,
            CupSeason.SummerKoshien => TournamentSlot.SummerKoshien,
            CupSeason.Autumn => TournamentSlot.Autumn,
            CupSeason.Senbatsu => TournamentSlot.Senbatsu,
            _ => (TournamentSlot?)null,
        };

        private static string TitleOf(CupSeason s) => s switch
        {
            CupSeason.SummerPref => "夏の県大会",
            CupSeason.SummerKoshien => "夏の" + DisplayNames.Current.Koshien,
            CupSeason.Autumn => "秋の大会",
            CupSeason.Senbatsu => "春の" + DisplayNames.Current.Senbatsu,
            _ => "春の大会",
        };

        private static string ResultOf(IReadOnlyList<MatchRecord> records, IEnumerable<TournamentHistoryEntry> history, int year, CupSeason season)
        {
            // 1つの大会だけの区切りは、歴代大会結果の「2回戦敗退」。いくつかの大会をまとめた区切りと、まだ終わっていない大会は勝敗の数
            if (season is CupSeason.SummerPref or CupSeason.SummerKoshien or CupSeason.Senbatsu)
                foreach (var e in history)
                    if (e.Year == year && SeasonOf(e.Kind) == season) return TournamentResultLabel.For(e);
            int won = 0, lost = 0, drawn = 0;
            foreach (var r in records)
            {
                if (r.Year != year || SeasonOf(r.Kind) != season) continue;
                if (r.Won) won++; else if (r.Lost) lost++; else drawn++;
            }
            return won + "勝" + lost + "敗" + (drawn > 0 ? drawn + "分" : "");
        }

        private static List<StatCell> SummaryOf(List<OfficialGame> games, System.Func<MatchRecord, int?> earnedRuns)
        {
            var cells = new List<StatCell>();
            var batting = games.Where(g => g.Appearance.Batting != null).Select(g => g.Appearance.Batting).ToList();
            if (batting.Any(b => b.AtBats > 0 || b.WalksHbp > 0 || b.Rbi > 0))
            {
                var atBats = batting.Sum(b => b.AtBats);
                cells.Add(new StatCell("打率", atBats > 0 ? MatchResultState.AvgText(batting.Sum(b => b.Hits), atBats) : "—"));
                cells.Add(new StatCell("打点", batting.Sum(b => b.Rbi).ToString(Ci)));
            }

            var mound = games.Where(g => g.Appearance.Pitching.Count > 0).ToList();
            if (mound.Count == 0) return cells;
            var outs = mound.Sum(g => g.Appearance.Pitching.Sum(p => p.Outs));
            var earned = mound.Select(g => earnedRuns(g.Record)).ToList();
            // 自責点の記録が1試合でも欠けていれば、合わない防御率を出さない
            if (earned.All(e => e.HasValue))
                cells.Add(new StatCell("防御率", outs > 0 ? (earned.Sum(e => e.Value) * 27.0 / outs).ToString("0.00", Ci) : "—"));
            cells.Add(new StatCell("奪三振", mound.Sum(g => g.Appearance.Pitching.Sum(p => p.StrikeOuts)).ToString(Ci)));
            return cells;
        }

        private static CareerGameRow RowOf(OfficialGame g)
        {
            var r = g.Record;
            return new CareerGameRow
            {
                Date = r.Month > 0 ? r.Month + "/" + r.Day : "",
                Round = r.RoundName,
                // 相手校は記録した時点の名前＝改名（issue #946）は今の名前へ引き直す（戦績タブと同じ）
                Opponent = SchoolNames.Stem(KokoSim.Unity.Shell.NationService.DisplayName(r.OpponentId, r.OpponentName)),
                Score = r.OwnRuns + "-" + r.OpponentRuns,
                Outcome = r.Won ? GameOutcome.Win : r.Lost ? GameOutcome.Loss : GameOutcome.Draw,
                Appearance = AppearanceView.Of(g.Appearance),
                PlateAppearances = g.Appearance.PlateAppearances
                    .Select(c => new MatchResultPaCell { Text = MatchResultState.PaText(c), Kind = MatchResultState.PaKind(c.Result) }).ToList(),
                Pitching = g.Appearance.Pitching,
                Record = r,
            };
        }
    }
}
