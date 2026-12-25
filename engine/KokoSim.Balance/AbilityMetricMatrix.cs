using System.Globalization;
using System.Text;
using KokoSim.Engine.Analytics;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Analytics.Metrics;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;

namespace KokoSim.Balance;

/// <summary>
/// 能力×指標の表（設計書25 段階2）。能力の掃引（<see cref="AbilitySweep"/>）の試合を設計書24 の記録
/// （<see cref="GameEventFactory"/>）に通し、能力を変えたチーム全体を1人の選手として <see cref="MetricCalculator"/> で
/// 全指標を出す。指標の揺れは試合を <see cref="Blocks"/> 組に分けた組ごとの値のばらつきから見積もる（比でない指標も同じ扱い）。
///
/// <para>チームを1人にする方法: 変えたチームの全員に同じ <see cref="Player.SourceId"/>（<see cref="TeamPlayerId"/>）を振る。
/// 試合エンジンは SourceId を記録の名前付けにしか使わない＝試合は1ビットも変わらない（AbilityMetricMatrixTests が見張る）。
/// 打撃（自校の攻撃の半回）と投球（守備の半回）は記録の側で分かれるので、同じ ID でも混ざらない。</para>
///
/// <para>測るだけで判定はしない。期待は段階3で balance-targets.yaml に載せる。</para>
/// </summary>
public static class AbilityMetricMatrix
{
    /// <summary>能力を変えたチームの全員に振る ID。</summary>
    public const int TeamPlayerId = 1;

    /// <summary>揺れを見積もる組の数。</summary>
    public const int Blocks = 10;

    /// <summary>試合番号 i の先攻・後攻（偶数番号＝自校が先攻）。先攻・後攻は連続する2試合で1対になる。</summary>
    public static bool FocusIsAway(int gameIndex) => gameIndex % 2 == 0;

    /// <summary>
    /// 試合番号 i が属する組。先攻・後攻の1対（2試合）を単位に切る＝どの組にも先攻・後攻が半々で入る
    /// （組数が偶数のとき i % Blocks で切ると、先攻だけの組と後攻だけの組に割れて σ が過大になる・issue #1998）。
    /// </summary>
    public static int BlockOf(int gameIndex) => gameIndex / 2 % Blocks;

    /// <summary>「動いた」とみなす差（揺れの何倍か）。</summary>
    public const double MovedZ = 3.0;

    /// <summary>
    /// 段の並びの逆転の数。隣り合う段で、効く向き（<paramref name="z"/> の符号）と逆に、両段の標準誤差を合わせた揺れの <see cref="MovedZ"/> 倍を超えて動いた段。
    /// どちらかの段に揺れが無い（値が出た組が足りない）ときは比べない＝<see cref="AbilitySweep.LadderReversals"/> と同じ基準。
    /// </summary>
    public static int CountReversals(IReadOnlyList<AbilitySweep.Cell> ladder, string metricId, double z)
    {
        var count = 0;
        for (var i = 1; i < ladder.Count; i++)
        {
            if (!ladder[i - 1].Metrics!.Values.TryGetValue(metricId, out var a) || a.State != MetricState.Normal || a.Value is not { } va) continue;
            if (!ladder[i].Metrics!.Values.TryGetValue(metricId, out var b) || b.State != MetricState.Normal || b.Value is not { } vb) continue;
            if (!ladder[i - 1].Metrics!.StdErr.TryGetValue(metricId, out var se0) || !ladder[i].Metrics!.StdErr.TryGetValue(metricId, out var se1)) continue;
            var step = vb - va;
            var se = Math.Sqrt(se0 * se0 + se1 * se1);
            if (Math.Sign(step) == -Math.Sign(z) && Math.Abs(step) > MovedZ * se) count++;
        }
        return count;
    }

    /// <summary>1条件の指標（値と、その値の揺れ＝標準誤差）。</summary>
    public sealed record MetricSet(IReadOnlyDictionary<string, MetricValue> Values, IReadOnlyDictionary<string, double> StdErr);

