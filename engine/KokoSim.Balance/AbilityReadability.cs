using System.Globalization;
using System.Text;
using KokoSim.Config;
using KokoSim.Engine.Analytics;
using KokoSim.Engine.Analytics.Metrics;
using KokoSim.Engine.Players;

namespace KokoSim.Balance;

/// <summary>
/// 見えない能力の読み取りやすさの表（設計書25 段階6・設計書24 §13）。能力ごとに、主指標が
/// 「何個の分母で」「何年で」読めるか、ほかの能力とどれだけ混ざるかを、能力×指標の表（<see cref="AbilityMetricMatrix"/>）と
/// 「能力で決まる分」（<see cref="AnalyticsProfile.MetricSpreads"/>）から出す。測るだけで判定はしない＝何を隠すかはオーナーが決める。
///
/// <para>読み取りの見積もり: チーム全体で 20→80 の差が z のとき、同じ数の分母 n を持つ2人の差（能力が Δ 違う）を2σで見分けるのに
/// 要る分母は <c>n_team × (2/z)² × (60/Δ)²</c>（差が能力に比例して縮むと仮定する＝線形。5段の並びが直線でない能力は注記する）。</para>
/// </summary>
public static class AbilityReadability
{
    /// <summary>分母の数え方（指標の下限の種類から決める）。</summary>
    public enum Kind { PlateAppearance, BattedBall, Pitch, Swing, FlyBall, BattersFaced, PitchTypePitch, Outs, Other }

    public static string Label(Kind k) => k switch
    {
        Kind.PlateAppearance => "打席",
        Kind.BattedBall => "打球",
        Kind.Pitch => "球",
        Kind.Swing => "スイング",
        Kind.FlyBall => "フライ",
        Kind.BattersFaced => "対戦打者",
        Kind.PitchTypePitch => "球種別の球",
        Kind.Outs => "アウト",
        _ => "その他",
    };

    /// <summary>
    /// 指標の分母の種類。下限（<see cref="MetricDefinition.Minimum"/>）が何の数を見ているかで決める。
    /// 下限の無い投手の指標（9回換算・WHIP）の分母はアウト数。
    /// </summary>
    public static Kind KindOf(MetricDefinition d)
    {
        if (d.Minimum is null) return d.Subject == MetricSubject.Pitcher ? Kind.Outs : Kind.Other;
        var probe = new AnalyticsCoefficients
        {
            MinPlateAppearances = 1001, MinBattedBalls = 1002, MinFlyBalls = 1003, MinPitches = 1004,
            MinSwings = 1005, MinBattersFaced = 1006, MinPitchTypePitches = 1007,
        };
        return d.Minimum(probe) switch
        {
            1001 => Kind.PlateAppearance,
            1002 => Kind.BattedBall,
            1003 => Kind.FlyBall,
            1004 => Kind.Pitch,
            1005 => Kind.Swing,
            1006 => Kind.BattersFaced,
            1007 => Kind.PitchTypePitch,
            _ => Kind.Other,
        };
    }

    // ── 設定 ──

    /// <summary>
    /// 読み取りの前提。<paramref name="Delta"/>＝見分けたい能力の差（Lv。10＝同じ能力で10違う2人）。
    /// シーズンの試合数・レギュラーの打順の人数・エースが投げる割合は目安（実ゲームの日程の実測ではない＝設計書25 §4.9）。
    /// </summary>
    public sealed record Options(double Delta = 10, int OfficialGames = 10, int PracticeGames = 15, int Lineup = 9, double AceShare = 0.5)
    {
        public int SeasonGames => OfficialGames + PracticeGames;
    }

    /// <summary>「読める」の目安（年）。在籍は3年。</summary>
    public const double TenureYears = 3.0;

    // ── 計算の部品 ──

    /// <summary>σ単位の能力の1σを何 Lv とみなすか（<see cref="SpanLv"/>）。</summary>
    public const double SigmaAsLv = 10.0;

