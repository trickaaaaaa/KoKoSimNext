// ViewModel層（設計書24 §14・issue #1959「選手分析」画面）。選手詳細（PlayerDetailState）の
// 能力レーダー・ヘッダーはそのまま再利用し、実績（試合の結果）だけを新しい分析エンジン
// （Analytics/Metrics・MetricCalculator）から読む。計算はここに書かない＝MetricCatalog の式を呼ぶだけ。
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Analytics;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Analytics.Metrics;
using KokoSim.Engine.Analytics.Splits;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;
using KokoSim.Unity.Players;
using KokoSim.Unity.Shell;

namespace KokoSim.Unity.Analytics
{
    /// <summary>範囲（画面の見せ方。設計書24 §14「通算／公式戦通算／大会別」）。</summary>
    public enum AnalyticsScopeSelection { Career, Official, Tournament }

    /// <summary>大会別の選択肢1件（選手が実際に記録を持つ年×大会種別だけを挙げる）。</summary>
    public sealed class PlayerAnalyticsTournamentOption
    {
        public string Label = "";
        public int Year;
        public TournamentKind Kind;
    }

    /// <summary>選手分析画面の一式（スナップショット）。選手・範囲が変わったときだけ作り直す。</summary>
    public sealed class PlayerAnalyticsView
    {
        // ヘッダー（設計書24 §12 判断9: 顔・ポジションは出さない。背番号は出す）。
        public string Number = "—";
        public string Name = "";
        public int GradeYear;
        public string SchoolName = "";
        public string OverallGrade = "D";
        /// <summary>主要能力5つ（ミート・パワー・走力・肩・守備）。選手詳細と同じ値（能力の変換式は変えない＝不変条件1）。</summary>
        public List<AbilityBar> HeaderAbilities = new List<AbilityBar>();
        /// <summary>能力バランス（レーダー）。選手詳細と同じ軸・同じ値。</summary>
        public List<RadarAxis> Radar = new List<RadarAxis>();

        /// <summary>打者/投手の記録がある（通算。範囲を変えてもタブの出し分けは変わらない）。</summary>
        public bool HasBatting;
        public bool HasPitching;

        public AnalyticsCoefficients Coefficients = new AnalyticsCoefficients();
        /// <summary>選択中の範囲・切り口無しでの野手指標（MetricId → 値）。</summary>
        public Dictionary<string, MetricValue> Batter = new Dictionary<string, MetricValue>();
        /// <summary>選択中の範囲・切り口無しでの投手指標（MetricId → 値）。</summary>
        public Dictionary<string, MetricValue> Pitcher = new Dictionary<string, MetricValue>();
        /// <summary>対戦分析（対右／対左／得点圏／対強豪／対弱小）の打率（A12）。切り口ID→値。</summary>
        public Dictionary<string, MetricValue> SplitAverage = new Dictionary<string, MetricValue>();

        /// <summary>
        /// 旧カウンタ（犠打・犠飛・1試合最多・最高初速）。通算／公式戦通算だけで出せる
        /// （大会別の学年×大会枠キーと新しい「年×大会種別」の選択が単純に対応しないため）。
        /// 無ければ空＝画面は「-」。
        /// </summary>
        public Dictionary<string, string> Legacy = new Dictionary<string, string>();

        public List<PlayerAnalyticsTournamentOption> TournamentOptions = new List<PlayerAnalyticsTournamentOption>();
    }

    /// <summary>
    /// 選手分析画面の状態。選手詳細（PlayerDetailState）をそのまま内部で使い、ヘッダー・能力バランスの
    /// 計算を重複させない。実績は MetricCalculator（設計書24）から読む。
    /// </summary>
    public sealed class PlayerAnalyticsState
    {
        private static readonly string[] HeaderAbilityLabels = { "ミート", "パワー", "走力", "肩", "守備" };
        private static readonly AnalyticsCoefficients Coefficients = new AnalyticsCoefficients();
        private static readonly MetricCatalog Catalog = MetricCatalog.Default;

        private readonly PlayerDetailState _detail = new PlayerDetailState();

        public int Count => RosterService.Active.Count;

