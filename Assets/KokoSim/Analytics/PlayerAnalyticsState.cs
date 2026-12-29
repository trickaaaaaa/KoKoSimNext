// ViewModel層（設計書24 §14・選手分析の1画面ダッシュボード。issue #1969／親 #1913 の 2026-12-02 夜の決定）。
// 選手詳細（PlayerDetailState）のヘッダー・能力はそのまま再利用し、実績（試合の結果）だけを分析エンジン
// （Analytics/Metrics・MetricCalculator）から読む。計算はここに書かない＝エンジンの式を呼んで並べるだけ。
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
using KokoSim.Unity.MatchResult;   // AppearanceView / GameOutcome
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

    /// <summary>
    /// 大会別の選択。プレイヤーが選んだ大会（<see cref="Chosen"/>）と、いま1人目に表示している大会を分けて持つ。
    /// 選んだ大会が無い選手では先頭へ寄せて表示するが、選択は書き換えない＝元の選手へ戻れば選んだ大会のまま（#3016）。
    /// 選択肢の添字は選手ごとに違うので（年×大会種別）で覚える（#1995）。
    /// </summary>
    public sealed class PlayerAnalyticsTournamentChoice
    {
        private (int Year, TournamentKind Kind)? _shown;

        /// <summary>プレイヤーが選んだ大会。null＝まだ選んでいない（先頭を出す）。</summary>
        public (int Year, TournamentKind Kind)? Chosen { get; private set; }

        /// <summary>［比較］の2人目に使う大会＝いま1人目に表示している大会。表示していなければ選んだ大会。</summary>
        public (int Year, TournamentKind Kind)? ForCompare => _shown ?? Chosen;

        /// <summary>ドロップダウンで選んだとき。</summary>
        public void Choose(PlayerAnalyticsTournamentOption o) => Chosen = (o.Year, o.Kind);

        /// <summary>描き直しで、実際に表示した大会を控える（null＝大会別でない・選択肢が無い）。</summary>
        public void Show(PlayerAnalyticsTournamentOption o) => _shown = o == null ? ((int, TournamentKind)?)null : (o.Year, o.Kind);
    }

    /// <summary>部員の一覧の1行（背番号・名前・学年だけ。ポジションと投手／野手の区分は出さない）。</summary>
    public sealed class PlayerAnalyticsRosterRow
    {
        public string Number = "—";
        public string Name = "";
        public int GradeYear;
    }

    /// <summary>［一覧］の表1つぶん（issue #2107）。行の <see cref="RosterTableRow.Key"/> は <see cref="People"/> の添字（＝名簿の添字）。</summary>
    public sealed class PlayerAnalyticsListView
    {
        public RosterTable Batting;
        public RosterTable Pitching;
        public List<PlayerAnalyticsRosterRow> People = new List<PlayerAnalyticsRosterRow>();
        /// <summary>部員のだれかが出た大会（新しい順）。大会別のドロップダウンの中身。</summary>
        public List<PlayerAnalyticsTournamentOption> TournamentOptions = new List<PlayerAnalyticsTournamentOption>();
        public int SelectedTournamentIndex = -1;

        public RosterTable Table(RosterTableKind kind) => kind == RosterTableKind.Batting ? Batting : Pitching;
    }

    /// <summary>対戦・場面の表の1行（切り口の名前・打数・打率・OPS）。</summary>
    public sealed class PlayerAnalyticsSplitRow
    {
        public string Name = "";
        public MetricValue Average;
        public MetricValue Ops;
    }

    /// <summary>直近の試合・登板の記録の表の1行（文字はここで整える＝画面は並べるだけ）。</summary>
    public sealed class PlayerAnalyticsGameRow
    {
        public string Date = "";
        public string Tournament = "";
        public string Round = "";
        public string Opponent = "";
        /// <summary>勝敗の種別（見せ方のための値＝勝敗の札の色。2026-12-02 のリデザイン）。</summary>
        public GameOutcome Outcome;
        /// <summary>スコア（自校-相手）。</summary>
        public string Score = "";
        /// <summary>打順・途中出場の種類・就いた位置（issue #3454）。練習試合は記録が無いので null＝空欄。</summary>
        public AppearanceView Appearance;
        public PlayerGameLogRow Row;
    }

    /// <summary>球種別の表の1行（球種名と、その球種で引いた F1〜F14 の値）。</summary>
    public sealed class PlayerAnalyticsPitchTypeRow
    {
        public PitchType Type;
        public string Name = "";
        public Dictionary<string, MetricValue> Values = new Dictionary<string, MetricValue>();
    }

    /// <summary>変化量の点1つ（横＝投げ手側が＋・縦。cm）。</summary>
    public struct MovementDot
    {
        public PitchType Type;
        public float ArmSideCm;
        public float VerticalCm;
    }

    /// <summary>打球方向の点1つ（球場座標[m]: X=+一塁側・Y=センター方向。結果の種類で塗り分ける）。</summary>
    public enum SprayDotKind { Out, Single, ExtraBase, HomeRun }

    public struct SprayDot
    {
        public float X;
        public float Y;
        public SprayDotKind Kind;
    }

    /// <summary>選手分析画面の一式（スナップショット）。選手・範囲が変わったときだけ作り直す。</summary>
    public sealed class PlayerAnalyticsView
    {
        // 見出し（設計書24 §12 判断9: 顔・ポジションは出さない。背番号は出す）。
        public string Number = "—";
        public string Name = "";
        public int GradeYear;
        public string ThrowsBats = "";
        /// <summary>能力（見える能力の横棒）。選手詳細と同じ値。弾道・選球眼は出さない（設計書24 §13）。</summary>
        public List<AbilityBar> Abilities = new List<AbilityBar>();

        /// <summary>投手の記録がある（通算。範囲を変えてもタブの出し分けは変わらない）。</summary>
        public bool HasPitching;

        public AnalyticsCoefficients Coefficients = new AnalyticsCoefficients();
        /// <summary>選択中の範囲での野手指標（MetricId → 値。チーム内の順位つき）。</summary>
        public Dictionary<string, MetricValue> Batter = new Dictionary<string, MetricValue>();
        /// <summary>選択中の範囲での投手指標（MetricId → 値。チーム内の順位つき）。</summary>
        public Dictionary<string, MetricValue> Pitcher = new Dictionary<string, MetricValue>();

        public List<PlayerAnalyticsSplitRow> BattingSplits = new List<PlayerAnalyticsSplitRow>();
        /// <summary>ゾーン別打率（3×3・上の段の左から。捕手から見た向き）。</summary>
        public IReadOnlyList<MetricValue> ZoneAverage = new List<MetricValue>();
        /// <summary>打球方向の点（着地点）。</summary>
        public List<SprayDot> SprayDots = new List<SprayDot>();
        /// <summary>引っ張る側が画面の左（右打者）か。打球の多い側の打席で決める（スイッチヒッターは右打席が多ければ左）。</summary>
        public bool PullOnLeft = true;
        public List<PlayerAnalyticsGameRow> RecentGames = new List<PlayerAnalyticsGameRow>();

        // ［投球］（投球の記録がある選手だけ埋める。issue #1960）
        public List<PlayerAnalyticsPitchTypeRow> PitchTypes = new List<PlayerAnalyticsPitchTypeRow>();
        /// <summary>全投球数（球種別の表の右上）。</summary>
        public MetricValue AllPitches;
        public List<MovementDot> Movements = new List<MovementDot>();
        /// <summary>投球位置（5×5・上の段の左から）。対右打者・対左打者。</summary>
        public IReadOnlyList<MetricValue> PitchLocationRight = new List<MetricValue>();
        public IReadOnlyList<MetricValue> PitchLocationLeft = new List<MetricValue>();
        /// <summary>対戦・場面（被打率 D10 と被OPS F13。打数の欄は D10 の分母＝被打数）。</summary>
        public List<PlayerAnalyticsSplitRow> PitchingSplits = new List<PlayerAnalyticsSplitRow>();
        public List<PlayerAnalyticsGameRow> Outings = new List<PlayerAnalyticsGameRow>();

        /// <summary>
        /// 旧カウンタ（犠打・犠飛・1試合最多・最高初速）。通算／公式戦通算だけで出せる
        /// （大会別の学年×大会枠キーと新しい「年×大会種別」の選択が単純に対応しないため）。
        /// 無ければ空＝画面は「-」。
        /// </summary>
        public Dictionary<string, string> Legacy = new Dictionary<string, string>();

        public List<PlayerAnalyticsTournamentOption> TournamentOptions = new List<PlayerAnalyticsTournamentOption>();
        /// <summary>範囲が大会別のとき、いま値を引いている大会の <see cref="TournamentOptions"/> 添字（-1＝該当なし＝全部「-」）。</summary>
        public int SelectedTournamentIndex = -1;
    }

    /// <summary>
    /// 選手分析画面の状態。選手詳細（PlayerDetailState）をそのまま内部で使い、ヘッダー・能力の
    /// 計算を重複させない。実績は MetricCalculator（設計書24）から読む。
    /// </summary>
    public sealed class PlayerAnalyticsState
    {
        private static readonly AnalyticsCoefficients Coefficients = new AnalyticsCoefficients();
        private static readonly MetricCatalog Catalog = MetricCatalog.Default;
        /// <summary>直近の試合の行数（表の中はスクロール）。</summary>
        public const int RecentGameLimit = 20;

        private readonly PlayerDetailState _detail = new PlayerDetailState();

        public int Count => RosterService.Active.Count;

        /// <summary>部員の一覧（名簿の並び＝PlayerSelection.Index と同じ添字）。</summary>
        public List<PlayerAnalyticsRosterRow> Roster()
        {
            var list = new List<PlayerAnalyticsRosterRow>();
            for (var i = 0; i < RosterService.Active.Count; i++)
            {
                var d = _detail.BuildView(i);
                list.Add(new PlayerAnalyticsRosterRow { Number = d.Number, Name = d.Name, GradeYear = d.GradeYear });
            }
            return list;
        }

        /// <summary>
        /// 大会別の選択肢のうち <paramref name="chosen"/>（年×大会種別）に当たる添字。選択肢は選手ごとに違うので
        /// 添字ではなく中身で探す。当たらないとき、<paramref name="strict"/>＝false は先頭（無ければ -1）、
        /// true は -1（その選手はその大会に出ていない＝全部「-」）。
        /// </summary>
        public static int ResolveTournamentIndex(IReadOnlyList<PlayerAnalyticsTournamentOption> options,
            (int Year, TournamentKind Kind)? chosen, bool strict)
        {
            if (options.Count == 0) return -1;
            if (chosen is { } c)
                for (var i = 0; i < options.Count; i++)
                    if (options[i].Year == c.Year && options[i].Kind == c.Kind) return i;
            return strict && chosen != null ? -1 : 0;
        }

        /// <param name="tournament">大会別で値を引く大会（年×大会種別）。null＝先頭。</param>
        /// <param name="strictTournament">true＝選手がその大会に出ていなければ全部「-」にする（比較の2人目）。</param>
        public PlayerAnalyticsView BuildView(int index, AnalyticsScopeSelection scope,
            (int Year, TournamentKind Kind)? tournament, bool strictTournament = false)
        {
            var roster = RosterService.Active;
            if (roster.Count == 0) return new PlayerAnalyticsView();
            index = System.Math.Max(0, System.Math.Min(index, roster.Count - 1));
            var detail = _detail.BuildView(index);
            var p = roster[index];

            var view = new PlayerAnalyticsView
            {
                Number = detail.Number,
                Name = detail.Name,
                GradeYear = detail.GradeYear,
                ThrowsBats = detail.ThrowsBats,
                HasPitching = detail.CareerStatsFull.HasPitching,
                Coefficients = Coefficients,
            };
            view.Abilities.AddRange(detail.FielderAbilities);

            var options = BuildTournamentOptions(p.Id);
            view.TournamentOptions = options;

            var key = new PlayerKey(MatchRecordBook.ManagerKey, p.Id);
            AnalyticsScope baseScope;
            if (scope == AnalyticsScopeSelection.Official) baseScope = AnalyticsScope.Official;
            else if (scope == AnalyticsScopeSelection.Tournament)
            {
                view.SelectedTournamentIndex = ResolveTournamentIndex(options, tournament, strictTournament);
                // 記録のある大会が1つも無い・選んだ大会に出ていないときは、通算へ落とさず（通算の値が
                // 「大会別」の顔で出るため）どの試合にも当たらない範囲で引いて全部「-」にする。
                // 年度は1始まり（YearIndex）なので 0 はどの試合とも一致しない。
                baseScope = view.SelectedTournamentIndex < 0
                    ? AnalyticsScope.Tournament(0, default)
                    : AnalyticsScope.Tournament(options[view.SelectedTournamentIndex].Year, options[view.SelectedTournamentIndex].Kind);
            }
            else baseScope = AnalyticsScope.Career;

            var calc = new MetricCalculator(GameSession.Current.Analytics, GameSession.Current.Stats, Coefficients, Catalog);
            var team = roster.Select(r => new PlayerKey(MatchRecordBook.ManagerKey, r.Id)).ToList();
            var query = new AnalyticsQuery(key) { Scope = baseScope };

            var all = calc.EvaluateSubjects(new[] { MetricSubject.Batter, MetricSubject.Pitcher }, query, team);
            foreach (var v in all[MetricSubject.Batter]) view.Batter[v.MetricId] = v;
            foreach (var v in all[MetricSubject.Pitcher]) view.Pitcher[v.MetricId] = v;

            // 対戦・場面（打率と OPS。順位は付けない＝値の横に打数）。
            foreach (var split in new[]
            {
                AnalyticsSplits.VsRightPitcher, AnalyticsSplits.VsLeftPitcher, AnalyticsSplits.ScoringPosition,
                AnalyticsSplits.VsStrong, AnalyticsSplits.VsWeak, AnalyticsSplits.Close, AnalyticsSplits.Late,
            })
            {
                var m = calc.EvaluateMany(new[] { "A12", "A15" }, query with { Splits = new[] { split } });
                view.BattingSplits.Add(new PlayerAnalyticsSplitRow { Name = split.Name, Average = m["A12"], Ops = m["A15"] });
            }

            view.ZoneAverage = calc.ZoneBattingAverage(query);

            var balls = calc.BattedBalls(query);
            foreach (var (ball, _) in balls)
            {
                if (ball.LandingX is not { } x || ball.LandingZ is not { } z) continue;
                view.SprayDots.Add(new SprayDot { X = (float)x, Y = (float)z, Kind = DotKind(ball.Result) });
            }
            view.PullOnLeft = balls.Count(b => b.Side == Handedness.Left) <= balls.Count(b => b.Side != Handedness.Left)
                && !(balls.Count == 0 && p.Bats == Handedness.Left);

            var official = OfficialCareer.GamesOf(
                GameSession.Current.MatchHistory.ForSchool(MatchRecordBook.ManagerKey), p.Name, p.Grade, GameClock.YearIndex);
            if (scope == AnalyticsScopeSelection.Tournament)
            {
                var cup = view.SelectedTournamentIndex < 0 ? null : options[view.SelectedTournamentIndex];
                official.RemoveAll(g => cup == null || g.Record.Year != cup.Year || g.Record.Kind != cup.Kind);
            }
            (view.RecentGames, view.Outings) = GameRows(calc.GameLog(query), official, RecentGameLimit);

            if (view.HasPitching) BuildPitching(view, calc, query);

            // 旧カウンタ（犠打・犠飛・1試合最多・最高初速）。通算／公式戦通算だけ（上の注記）。
            var legacy = scope == AnalyticsScopeSelection.Official ? detail.OfficialStatsFull
                : scope == AnalyticsScopeSelection.Career ? detail.CareerStatsFull : null;
            if (legacy != null)
                foreach (var cell in legacy.Batting)
                    view.Legacy[cell.Label] = cell.Value == "—" ? "-" : cell.Value + cell.Unit;   // 記録なしは分析エンジン側の「-」に揃える

            return view;
        }

        /// <summary>
        /// ［一覧］の打撃・投手の表（部員全員×列。issue #2107）。大会別の大会は部員のだれかが出た大会から選ぶ
        /// （選んだ大会が無ければ先頭。1つも無ければどの試合にも当たらない範囲で全部「-」）。
        /// </summary>
        public PlayerAnalyticsListView BuildList(AnalyticsScopeSelection scope, (int Year, TournamentKind Kind)? tournament)
        {
            var view = new PlayerAnalyticsListView();
            var roster = RosterService.Active;
            var members = new List<RosterMember>();
            for (var i = 0; i < roster.Count; i++)
            {
                var d = _detail.BuildView(i);
                view.People.Add(new PlayerAnalyticsRosterRow { Number = d.Number, Name = d.Name, GradeYear = d.GradeYear });
                members.Add(new RosterMember(i, new PlayerKey(MatchRecordBook.ManagerKey, roster[i].Id),
                    int.TryParse(d.Number, out var n) ? n : (int?)null, d.CareerStatsFull.HasPitching));
            }

            AnalyticsScope baseScope;
            if (scope == AnalyticsScopeSelection.Official) baseScope = AnalyticsScope.Official;
            else if (scope == AnalyticsScopeSelection.Tournament)
            {
                view.TournamentOptions = BuildTeamTournamentOptions();
                view.SelectedTournamentIndex = ResolveTournamentIndex(view.TournamentOptions, tournament, false);
                baseScope = view.SelectedTournamentIndex < 0
                    ? AnalyticsScope.Tournament(0, default)
                    : AnalyticsScope.Tournament(view.TournamentOptions[view.SelectedTournamentIndex].Year, view.TournamentOptions[view.SelectedTournamentIndex].Kind);
            }
            else baseScope = AnalyticsScope.Career;

            var calc = new MetricCalculator(GameSession.Current.Analytics, GameSession.Current.Stats, Coefficients, Catalog);
            (view.Batting, view.Pitching) = RosterTable.BuildBoth(calc, baseScope, members);
            return view;
        }

        /// <summary>
        /// 2人の値のどちらが良いか（-1＝A・1＝B・0＝同じか比べられない）。指標の向き（Baseline）で決め、
        /// 優劣の無い指標・どちらかが「正常」でない値は比べない（順位と同じ扱い・issue #1961）。
        /// </summary>
        public static int Better(MetricDefinition def, MetricValue a, MetricValue b)
        {
            if (def.Baseline == MetricBaseline.None || a == null || b == null) return 0;
            if (a.State != MetricState.Normal || b.State != MetricState.Normal || a.Value is not { } x || b.Value is not { } y) return 0;
            if (System.Math.Abs(x - y) < 1e-9) return 0;
            var aBetter = def.Baseline == MetricBaseline.HigherIsBetter ? x > y : x < y;
            return aBetter ? -1 : 1;
        }

        /// <summary>［比較］に並べる指標（打撃タブの表と同じ。2026-12-02 オーナー決定）。</summary>
        public static readonly string[] CompareBatting = { "A12", "A13", "A14", "A15", "A19", "A20", "A18", "A2", "A4", "A7", "A8", "A11", "A16", "A17" };
        public static readonly string[] CompareQuality = { "B6", "B8", "B7", "B1", "B2", "B3", "B4", "B5", "B13", "B14", "B15", "B16", "B10", "B11", "B12" };
        public static readonly string[] CompareDiscipline = { "C1", "C2", "C3", "C4", "C5", "C6", "C7", "C8", "C9" };
        public static readonly string[] ComparePitching = { "D2", "D14", "D18", "D10", "D17", "D9", "D8", "D15", "D16", "D13", "D3", "D7" };

        /// <summary>球種別の表に出す指標（回転数 F5 は投げた球の記録から出す＝設計書24 §12 判断14・2026-12-03 改訂）。</summary>
        public static readonly string[] PitchTypeColumns =
            { "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12", "F13", "F14" };

        private static void BuildPitching(PlayerAnalyticsView view, MetricCalculator calc, AnalyticsQuery query)
        {
            foreach (var type in calc.PitchTypesOf(query))
            {
                var row = new PlayerAnalyticsPitchTypeRow { Type = type, Name = PitchTypeLabels.Jp(type) };
                var q = query with { PitchType = type };
                foreach (var kv in calc.EvaluateMany(PitchTypeColumns, q)) row.Values[kv.Key] = kv.Value;
                view.PitchTypes.Add(row);
            }
            view.AllPitches = view.PitchTypes.Count > 0 && view.PitchTypes[0].Values.TryGetValue("F2", out var use)
                ? use : new MetricValue("F2", null, 0, 0, MetricState.None);

            foreach (var (type, arm, vertical) in calc.PitchMovements(query))
                view.Movements.Add(new MovementDot { Type = type, ArmSideCm = (float)arm, VerticalCm = (float)vertical });

            view.PitchLocationRight = calc.PitchLocation(query, Handedness.Right);
            view.PitchLocationLeft = calc.PitchLocation(query, Handedness.Left);

            foreach (var split in new[]
            {
                AnalyticsSplits.VsRightBatter, AnalyticsSplits.VsLeftBatter, AnalyticsSplits.ScoringPosition,
                AnalyticsSplits.VsStrong, AnalyticsSplits.VsWeak, AnalyticsSplits.Close, AnalyticsSplits.Late,
            })
            {
                var m = calc.EvaluateMany(new[] { "D10", "F13" }, query with { Splits = new[] { split } });
                view.PitchingSplits.Add(new PlayerAnalyticsSplitRow { Name = split.Name, Average = m["D10"], Ops = m["F13"] });
            }
        }

        private static SprayDotKind DotKind(KokoSim.Engine.Match.AtBat.PlateAppearanceResult r) => r switch
        {
            KokoSim.Engine.Match.AtBat.PlateAppearanceResult.HomeRun => SprayDotKind.HomeRun,
            KokoSim.Engine.Match.AtBat.PlateAppearanceResult.Double or KokoSim.Engine.Match.AtBat.PlateAppearanceResult.Triple => SprayDotKind.ExtraBase,
            KokoSim.Engine.Match.AtBat.PlateAppearanceResult.Single => SprayDotKind.Single,
            _ => SprayDotKind.Out,
        };

        /// <summary>
        /// 直近の試合（打撃）と登板の記録の行。1球の記録から作る行（<paramref name="log"/>・新しい順）に、公式戦だけ
        /// 戦績の記録（<paramref name="official"/>・古い順）から打順・途中出場の種類・就いた位置を足す。
        /// 打席が無くても打順に入った公式戦（代走・守備だけ）は、打撃の表に数字0の行で出す（issue #3454）。
        /// </summary>
        public static (List<PlayerAnalyticsGameRow> Batting, List<PlayerAnalyticsGameRow> Pitching) GameRows(
            IReadOnlyList<PlayerGameLogRow> log, IReadOnlyList<OfficialGame> official, int limit)
        {
            var byGame = new Dictionary<(int, TournamentKind, int, int, string), OfficialGame>();
            foreach (var g in official) byGame[KeyOf(g.Record)] = g;

            var batting = new List<PlayerAnalyticsGameRow>();
            var pitching = new List<PlayerAnalyticsGameRow>();
            foreach (var row in log)
            {
                OfficialGame game = null;
                if (row.Kind is { } kind)
                {
                    var key = (row.Year, kind, row.Month, row.Day, row.RoundName);
                    if (byGame.TryGetValue(key, out game)) byGame.Remove(key);
                }
                if (row.Batting is not null) batting.Add(GameRow(row, game));
                else if (game?.Appearance.Batting != null) batting.Add(GameRow(row with { Batting = NoPlateAppearance }, game));
                if (row.Pitching is not null) pitching.Add(GameRow(row, game));
            }

            // 1球の記録に本人の打席も投球も無い公式戦＝代走・守備だけ。日付の順に差し込む
            foreach (var g in official)
            {
                var r = g.Record;
                if (g.Appearance.Batting == null || !byGame.ContainsKey(KeyOf(r))) continue;
                var row = GameRow(new PlayerGameLogRow
                {
                    Year = r.Year, Month = r.Month, Day = r.Day, Kind = r.Kind, RoundName = r.RoundName, OpponentName = r.OpponentName,
                    OwnRuns = r.OwnRuns, OpponentRuns = r.OpponentRuns, Batting = NoPlateAppearance,
                }, g);
                var at = batting.FindIndex(b => DateOrder(b.Row) < DateOrder(row.Row));
                batting.Insert(at < 0 ? batting.Count : at, row);
            }
            return (batting.Take(limit).ToList(), pitching.Take(limit).ToList());
        }

        private static readonly BattingCounts NoPlateAppearance = new BattingCounts { Games = 1 };

        private static (int, TournamentKind, int, int, string) KeyOf(MatchRecord r) => (r.Year, r.Kind, r.Month, r.Day, r.RoundName);

        /// <summary>年度の中の日付の並び（4月始まり）。</summary>
        private static int DateOrder(PlayerGameLogRow r) => r.Year * 1000 + (r.Month + 8) % 12 * 40 + r.Day;

        private static PlayerAnalyticsGameRow GameRow(PlayerGameLogRow row, OfficialGame game)
        {
            return new PlayerAnalyticsGameRow
            {
                Date = row.Month > 0 ? row.Month + "/" + row.Day : "",
                Tournament = row.Kind is { } k ? TournamentShortName(k) : "練習試合",
                Round = row.Kind is null ? "" : row.RoundName,
                Opponent = row.OpponentName,
                Outcome = row.OwnRuns > row.OpponentRuns ? GameOutcome.Win
                    : row.OwnRuns < row.OpponentRuns ? GameOutcome.Loss : GameOutcome.Draw,
                Score = row.OwnRuns + "-" + row.OpponentRuns,
                Appearance = game == null ? null : AppearanceView.Of(game.Appearance),
                Row = row,
            };
        }

        /// <summary>選手が実際に記録を持つ（年×大会種別）の一覧。新しい順。記録（§9）が無い旧セーブ・
        /// 記録開始前の大会は挙がらない（R3）。</summary>
        private static List<PlayerAnalyticsTournamentOption> BuildTournamentOptions(int playerId)
        {
            return BuildTournamentOptionsFor(GameSession.Current.Analytics.Games, new[] { playerId });
        }

        /// <summary>いまの部員のだれかが出た（年×大会種別）の一覧。新しい順。［一覧］は部員全員を見るので、部員のだれか1人でも出ていれば挙げる。
        /// いまの部員が1人も出ていない昔の大会は挙げない（設計書24 §14.0・#3067）。</summary>
        private static List<PlayerAnalyticsTournamentOption> BuildTeamTournamentOptions()
            => BuildTournamentOptionsFor(GameSession.Current.Analytics.Games, RosterService.Active.Select(p => p.Id).ToHashSet());

        /// <summary>
        /// 選手の集合 <paramref name="players"/> のだれかが打席か投球で出た（年×大会種別）の一覧。新しい順。
        /// 個人の［大会別］と［一覧］の「出た」の判定をここ1つに揃える（在籍だけでは並べない・#3016 #3067）。
        /// </summary>
        internal static List<PlayerAnalyticsTournamentOption> BuildTournamentOptionsFor(
            IEnumerable<GameEventLog> games, ICollection<int> players)
        {
            var seen = new HashSet<(int Year, TournamentKind Kind)>();
            var list = new List<PlayerAnalyticsTournamentOption>();
            foreach (var g in games)
            {
                var h = g.Header;
                if (h.SchoolId != MatchRecordBook.ManagerKey || h.Kind is not { } kind) continue;
                if (seen.Contains((h.Year, kind))) continue;
                if (!players.Any(id => h.OwnGrades.ContainsKey(id))) continue;   // 在籍で先に絞る＝打席の走査を減らす（#2537）
                if (!PlayerGameLog.Participated(g, MatchRecordBook.ManagerKey, id => players.Contains(id) && h.OwnGrades.ContainsKey(id))) continue;
                seen.Add((h.Year, kind));
                list.Add(new PlayerAnalyticsTournamentOption { Year = h.Year, Kind = kind, Label = TournamentLabel(h.Year, kind) });
            }
            list.Reverse();   // Games は古い順＝逆順で新しい順。
            return list;
        }

        private static string TournamentShortName(TournamentKind kind)
            => TournamentKindNames.IsPrefectural(kind)
                ? TournamentKindNames.Of(kind) + " " + PrefectureNames.ShortOf(NationService.PrefectureId)
                : TournamentKindNames.Of(kind);

        private static string TournamentLabel(int year, TournamentKind kind)
            => SeasonClock.TournamentCalendarYear(kind, year) + "年 " + TournamentShortName(kind);
    }
}