    /// <summary>
    /// 条件の 20→80 に当たる幅（Lv）。km/h の能力は最速の逆変換で Lv に直す。生成のσを単位にする能力（エクステンション・issue #1975）は
    /// 1σ＝Lv10 とみなす（既定の Delta=10 で「1σ違う2人」を見分ける）。特殊能力の有無は幅を持たない（null）。
    /// </summary>
    public static double? SpanLv(AbilitySweep.Condition c) => c.Unit switch
    {
        AbilityCatalog.LvUnit => c.High - c.Low,
        AbilityCatalog.SigmaUnit => (c.High - c.Low) * SigmaAsLv,
        "km/h" => PitcherAttributes.PhysicalLevelFromVelocityKmhExact(c.High) - PitcherAttributes.PhysicalLevelFromVelocityKmhExact(c.Low),
        _ => null,
    };

    /// <summary>
    /// 能力の差 <paramref name="deltaLv"/> の2人（分母は同じ数）を2σで見分けるのに要る分母。
    /// 20→80（<paramref name="spanLv"/>）のチーム全体の差から、差が能力に比例して縮むとして見積もる（n は差の2乗に反比例）。
    /// 差が揺れに埋もれているとき（|z| が小さすぎ・揺れが0）は null。
    /// </summary>
    public static double? SamplesToRead(AbilityMetricMatrix.Move m, double spanLv, double deltaLv)
    {
        if (spanLv <= 0 || deltaLv <= 0 || Math.Abs(m.Z) >= 99) return null;
        return AbilityMetricMatrix.SampleToRead(m) is { } n ? n * Math.Pow(spanLv / deltaLv, 2) : null;
    }

    /// <summary>
    /// レギュラー1人が1シーズンにためる分母。打者の指標＝チームの分母÷打順の人数、投手の指標＝チームの投手全体の分母のうちエースの割合。
    /// <paramref name="teamDenominator"/> は <paramref name="games"/> 試合ぶんのチーム全体の分母。
    /// <paramref name="catcher"/>＝捕手の能力（<see cref="AbilityScope.Catcher"/>）の守備側の指標（投手・守備）: 正捕手1人がチームの投球を
    /// 全部受ける＝チームの分母がそのまま1人の分母（issue #2072）。打者の指標は捕手でもほかの打者と同じ。
    /// </summary>
    public static double PerSeason(MetricSubject subject, double teamDenominator, int games, Options o, bool catcher = false)
    {
        if (games <= 0) return 0;
        var share = catcher && subject != MetricSubject.Batter ? 1.0
            : subject == MetricSubject.Pitcher ? o.AceShare : 1.0 / o.Lineup;
        return teamDenominator / games * share * o.SeasonGames;
    }

    /// <summary>5段の並びの形。</summary>
    public sealed record Shape(double? MidSlopeRatio, double? SecondOverFirst, int Reversals)
    {
        /// <summary>直線でない（注記が要る）か。</summary>
        public bool IsBent => Reversals > 0
            || SecondOverFirst is { } r && (r < 0.5 || r > 2.0)
            || MidSlopeRatio is { } m && (m < 0.7 || m > 1.4);
    }

    /// <summary>
    /// 段ごとの値から並びの形を出す。<c>MidSlopeRatio</c>＝中央（25%〜75% の段）の傾き÷全体の傾き（実際の選手は 50 付近に固まるので、
    /// 20→80 の直線より鈍いと要る分母は増える）、<c>SecondOverFirst</c>＝(高−中)÷(中−低)、<c>Reversals</c>＝2σを超えて逆向きに動いた段の数。
    /// 段が3つ未満なら形は言えない（null・0）。
    /// </summary>
    public static Shape ShapeOf(IReadOnlyList<double> values, IReadOnlyList<double> stdErrs)
    {
        var n = values.Count;
        if (n < 3) return new Shape(null, null, 0);
        var all = values[^1] - values[0];
        double? mid = null;
        var lo = (n - 1) / 4;
        var hi = n - 1 - lo;
        if (Math.Abs(all) > 1e-12 && hi > lo) mid = (values[hi] - values[lo]) / (hi - lo) / (all / (n - 1));
        var m = n / 2;
        var first = values[m] - values[0];
        var second = values[^1] - values[m];
        double? ratio = Math.Abs(first) > 1e-12 ? second / first : null;
        var reversals = 0;
        for (var i = 1; i < n; i++)
        {
            var step = values[i] - values[i - 1];
            var se = Math.Sqrt(stdErrs[i] * stdErrs[i] + stdErrs[i - 1] * stdErrs[i - 1]);
            if (Math.Sign(step) == -Math.Sign(all) && Math.Abs(step) > 2 * se) reversals++;
        }
        return new Shape(mid, ratio, reversals);
    }