        public PlayerAnalyticsView BuildView(int index, AnalyticsScopeSelection scope, int tournamentOptionIndex)
        {
            var detail = _detail.BuildView(index);
            var roster = RosterService.Active;
            if (roster.Count == 0) return new PlayerAnalyticsView();
            index = System.Math.Max(0, System.Math.Min(index, roster.Count - 1));
            var p = roster[index];

            var view = new PlayerAnalyticsView
            {
                Number = detail.Number,
                Name = detail.Name,
                GradeYear = detail.GradeYear,
                SchoolName = TopBarMeters.SchoolDisplayName(),
                OverallGrade = detail.OverallGrade,
                Radar = detail.Radar,
                HasBatting = detail.CareerStatsFull.HasBatting,
                HasPitching = detail.CareerStatsFull.HasPitching,
                Coefficients = Coefficients,
            };
            foreach (var label in HeaderAbilityLabels)
            {
                var bar = detail.FielderAbilities.FirstOrDefault(a => a.Label == label);
                if (bar != null) view.HeaderAbilities.Add(bar);
            }

            var options = BuildTournamentOptions(p.Id);
            view.TournamentOptions = options;

            var key = new PlayerKey(MatchRecordBook.ManagerKey, p.Id);
            AnalyticsScope baseScope;
            if (scope == AnalyticsScopeSelection.Official) baseScope = AnalyticsScope.Official;
            else if (scope == AnalyticsScopeSelection.Tournament && options.Count > 0)
            {
                var opt = options[System.Math.Max(0, System.Math.Min(tournamentOptionIndex, options.Count - 1))];
                baseScope = AnalyticsScope.Tournament(opt.Year, opt.Kind);
            }
            // 大会別を選んだが記録のある大会が1つも無い（練習試合だけ・記録開始前の大会だけ）。通算へ落とすと
            // 通算の値が「大会別」の顔で出るので、どの試合にも当たらない範囲で引いて全部「-」にする。
            // 年度は1始まり（YearIndex）なので 0 はどの試合とも一致しない。
            else if (scope == AnalyticsScopeSelection.Tournament) baseScope = AnalyticsScope.Tournament(0, default);
            else baseScope = AnalyticsScope.Career;

            var calc = new MetricCalculator(GameSession.Current.Analytics, GameSession.Current.Stats, Coefficients, Catalog);
            var team = roster.Select(r => new PlayerKey(MatchRecordBook.ManagerKey, r.Id)).ToList();
            var query = new AnalyticsQuery(key) { Scope = baseScope };

            foreach (var v in calc.EvaluateAll(MetricSubject.Batter, query, team)) view.Batter[v.MetricId] = v;
            foreach (var v in calc.EvaluateAll(MetricSubject.Pitcher, query, team)) view.Pitcher[v.MetricId] = v;

            // 対戦分析（設計書24 §14）: 対右／対左／得点圏／対強豪／対弱小の打率（値の横に分母。順位は出さない）。
            foreach (var (id, split) in new[]
            {
                ("G3", AnalyticsSplits.VsRightPitcher), ("G4", AnalyticsSplits.VsLeftPitcher),
                ("G8", AnalyticsSplits.ScoringPosition), ("G1", AnalyticsSplits.VsStrong), ("G2", AnalyticsSplits.VsWeak),
            })
                view.SplitAverage[id] = calc.Evaluate("A12", query with { Splits = new[] { split } });

            // 旧カウンタ（犠打・犠飛・1試合最多・最高初速）。通算／公式戦通算だけ（上の注記）。
            var legacy = scope == AnalyticsScopeSelection.Official ? detail.OfficialStatsFull
                : scope == AnalyticsScopeSelection.Career ? detail.CareerStatsFull : null;
            if (legacy != null)
                foreach (var cell in legacy.Batting)
                    view.Legacy[cell.Label] = cell.Value + cell.Unit;

            return view;
        }

        /// <summary>選手が実際に記録を持つ（年×大会種別）の一覧。新しい順。記録（§9）が無い旧セーブ・
        /// 記録開始前の大会は挙がらない（R3）。</summary>
        private static List<PlayerAnalyticsTournamentOption> BuildTournamentOptions(int playerId)
        {
            var seen = new HashSet<(int Year, TournamentKind Kind)>();
            var list = new List<PlayerAnalyticsTournamentOption>();
            foreach (var g in GameSession.Current.Analytics.Games)
            {
                var h = g.Header;
                if (h.SchoolId != MatchRecordBook.ManagerKey || h.Kind is not { } kind) continue;
                if (!h.OwnGrades.ContainsKey(playerId)) continue;
                if (!seen.Add((h.Year, kind))) continue;
                list.Add(new PlayerAnalyticsTournamentOption { Year = h.Year, Kind = kind, Label = TournamentLabel(h.Year, kind) });
            }
            list.Reverse();   // Games は積んだ順＝古い順なので、逆順で新しい順にする。
            return list;
        }

        private static string TournamentLabel(int year, TournamentKind kind)
        {
            var calendarYear = SeasonClock.TournamentCalendarYear(kind, year);
            var name = TournamentKindNames.IsPrefectural(kind)
                ? TournamentKindNames.Of(kind) + " " + PrefectureNames.ShortOf(NationService.PrefectureId)
                : TournamentKindNames.Of(kind);
            return calendarYear + "年 " + name;
        }
    }
}