    /// <summary>試合を記録に変えるときの見出し（自校＝能力を変えたチーム）。</summary>
    public static GameEventHeader HeaderFor(int gameIndex, bool focusAway) => new()
    {
        Year = 1, Sequence = gameIndex, Kind = TournamentKind.Summer, IsOfficial = true,
        OpponentId = 1, OpponentTier = Tier.D, ManagerIsAway = focusAway,
    };

    /// <summary>チームの全員（打順・控え・先発・主将）に同じ ID を振る。同じ選手は同じ写しにする（参照の同一性を保つ）。</summary>
    public static Team WithTeamId(Team t, int id = TeamPlayerId)
    {
        var map = new Dictionary<Player, Player>(ReferenceEqualityComparer.Instance);
        Player Id(Player p) => map.TryGetValue(p, out var q) ? q : map[p] = p with { SourceId = id };
        return t with
        {
            BattingOrder = t.BattingOrder.Select(Id).ToArray(),
            Reserves = t.Reserves.Select(Id).ToArray(),
            StartingPitcher = t.StartingPitcher is { } sp ? Id(sp) : null,
            Captain = t.Captain is { } c ? Id(c) : null,
        };
    }

    /// <summary>
    /// 記録から、能力を変えたチームの全指標と揺れを出す。<paramref name="stdErrIds"/> を渡すと、揺れはその Id の指標だけ見積もる
    /// （組ごとの評価もその指標だけ＝約90指標×10組の評価が要らない。値は全指標とも出す。null＝全指標の揺れ）。
    /// 切り口で絞った指標（<see cref="MetricKeys"/> のキー・例 PC7@G16）は、<paramref name="splitKeys"/> と <paramref name="stdErrIds"/> に
    /// あるものだけ足す（全部の切り口を出すと表が指標であふれ、重い）。
    /// </summary>
    public static MetricSet Collect(IReadOnlyList<GameEventLog> logs, StrikeZone zone, IReadOnlySet<string>? stdErrIds = null,
        IReadOnlyCollection<string>? splitKeys = null)
    {
        var extra = (splitKeys ?? Array.Empty<string>()).Concat(stdErrIds?.Where(MetricKeys.HasSplit) ?? Array.Empty<string>())
            .Distinct(StringComparer.Ordinal).ToArray();
        var full = Evaluate(logs, zone, extra: extra);
        var ids = stdErrIds is null ? null : stdErrIds.Where(full.ContainsKey).ToArray();
        var blocks = new Dictionary<string, MetricValue>[Blocks];
        Parallel.For(0, Blocks, k => blocks[k] = Evaluate(logs.Where((_, i) => BlockOf(i) == k).ToList(), zone, ids, extra));

        var se = new Dictionary<string, double>();
        foreach (var id in ids ?? (IEnumerable<string>)full.Keys)
        {
            var vs = blocks.Select(b => b.TryGetValue(id, out var v) && v.State == MetricState.Normal ? v.Value : null)
                .Where(v => v is not null).Select(v => v!.Value).ToList();
            if (vs.Count < Blocks / 2) continue;
            var mean = vs.Average();
            var sd = Math.Sqrt(vs.Sum(v => (v - mean) * (v - mean)) / (vs.Count - 1));
            se[id] = sd / Math.Sqrt(vs.Count);
        }
        return new MetricSet(full, se);
    }

    /// <summary>
    /// 最大値の指標。組に分けた最大値のばらつきは全体の最大値の揺れを表さない（全体の最大は組の最大の平均より大きく、
    /// 組どうしはほぼ同じ天井に張り付く）＝揺れが小さく出て、どの能力でも「動いた」に見える。表から外す。
    /// </summary>
    private static readonly HashSet<string> Extremes = new(StringComparer.Ordinal) { "B14", "F4" };

    /// <summary>表に出す指標か（個数・投球回・相手の強さは出場の多さや相手を映すだけ、最大値は揺れを見積もれない＝出さない）。</summary>
    public static bool IsShown(MetricDefinition d)
        => d.Format is not (MetricFormat.Count or MetricFormat.Innings or MetricFormat.Tier) && !Extremes.Contains(d.Id);