    /// <summary>注記の文（直線なら空）。</summary>
    public static string ShapeNote(Shape s)
    {
        var c = CultureInfo.InvariantCulture;
        var parts = new List<string>();
        if (s.Reversals > 0) parts.Add($"逆転{s.Reversals}段");
        if (s.SecondOverFirst is { } r && r < 0.5) parts.Add($"頭打ち（後半÷前半 {r.ToString("0.00", c)}）");
        else if (s.SecondOverFirst is { } r2 && r2 > 2.0) parts.Add($"後半で急（後半÷前半 {r2.ToString("0.00", c)}）");
        if (s.MidSlopeRatio is { } m && (m < 0.7 || m > 1.4)) parts.Add($"中央の傾きは直線の{m.ToString("0.00", c)}倍");
        return string.Join("・", parts);
    }

    /// <summary>同じ能力の別の当て方（盗塁と盗塁（走力80の走者）など）か。混ざりの相手から外す。</summary>
    public static bool SameFamily(string a, string b)
        => a == b || a.StartsWith(b + "_", StringComparison.Ordinal) || b.StartsWith(a + "_", StringComparison.Ordinal);

    /// <summary>実際の差（Lv で <paramref name="deltaLv"/>）に直した動き。幅の無い条件（特殊能力の有無）は有無の差そのまま。</summary>
    public static double RealEffect(double diff, double? spanLv, double deltaLv)
        => spanLv is { } s && s > 0 ? diff * deltaLv / s : diff;

    /// <summary>1つの指標を動かす別の条件。<c>Ratio</c>＝その条件の実際の差の動き÷この能力の動き（符号つき＝負は逆向き）。</summary>
    public sealed record Mix(string ConditionId, string Label, double Ratio, double Z);

    /// <summary>
    /// 指標を動かすほかの能力（<paramref name="minZ"/> を超えて動いたものだけ・同じ能力の当て方違いは除く）を、
    /// この能力との動きの比の大きい順に最大 <paramref name="take"/> 個。
    /// </summary>
    public static IReadOnlyList<Mix> Mixing(string ownId, double ownEffect,
        IEnumerable<(string Id, string Label, double Effect, double Z)> others, int take = 3, double minZ = AbilityMetricMatrix.MovedZ)
    {
        if (Math.Abs(ownEffect) < 1e-12) return Array.Empty<Mix>();
        return others
            .Where(o => !SameFamily(ownId, o.Id) && Math.Abs(o.Z) >= minZ)
            .Select(o => new Mix(o.Id, o.Label, o.Effect / ownEffect, o.Z))
            .OrderByDescending(x => Math.Abs(x.Ratio)).ThenBy(x => x.ConditionId, StringComparer.Ordinal)
            .Take(take).ToList();
    }

    /// <summary>何年で読めるかの目安の言葉。</summary>
    public static string YearsLabel(double? years)
        => years switch
        {
            null => "読めない",
            <= 1.0 => "1年以内",
            <= TenureYears => "3年以内",
            _ => "3年超",
        };

    // ── 行 ──

    /// <summary>主指標1つぶんの読み取り。<c>Move</c> が null なら測れなかった（値が出ない・揺れが見積もれない）。</summary>
    public sealed record Row(
        string ConditionId, string ConditionLabel, string Visibility, string MetricId, string MetricName, Kind Kind, bool FromExpectation,
        AbilityMetricMatrix.Move? Move, double? SpanLv, double? SamplesSmall, double? SamplesLarge, double PerSeason, double? YearsSmall, double? YearsLarge,
        Shape Shape, IReadOnlyList<Mix> Mixes, AnalyticsProfile.MetricSpread? Spread);

    /// <summary>台帳に無い場面（盗塁（走力80の走者）など）の「見える／見えない」は、元の能力から引く（無ければ "-"）。</summary>
    public static string VisibilityOf(string conditionId)
    {
        var ability = AbilityCatalog.All.Where(a => SameFamily(a.Id, conditionId)).OrderByDescending(a => a.Id.Length).FirstOrDefault();
        return ability is null ? "-" : ability.Visibility == AbilityVisibility.Hidden ? "見えない" : "見える";
    }

    /// <summary>
    /// 表の行を作る。主指標は yaml の <c>metrics:</c>（設計書25 §4・オーナー承認済み）。無い条件は、20→80 で最も動いた指標の上位3つ
    /// （<c>FromExpectation</c>=false・揺れを超えていなくてもそのまま載せる＝「読めない」を示す）。特殊能力の有無は能力ではないので載せない。
    /// </summary>
    public static IReadOnlyList<Row> Rows(AbilitySweep.Result r, AbilitySensitivityTargets? targets, Options o,
        IReadOnlyDictionary<string, AnalyticsProfile.MetricSpread>? spreads)
    {
        var catalog = MetricCatalog.Default;
        var conds = r.Ladders.Where(x => x.Condition.Unit != AbilitySweep.SkillUnit).ToList();
        var allMoves = r.Ladders.Select(x => (x.Condition, Moves: AbilityMetricMatrix.Moves(x.Ladder[0], x.Ladder[^1]))).ToList();
        var rows = new List<Row>();
        foreach (var (cond, ladder) in conds)
        {
            var moves = AbilityMetricMatrix.Moves(ladder[0], ladder[^1]);
            var span = SpanLv(cond);
            IEnumerable<string> primary;
            // 主指標は向きのある期待だけ（不変の期待＝効かないはずの所は読む指標ではない・issue #2119）
            var expected = targets is not null && targets.Abilities.TryGetValue(cond.Id, out var e)
                ? e.Metrics.Where(m => !m.Value.IsInvariant).Select(m => m.Key).ToList() : new List<string>();
            var fromExpectation = expected.Count > 0;
            if (fromExpectation) primary = expected;
            else primary = moves.Take(3).Select(m => m.MetricId);

            var any = false;
            foreach (var id in primary)
            {
                any = true;
                var def = catalog[MetricKeys.MetricIdOf(id)];
                var move = moves.FirstOrDefault(m => m.MetricId == id);
                rows.Add(MakeRow(cond, ladder, id, def, move, span, fromExpectation, allMoves, o, spreads));
            }
            if (!any)
                rows.Add(new Row(cond.Id, cond.Label, VisibilityOf(cond.Id), "-", "動いた指標なし", Kind.Other, false, null, span, null, null, 0, null, null,
                    new Shape(null, null, 0), Array.Empty<Mix>(), null));
        }
        return rows;
    }