    private static Dictionary<string, MetricValue> Evaluate(IReadOnlyList<GameEventLog> logs, StrikeZone zone, string[]? only = null,
        string[]? extra = null)
    {
        var store = new AnalyticsEventStore();
        foreach (var g in logs) store.Add(g);
        var calc = new MetricCalculator(store, null, new AnalyticsCoefficients(), zone: zone);
        var q = new AnalyticsQuery(new PlayerKey(MatchRecordBook.ManagerKey, TeamPlayerId));
        if (only is not null) return calc.EvaluateKeys(only, q).ToDictionary(kv => kv.Key, kv => kv.Value);
        var all = calc.EvaluateAll(MetricSubject.Batter, q).Concat(calc.EvaluateAll(MetricSubject.Pitcher, q))
            .Concat(calc.EvaluateAll(MetricSubject.Fielder, q))
            .Where(v => IsShown(calc.Catalog[v.MetricId]))
            .ToDictionary(v => v.MetricId);
        if (extra is { Length: > 0 })
            foreach (var (key, v) in calc.EvaluateKeys(extra, q)) all[key] = v;
        return all;
    }

    // ── 読み方 ──

    /// <summary>1つの指標の 低→高 の動き。<see cref="Z"/>＝差÷揺れ（正＝上がる）。</summary>
    public sealed record Move(string MetricId, double Low, double High, double Z, double? Denominator);

    /// <summary>2つのセルの間で、値が両方そろった指標の動き（|Z| の大きい順）。</summary>
    public static IReadOnlyList<Move> Moves(AbilitySweep.Cell low, AbilitySweep.Cell high)
    {
        if (low.Metrics is not { } a || high.Metrics is not { } b) return Array.Empty<Move>();
        var moves = new List<Move>();
        foreach (var (id, lv) in a.Values)
        {
            if (lv.State != MetricState.Normal || !b.Values.TryGetValue(id, out var hv) || hv.State != MetricState.Normal) continue;
            if (!a.StdErr.TryGetValue(id, out var sl) || !b.StdErr.TryGetValue(id, out var sh)) continue;
            var diff = hv.Value!.Value - lv.Value!.Value;
            var se = Math.Sqrt(sl * sl + sh * sh);
            var z = se > 0 ? diff / se : diff == 0 ? 0 : Math.Sign(diff) * 99.0;
            var den = lv.Denominator is { } d1 && hv.Denominator is { } d2 ? (d1 + d2) / 2 : (double?)null;
            moves.Add(new Move(id, lv.Value.Value, hv.Value.Value, z, den));
        }
        return moves.OrderByDescending(m => Math.Abs(m.Z)).ThenBy(m => m.MetricId, StringComparer.Ordinal).ToList();
    }

    /// <summary>得点の差の揺れ（1σ）。1試合の得点の SD≈3.2（AbilitySweep のレポートと同じ目安）。</summary>
    public static double RunsDiffStdErr(int games) => Math.Sqrt(2) * 3.2 / Math.Sqrt(games);

    /// <summary>
    /// 得点も指標もどれも揺れの <see cref="MovedZ"/> 倍を超えて動かない＝無効化の候補。
    /// 数十個の指標のどれか1つでも3σを超えれば「動いた」にするので、実質は「結果がまったく同じ（その能力が試合に一度も読まれない）」
    /// しか捕まえない。弱い効き・主指標だけが動かない能力は拾わない（それは指標の期待の最小幅と段の逆転が見る）。
    /// </summary>
    public static bool LooksInert(AbilitySweep.Cell low, AbilitySweep.Cell high)
    {
        var runsSe = RunsDiffStdErr(low.Games);
        var runsMoved = Math.Abs(high.RunsFor - low.RunsFor) >= MovedZ * runsSe
                        || Math.Abs(high.RunsAgainst - low.RunsAgainst) >= MovedZ * runsSe;
        return !runsMoved && Moves(low, high).All(m => Math.Abs(m.Z) < MovedZ);
    }

    /// <summary>
    /// 1人の選手で低い側と高い側を2σで見分けるのに要る分母の数（その指標の数え方で＝球・打席・打球）。
    /// チーム全体の差が z のとき、標本 n の1人では z×√(n/N)。これが2になる n。
    /// </summary>
    public static double? SampleToRead(Move m)
        => m.Denominator is { } n && Math.Abs(m.Z) > 0 ? n * Math.Pow(2.0 / Math.Abs(m.Z), 2) : null;

    // ── レポート ──

    public static string Report(AbilitySweep.Result r)
    {
        var sb = new StringBuilder();
        var c = CultureInfo.InvariantCulture;
        var catalog = MetricCatalog.Default;
        string Name(string id) => $"{id} {MetricKeys.NameOf(catalog, id)}";
        string Val(string id, double v) => catalog[MetricKeys.MetricIdOf(id)].Text(new MetricValue(id, v, null, null, MetricState.Normal));
        string Z(double z) => (z >= 0 ? "+" : "−") + Math.Abs(z).ToString("0.0", c) + "σ";

        sb.AppendLine();
        sb.AppendLine("# 能力×指標（設計書25 段階2）");
        sb.AppendLine();
        sb.AppendLine($"- 1条件あたり {r.Games} 試合・シード {r.Seed}。能力を変えたチーム全体を1人として設計書24 の指標を出した。");
        sb.AppendLine($"- σ＝揺れ（試合を {Blocks} 組に分けた組ごとのばらつきから見積もった標準誤差）。差÷揺れが ±{MovedZ:0} を超えたものを「動いた」とする。");
        sb.AppendLine("- 同じ乱数の試合どうしを比べているので、本当の揺れはこれより小さい＝σは控えめ（大きく出にくい）。");
        sb.AppendLine("- 打者の指標＝能力を変えたチームが打ったとき、投手の指標（D・PC・E）＝そのチームの投手が投げたとき。");
        sb.AppendLine();

        // 1. 能力ごとに動いた指標
        sb.AppendLine("## 1. 能力ごとに動いた指標（低→高・大きい順に最大8つ）");
        sb.AppendLine();
        sb.AppendLine("| 条件 | 低→高 | 動いた数 | 動いた指標 |");
        sb.AppendLine("|---|---|---|---|");
        foreach (var (cond, ladder) in r.Ladders)
        {
            var moves = Moves(ladder[0], ladder[^1]);
            var moved = moves.Where(m => Math.Abs(m.Z) >= MovedZ).ToList();
            var text = string.Join("、", moved.Take(8).Select(m => $"{Name(m.MetricId)} {Val(m.MetricId, m.Low)}→{Val(m.MetricId, m.High)}（{Z(m.Z)}）"));
            sb.AppendLine($"| {cond.Label} | {cond.Low.ToString("0", c)}→{cond.High.ToString("0", c)} | {moved.Count} | {(text.Length > 0 ? text : "-")} |");
        }
        sb.AppendLine();

        // 2. 無効化の候補
        sb.AppendLine("## 2. 無効化の候補（得点も指標もどれも動かない）");
        sb.AppendLine();
        var inert = r.Ladders.Where(x => LooksInert(x.Ladder[0], x.Ladder[^1])).Select(x => x.Condition.Label).ToList();
        sb.AppendLine(inert.Count == 0 ? "なし" : string.Join("\n", inert.Select(l => "- " + l)));
        sb.AppendLine();
        sb.AppendLine("均一チームでは効く状況が無いだけのこともある（設計書25 §3 の注意）。まず場面を疑う。");
        sb.AppendLine();

        // 3. 指標ごとに効いている能力
        sb.AppendLine("## 3. 指標ごとに効いている能力（大きい順に最大6つ）");
        sb.AppendLine();
        sb.AppendLine("| 指標 | 効いている能力（低→高の差÷揺れ） |");
        sb.AppendLine("|---|---|");
        var byMetric = r.Ladders
            .SelectMany(x => Moves(x.Ladder[0], x.Ladder[^1]).Select(m => (x.Condition.Label, m)))
            .Where(x => Math.Abs(x.m.Z) >= MovedZ)
            .GroupBy(x => x.m.MetricId);
        // 定義の順に、素の指標のすぐ後へ同じ指標の切り口つきのキー（PC7@G18.High など）を並べる
        var byKey = byMetric.ToDictionary(x => x.Key, StringComparer.Ordinal);
        foreach (var def in catalog.Definitions)
        {
            var keys = new List<string> { def.Id };
            keys.AddRange(byKey.Keys.Where(k => k != def.Id && MetricKeys.MetricIdOf(k) == def.Id).OrderBy(k => k, StringComparer.Ordinal));
            foreach (var key in keys)
            {
                if (!byKey.TryGetValue(key, out var g)) continue;
                var list = g.OrderByDescending(x => Math.Abs(x.m.Z)).Take(6).Select(x => $"{x.Label} {Z(x.m.Z)}");
                sb.AppendLine($"| {Name(key)} | {string.Join("、", list)} |");
            }
        }
        sb.AppendLine();

        // 4. 5段の並び
        sb.AppendLine("## 4. 段の並び（大きく動いた指標の上位3つ）");
        sb.AppendLine();
        sb.AppendLine("後半÷前半＝(高−中)÷(中−低)。1前後なら直線、0に近いと頭打ち、負なら途中で逆向き。逆転＝隣り合う段で、揺れの3倍（MovedZ）を超えて逆向きに動いた段の数（どちらかの段に揺れが無ければ比べない）。50 ちょうどで乱数の引き方が変わる能力は中段が跳ねることがある（設計書25 §3）。");
        sb.AppendLine();
        sb.AppendLine("| 条件 | 指標 | 段ごとの値 | 後半÷前半 | 逆転 |");
        sb.AppendLine("|---|---|---|---|---|");
        foreach (var (cond, ladder) in r.Ladders)
        {
            if (ladder.Count < 3) continue;
            foreach (var m in Moves(ladder[0], ladder[^1]).Where(m => Math.Abs(m.Z) >= MovedZ).Take(3))
            {
                var vals = ladder.Select(cell => cell.Metrics!.Values.TryGetValue(m.MetricId, out var v) && v.State == MetricState.Normal ? v.Value : null).ToList();
                if (vals.Any(v => v is null)) continue;
                var mid = ladder.Count / 2;
                var first = vals[mid]!.Value - vals[0]!.Value;
                var second = vals[^1]!.Value - vals[mid]!.Value;
                var ratio = Math.Abs(first) > 1e-12 ? (second / first).ToString("0.00", c) : "-";
                var reversals = CountReversals(ladder, m.MetricId, m.Z);
                sb.AppendLine($"| {cond.Label} | {Name(m.MetricId)} | {string.Join(" / ", ladder.Select((cell, i) => $"{cell.Value.ToString("0", c)}:{Val(m.MetricId, vals[i]!.Value)}"))} | {ratio} | {(reversals > 0 ? $"**{reversals}段**" : "-")} |");
            }
        }
        sb.AppendLine();

        // 5. 読めるまでの標本
        sb.AppendLine("## 5. 1人の選手で低い側と高い側を見分けるのに要る標本（2σ）");
        sb.AppendLine();
        sb.AppendLine("分母の数はその指標の数え方（O-Swing% ならゾーン外の球、K% なら打席、Exit Velocity なら打球）。20 と 80 の極端な差を見分ける数なので、実際の選手どうしの差を読むにはもっと要る。");
        sb.AppendLine();
        sb.AppendLine("| 条件 | 指標 | 要る分母（1人） |");
        sb.AppendLine("|---|---|---|");
        foreach (var (cond, ladder) in r.Ladders)
        {
            foreach (var m in Moves(ladder[0], ladder[^1]).Where(m => Math.Abs(m.Z) >= MovedZ && m.Denominator is not null).Take(3))
                sb.AppendLine($"| {cond.Label} | {Name(m.MetricId)} | {SampleToRead(m)!.Value.ToString("0", c)} |");
        }
        return sb.ToString();
    }

    private static double Sq(double x) => x * x;
}