    private static Row MakeRow(AbilitySweep.Condition cond, IReadOnlyList<AbilitySweep.Cell> ladder, string key, MetricDefinition def,
        AbilityMetricMatrix.Move? move, double? span, bool fromExpectation,
        IReadOnlyList<(AbilitySweep.Condition Condition, IReadOnlyList<AbilityMetricMatrix.Move> Moves)> allMoves,
        Options o, IReadOnlyDictionary<string, AnalyticsProfile.MetricSpread>? spreads)
    {
        var kind = KindOf(def);
        // 切り口で絞った主指標（PC7@G16 など）はキーのまま引く。分母の数え方（球・打席・打球）は元の指標と同じ。
        var name = MetricKeys.NameOf(MetricCatalog.Default, key);
        AnalyticsProfile.MetricSpread? sp = null;
        spreads?.TryGetValue(key, out sp);
        if (move is null)
            return new Row(cond.Id, cond.Label, VisibilityOf(cond.Id), key, name, kind, fromExpectation, null, span, null, null, 0, null, null,
                new Shape(null, null, 0), Array.Empty<Mix>(), sp);

        var games = ladder[0].Games;
        var perSeason = move.Denominator is { } den ? PerSeason(def.Subject, den, games, o, cond.Scope == AbilityScope.Catcher) : 0;
        double? small = span is { } s ? SamplesToRead(move, s, o.Delta) : null;
        double? large = span is { } s2 ? SamplesToRead(move, s2, o.Delta * 2) : null;
        double? Years(double? n) => n is { } v && perSeason > 0 ? v / perSeason : null;

        var vals = new List<double>();
        var ses = new List<double>();
        foreach (var cell in ladder)
        {
            if (cell.Metrics is { } ms && ms.Values.TryGetValue(key, out var v) && v.State == MetricState.Normal && v.Value is { } x)
            {
                vals.Add(x);
                ses.Add(ms.StdErr.GetValueOrDefault(key));
            }
        }
        // 揺れ程度の動きの並びは形を言えない（雑音の比になる）
        var shape = vals.Count == ladder.Count && Math.Abs(move.Z) >= AbilityMetricMatrix.MovedZ ? ShapeOf(vals, ses) : new Shape(null, null, 0);

        var others = allMoves
            .Select(x => (x.Condition, Move: x.Moves.FirstOrDefault(m => m.MetricId == key)))
            .Where(x => x.Move is not null)
            .Select(x => (x.Condition.Id, x.Condition.Label, Effect: RealEffect(x.Move!.High - x.Move.Low, SpanLv(x.Condition), o.Delta), x.Move.Z));
        // この能力が揺れ程度しか動かさない指標は、混ざりの比が雑音の比になる＝出さない
        var mixes = Math.Abs(move.Z) >= AbilityMetricMatrix.MovedZ
            ? Mixing(cond.Id, RealEffect(move.High - move.Low, span, o.Delta), others)
            : Array.Empty<Mix>();

        return new Row(cond.Id, cond.Label, VisibilityOf(cond.Id), key, name, kind, fromExpectation, move, span, small, large, perSeason,
            Years(small), Years(large), shape, mixes, sp);
    }

    // ── レポート ──

    public static string Report(AbilitySweep.Result r, AbilitySensitivityTargets? targets, Options o,
        IReadOnlyDictionary<string, AnalyticsProfile.MetricSpread>? spreads, int spreadGames)
    {
        var c = CultureInfo.InvariantCulture;
        var catalog = MetricCatalog.Default;
        var rows = Rows(r, targets, o, spreads);
        string Z(double z) => (z >= 0 ? "+" : "−") + Math.Abs(z).ToString("0.0", c) + "σ";
        string N(double? n) => n is { } v ? v >= 100 ? v.ToString("N0", c) : v.ToString("0.#", c) : "-";
        string Y(double? y) => y is { } v ? (v >= 100 ? ">100" : v.ToString("0.0", c)) : "-";
        string Val(string id, double v) => catalog[MetricKeys.MetricIdOf(id)].Text(new MetricValue(id, v, null, null, MetricState.Normal));
        string Ratio(Mix m) => $"{(m.Ratio >= 0 ? "" : "逆")}{Math.Abs(m.Ratio).ToString("0.0", c)}倍";

        var sb = new StringBuilder();
        sb.AppendLine("# 見えない能力の読み取りやすさ（設計書25 段階6）");
        sb.AppendLine();
        sb.AppendLine($"- 1条件あたり {r.Games} 試合・シード {r.Seed}（能力×指標の表＝5段）。「能力で決まる分」は強さ50のチームの {AnalyticsProfile.MetricSpreadGames(spreadGames)} 試合（指定 {spreadGames}・区切りの倍数に丸める。`analytics-profile` と同じ作り）。");
        sb.AppendLine("- **測るだけ**。次に何を隠すかはオーナーが決める（この表は材料）。");
        sb.AppendLine();
        sb.AppendLine("## 1. 読み方");
        sb.AppendLine();
        sb.AppendLine($"- **主指標**: `balance-targets.yaml` の `metrics:`（設計書25 §4）。期待の無い条件は 20→80 で最も動いた上位3つ（表の「主指標」に（実測）と付く）。特殊能力の有無は能力ではないので載せない。");
        sb.AppendLine($"- **要る分母**: チーム全体で 20→80 の差が z のとき、能力が {o.Delta:0} 違う2人（同じ数の分母）を2σで見分けるのに要る分母＝`チームの分母 × (2/z)² × (60/{o.Delta:0})²`。能力に比例して差が縮むと仮定する（線形）。20→80 の z は揺れ（試合を {AbilityMetricMatrix.Blocks} 組に分けたばらつき）から出していて控えめ＝実際は少し少なくて済む。");
        sb.AppendLine($"- **差{o.Delta:0}／差{o.Delta * 2:0}**: 差{o.Delta * 2:0} は「平均から ±{o.Delta:0} の2人」＝要る分母は差{o.Delta:0} の4分の1。");
        sb.AppendLine($"- **1シーズンの分母**: レギュラー1人が公式戦 {o.OfficialGames} ＋ 練習試合 {o.PracticeGames} ＝ {o.SeasonGames} 試合で全部出たとして。打者の指標＝チームの分母÷{o.Lineup}（打順の人数）、投手の指標＝チームの投手全体の分母の {o.AceShare:P0}（エース）。");
        sb.AppendLine($"  試合数は**目安**（実ゲームの日程の実測ではない）: 公式戦は春・夏・秋の県大会で中堅校が各2〜4試合、練習試合は週1回の上限（設計書03 §2・対外試合禁止の12〜3月上旬を除いた約30週）の半分。強豪は公式戦が増える。分母の数え方は指標ごと（O-Swing% なら「ゾーン外の球」）。");
        sb.AppendLine($"- **年**: 要る分母 ÷ 1シーズンの分母。在籍は3年（1年生は出場が少ない）。「3年超」は在籍中には読み切れない。");
        sb.AppendLine("- **形**: 5段の並びが直線でないとき注記（頭打ち・後半で急・中央の傾きが直線と違う・逆転）。中央の傾きが直線より鈍いと、実際の選手（50 付近に固まる）を読むには上の数より多く要る。");
        sb.AppendLine("- **混ざり**: 同じ指標を動かすほかの条件（揺れの3倍を超えたもの）の、能力が実際に動く差（Lv で同じ幅。特殊能力は有無そのまま）での動き÷この能力の動き。1倍以上＝この指標の値を読んでも、この能力のせいとは限らない（逆＝逆向き）。");
        sb.AppendLine("- **「-」**: 要る分母が出せない（20→80 で動かない・または揺れが0＝能力そのものを測る指標など）。「※揺れ程度」＝20→80 が揺れの3倍に届かず、表の数は当てにならない（実際は読めない）。「能力で決まる分」「選手間SD」の「-」は、切り口つきの主指標（PC7@G16 など）を測っていない・または標本が足りないとき。");
        sb.AppendLine("- **測っていない混ざり**: 相手の能力（打者の指標は対戦する投手の質でも動く）と球場・天候。この表の混ざりは自校の能力どうしと特殊能力だけ（相手側は `ability-sweep --pairs` の `opponent:` が別に見る）。");
        sb.AppendLine("- **能力で決まる分**: 選手どうしの本当の散らばり÷（それ＋1人の20試合ごとの揺れ）。1に近いほど20試合の値が実力を映す（`analytics-profile` の §4）。選手間SD＝指標の単位での散らばり。");
        sb.AppendLine();

        // 2. まとめ
        sb.AppendLine("## 2. まとめ（能力ごとの一番読みやすい主指標）");
        sb.AppendLine();
        sb.AppendLine($"| 能力 | 見える | 主指標 | 分母の種類 | 20→80 | 差{o.Delta:0}の年 | ±{o.Delta:0}の年 | 混ざり（最大） | 形 |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|");
        foreach (var g in rows.GroupBy(x => x.ConditionId))
        {
            var moved = g.Where(x => x.Move is { } m && Math.Abs(m.Z) >= AbilityMetricMatrix.MovedZ).ToList();
            if (moved.Count == 0)
            {
                var top = g.Where(x => x.Move is not null).OrderByDescending(x => Math.Abs(x.Move!.Z)).FirstOrDefault();
                var topText = top is null ? "" : $"（最大 {top.MetricId} {top.MetricName} {Z(top.Move!.Z)}）";
                var first = g.First();
                sb.AppendLine($"| {first.ConditionLabel} | {first.Visibility} | **揺れを超えて動く指標なし**{topText} | - | - | - | - | - | - |");
                continue;
            }
            var best = moved.Where(x => x.YearsSmall is not null).OrderBy(x => x.YearsSmall).FirstOrDefault() ?? moved[0];
            var mix = best.Mixes.Count > 0 ? $"{best.Mixes[0].Label} {Ratio(best.Mixes[0])}" : "なし";
            var actual = best.FromExpectation ? "" : "（実測）";
            sb.AppendLine($"| {best.ConditionLabel} | {best.Visibility} | {best.MetricId} {best.MetricName}{actual} | {Label(best.Kind)} | {Z(best.Move!.Z)} | {Y(best.YearsSmall)}（{YearsLabel(best.YearsSmall)}） | {Y(best.YearsLarge)} | {mix} | {(best.Shape.IsBent ? ShapeNote(best.Shape) : "直線")} |");
        }
        sb.AppendLine();

        // 3. 詳細
        sb.AppendLine("## 3. 主指標ごとの読み取り");
        sb.AppendLine();
        sb.AppendLine($"| 能力 | 見える | 主指標 | 分母の種類 | 低→高 | 20→80 | 要る分母（差{o.Delta:0}） | 要る分母（差{o.Delta * 2:0}） | 1シーズンの分母 | 年（差{o.Delta:0}） | 年（差{o.Delta * 2:0}） | 能力で決まる分 | 選手間SD | 形 |");
        sb.AppendLine("|---|---|---|---|---|---|---|---|---|---|---|---|---|---|");
        foreach (var x in rows)
        {
            if (x.Move is null)
            {
                sb.AppendLine($"| {x.ConditionLabel} | {x.Visibility} | {x.MetricId} {x.MetricName} | {Label(x.Kind)} | - | 測れず | - | - | - | - | - | {SpreadShare(x)} | {SpreadSd(x)} | - |");
                continue;
            }
            var actual = x.FromExpectation ? "" : "（実測）";
            var weak = Math.Abs(x.Move.Z) < AbilityMetricMatrix.MovedZ ? " ※揺れ程度" : "";
            sb.AppendLine($"| {x.ConditionLabel} | {x.Visibility} | {x.MetricId} {x.MetricName}{actual} | {Label(x.Kind)} | {Val(x.MetricId, x.Move.Low)}→{Val(x.MetricId, x.Move.High)} | {Z(x.Move.Z)}{weak} | {N(x.SamplesSmall)} | {N(x.SamplesLarge)} | {N(x.PerSeason)} | {Y(x.YearsSmall)} | {Y(x.YearsLarge)} | {SpreadShare(x)} | {SpreadSd(x)} | {(x.Shape.IsBent ? ShapeNote(x.Shape) : "直線")} |");
        }
        sb.AppendLine();

        // 4. 混ざり
        sb.AppendLine("## 4. 混ざり（同じ主指標を動かすほかの条件）");
        sb.AppendLine();
        sb.AppendLine("| 能力 | 主指標 | 混ざる条件（実際の差の動き÷この能力の動き） |");
        sb.AppendLine("|---|---|---|");
        foreach (var x in rows.Where(x => x.Move is not null))
        {
            var weak = Math.Abs(x.Move!.Z) < AbilityMetricMatrix.MovedZ;
            var mix = weak ? "（この能力の動きが揺れ程度＝比を出さない）" : x.Mixes.Count == 0 ? "なし" : string.Join("、", x.Mixes.Select(m => $"{m.Label} {Ratio(m)}（{Z(m.Z)}）"));
            sb.AppendLine($"| {x.ConditionLabel} | {x.MetricId} {x.MetricName} | {mix} |");
        }
        return sb.ToString();

        static string SpreadShare(Row x) => x.Spread is { } s ? s.Share.ToString("0.00", CultureInfo.InvariantCulture) : "-";
        static string SpreadSd(Row x) => x.Spread is { } s ? s.BetweenSd.ToString("0.000", CultureInfo.InvariantCulture) : "-";
    }
}
