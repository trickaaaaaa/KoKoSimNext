using KokoSim.Config;
using System.Globalization;
using System.Text;
using KokoSim.Engine.Analytics;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Analytics.Metrics;
using KokoSim.Engine.Analytics.Splits;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using KokoSim.Engine.Stats;

namespace KokoSim.Balance;

/// <summary>
/// 分析の指標の校正（設計書24 P3b・issue #1911）。本物の試合 → 記録（<see cref="GameEventFactory"/>）→ 指標
/// （<see cref="MetricCalculator"/>）を通して、比の線・FIP・LOB%・分位表・「能力で決まる分と揺れ」を測る。
/// <para>作り: 平均的な強さ（50）のチームを <see cref="Teams"/> 個作り、同じ顔ぶれのまま <see cref="BlockGames"/> 試合を1区切りとして
/// 何区切りも戦わせる（相手は毎試合ちがうチーム）。1選手の区切りごとの値の散らばり＝揺れ、選手の平均どうしの散らばり＝能力。</para>
/// 乱数は試合番号から作る＝並列の順序に依らず同シード同結果。
/// </summary>
public static class AnalyticsProfile
{
    public const int Teams = 40, BlockGames = 20;
    private const double Strength = 50.0;

    private sealed record Ball(double Ratio, double Expected, double Launch);

    public sealed record PitcherBlock(int Player, int Block, double Outs, double Er, double Runs, double Hr, double Bb, double K, double On)
    {
        public double Era => Er * 27.0 / Outs;
    }

    public static string Run(int games, ulong seed, bool skillsOnly = false)
    {
        var ctx = new GameContext();   // C# 既定＝実ゲームの係数（YAML と一致）
        var analytics = new AnalyticsCoefficients();
        if (skillsOnly)
        {
            var only = new StringBuilder();
            Skills(only, games, seed, new GameContext());
            return only.ToString();
        }
        var blocks = Math.Max(2, games / (Teams * BlockGames));
        games = blocks * Teams * BlockGames;

        var logs = new GameEventLog[games];
        Parallel.For(0, games, i => logs[i] = PlayGame(i, seed, ctx, null));

        var sb = new StringBuilder();
        L(sb, $"# 分析の指標の校正（issue #1911）");
        L(sb, $"");
        L(sb, $"強さ{Strength:0}のチーム {Teams} 個 × {blocks} 区切り × {BlockGames} 試合 ＝ {games} 試合・シード {seed}。測るのは自校側（打者も投手も）。");
        Ratios(sb, logs, ctx.Batting, analytics);
        var pitchers = PitcherBlocks(logs, blocks);
        Fip(sb, pitchers, analytics);
        Lob(sb, pitchers, analytics);
        Metrics(sb, logs, blocks, analytics, ctx);
        Skills(sb, Math.Max(400, games / 4), seed, ctx);
        return sb.ToString();
    }

    // ── 試合 ──

    private static Team Make(ulong seed, string name, int firstId, Func<Player, Player>? change = null)
    {
        var t = StrengthTeamFactory.Create(Strength, name, new Xoshiro256Random(seed)) with
            { Tactics = new AiTacticsBrain(new AiProfile(TacticalSense: 50, TierRank: 3, SchoolStyle.TotalBaseball)) };
        var map = new Dictionary<Player, Player>(ReferenceEqualityComparer.Instance);
        Player Id(Player p) => map.TryGetValue(p, out var q) ? q : map[p] = (change?.Invoke(p) ?? p) with { SourceId = firstId + map.Count };
        return t with
        {
            BattingOrder = t.BattingOrder.Select(Id).ToArray(),
            Reserves = t.Reserves.Select(Id).ToArray(),
            StartingPitcher = t.StartingPitcher is { } sp ? Id(sp) : null,
            Captain = t.Captain is { } c ? Id(c) : null,
        };
    }

    /// <summary>試合番号 → チーム（番号÷区切り）と区切り。自校は先攻と後攻を交互。</summary>
    private static GameEventLog PlayGame(int i, ulong seed, GameContext ctx, Func<Player, Player>? change)
    {
        var team = i % Teams;
        var own = Make(seed * 1_000_003UL + (ulong)team, "自校", 1 + team * 100, change);
        var opp = Make(seed * 7_000_003UL + 500_000UL + (ulong)i, "相手", 900_000);
        var away = i / Teams % 2 == 0;
        var r = GameEngine.Play(away ? own : opp, away ? opp : own, ctx, new Xoshiro256Random(seed * 13_000_027UL + (ulong)i));
        return GameEventFactory.From(r, new GameEventHeader
        {
            Year = 1, Sequence = i, Kind = TournamentKind.Summer, IsOfficial = true, OpponentId = 1, OpponentTier = Tier.D, ManagerIsAway = away,
        });
    }

    private static bool OwnBatting(GameEventLog g, PlateAppearanceEvent pa) => pa.IsTop == g.Header.ManagerIsAway;

    // ── 打球の比 ──

    private static double VeloFactor(double q, BattingCoefficients c)
    {
        const double min = 0.05;   // ContactModel.QualityMin
        double Line(double x) => c.MinQualityVeloFactor + (1.0 - c.MinQualityVeloFactor) * x;
        if (c.MishitQualityThreshold <= min || q >= c.MishitQualityThreshold) return Line(q);
        return c.MishitVeloFactorFloor + (Line(c.MishitQualityThreshold) - c.MishitVeloFactorFloor) * ((q - min) / (c.MishitQualityThreshold - min));
    }

    private static void Ratios(StringBuilder sb, GameEventLog[] logs, BattingCoefficients c, AnalyticsCoefficients a)
    {
        var balls = new List<(Ball B, double Ev, bool Hit, int Bases)>();
        foreach (var g in logs)
            foreach (var pa in g.PlateAppearances)
                if (OwnBatting(g, pa) && pa.BattedBall is { FoulFly: false, MaxExitVelocityKmh: > 0 } b && b.ContactQuality is { } q)
                    balls.Add((new Ball(b.ExitVelocityKmh / b.MaxExitVelocityKmh!.Value, VeloFactor(q, c), b.LaunchAngleDeg), b.ExitVelocityKmh,
                        b.Result.IsHit(), Bases(b.Result)));
        // ポップフライ・流し打ちは初速を上書きする＝打球の質から出る比と食い違う。
        var pop = balls.Where(x => Math.Abs(x.B.Ratio - x.B.Expected) > 1e-6 && x.B.Launch >= c.PopupLaunchMinDeg).ToList();
        var oppo = balls.Where(x => x.B.Ratio > x.B.Expected + 1e-6 && x.B.Launch < c.PopupLaunchMinDeg).ToList();
        L(sb, $"");
        L(sb, $"## 1. 初速÷満初速");
        L(sb, $"");
        L(sb, $"打球 {balls.Count} 本（うち初速を別の式で上書き: ポップフライ {Pct(pop.Count, balls.Count)}・流し打ち {Pct(oppo.Count, balls.Count)}・その他の食い違い {Pct(balls.Count(x => Math.Abs(x.B.Ratio - x.B.Expected) > 1e-6) - pop.Count - oppo.Count, balls.Count)}）");
        L(sb, $"");
        L(sb, $"| 対象 | 5% | 10% | 20% | 30% | 50% | 70% | 80% | 90% | 95% |");
        L(sb, $"|---|---|---|---|---|---|---|---|---|---|");
        foreach (var (name, set) in new[] { ("全部", balls), ("上書き無し", balls.Where(x => Math.Abs(x.B.Ratio - x.B.Expected) <= 1e-6).ToList()), ("ポップフライ", pop) })
            if (set.Count > 0)
            {
                var r = set.Select(x => x.B.Ratio).OrderBy(x => x).ToArray();
                L(sb, $"| {name} | {string.Join(" | ", new[] { .05, .1, .2, .3, .5, .7, .8, .9, .95 }.Select(p => Q(r, p).ToString("0.000", CultureInfo.InvariantCulture)))} |");
            }
        L(sb, $"");
        L(sb, $"| 比の帯 | 割合 | 打率 | 長打率 | 平均初速 |");
        L(sb, $"|---|---|---|---|---|");
        for (var lo = 0.30; lo < 1.15; lo += 0.05)
        {
            var set = balls.Where(x => x.B.Ratio >= lo && x.B.Ratio < lo + 0.05).ToList();
            if (set.Count > 0) L(sb, $"| {lo:0.00}〜{lo + 0.05:0.00} | {Pct(set.Count, balls.Count)} | {set.Average(x => x.Hit ? 1.0 : 0):0.000} | {set.Average(x => (double)x.Bases):0.000} | {set.Average(x => x.Ev):0.0} |");
        }
        L(sb, $"");
        L(sb, $"今の線: Hard（{a.HardMinRatio:0.00}以上）{Pct(balls.Count(x => x.B.Ratio >= a.HardMinRatio), balls.Count)}・Soft（{a.SoftMaxRatio:0.00}未満）{Pct(balls.Count(x => x.B.Ratio < a.SoftMaxRatio), balls.Count)}");
    }

    private static int Bases(PlateAppearanceResult r) => r switch
    {
        PlateAppearanceResult.Single => 1,
        PlateAppearanceResult.Double => 2,
        PlateAppearanceResult.Triple => 3,
        PlateAppearanceResult.HomeRun => 4,
        _ => 0,
    };

    // ── 投手 ──

    private static int BlockOf(GameEventLog g) => g.Header.Sequence / Teams / BlockGames;

    private static List<PitcherBlock> PitcherBlocks(GameEventLog[] logs, int blocks)
    {
        var acc = new SortedDictionary<(int, int), double[]>();   // outs, er, r, hr, bb, k, on
        double[] At(int id, int b) => acc.TryGetValue((id, b), out var x) ? x : acc[(id, b)] = new double[7];
        foreach (var g in logs)
        {
            var b = BlockOf(g);
            foreach (var pa in g.PlateAppearances)
            {
                if (OwnBatting(g, pa) || !pa.IsResolved || pa.PitcherId is not { } id) continue;
                var x = At(id, b);
                x[0] += pa.Outs;
                var r = pa.Result!.Value;
                if (r == PlateAppearanceResult.HomeRun) x[3]++;
                var walk = r is PlateAppearanceResult.Walk or PlateAppearanceResult.HitByPitch;
                if (walk) x[4]++;
                if (r == PlateAppearanceResult.Strikeout) x[5]++;
                if (walk || r.IsHit() || r == PlateAppearanceResult.ReachedOnError) x[6]++;
            }
            foreach (var s in g.BaseRunning)
                if (s.IsTop != g.Header.ManagerIsAway && !s.Success && s.PitcherId is { } id) At(id, b)[0]++;
            foreach (var o in g.RunnerOuts)
                if (o.IsTop != g.Header.ManagerIsAway && o.PitcherId is { } id) At(id, b)[0]++;
            foreach (var l in g.Runs)
                if (l.IsAway == g.Header.ManagerIsAway && l.Allowed > 0) { At(l.PlayerId, b)[2] += l.Allowed; At(l.PlayerId, b)[1] += l.EarnedAllowed; }
        }
        return acc.Select(kv => new PitcherBlock(kv.Key.Item1, kv.Key.Item2, kv.Value[0], kv.Value[1], kv.Value[2], kv.Value[3], kv.Value[4], kv.Value[5], kv.Value[6])).ToList();
    }

    private static PitcherBlock Sum(IEnumerable<PitcherBlock> xs)
    {
        var l = xs.ToList();
        return new PitcherBlock(l[0].Player, 0, l.Sum(x => x.Outs), l.Sum(x => x.Er), l.Sum(x => x.Runs), l.Sum(x => x.Hr), l.Sum(x => x.Bb), l.Sum(x => x.K), l.Sum(x => x.On));
    }

    private static void Fip(StringBuilder sb, List<PitcherBlock> all, AnalyticsCoefficients a)
    {
        const double minOuts = 60;   // 1区切りで20回以上投げた投手
        var rows = all.Where(x => x.Outs >= minOuts).ToList();
        var total = Sum(all);
        var lg = (Ip: total.Outs / 3, Ks: total.K, total.Hr, total.Bb);
        L(sb, $"");
        L(sb, $"## 2. FIP");
        L(sb, $"");
        L(sb, $"全体: 投球回 {lg.Ip:0}・防御率 {total.Era:0.00}・失点率 {total.Runs * 27 / total.Outs:0.00}・9回あたり 本塁打 {total.Hr * 27 / total.Outs:0.00}・四死球 {total.Bb * 27 / total.Outs:0.00}・三振 {total.K * 27 / total.Outs:0.00}");
        L(sb, $"");
        L(sb, $"区切りで20回以上投げた投手・区切り: {rows.Count} 件（投手 {rows.Select(x => x.Player).Distinct().Count()} 人）");
        // 投球回で重みづけした最小二乗: 防御率 ~ 定数 + a×本塁打/回 + b×四死球/回 − k×三振/回。前半の区切りで当て、後半で評価する。
        var mid = rows.Max(x => x.Block) / 2;
        var fit = rows.Where(x => x.Block <= mid).ToList();
        var test = rows.Where(x => x.Block > mid).ToList();
        double[] X(PitcherBlock p) => new[] { 1.0, p.Hr / (p.Outs / 3), p.Bb / (p.Outs / 3), p.K / (p.Outs / 3) };
        var beta = Ols(fit.Select(X).ToList(), fit.Select(p => p.Era).ToList(), fit.Select(p => p.Outs).ToList());
        var prior = total.Era - (a.FipHomeRun * lg.Hr + a.FipWalk * lg.Bb - a.FipStrikeOut * lg.Ks) / lg.Ip;
        double Pro(PitcherBlock p) => (a.FipHomeRun * p.Hr + a.FipWalk * p.Bb - a.FipStrikeOut * p.K) / (p.Outs / 3) + prior;
        double Fit(PitcherBlock p) => X(p).Zip(beta, (x, b) => x * b).Sum();
        L(sb, $"");
        L(sb, $"| 式 | 本塁打 | 四死球 | 三振 | 定数（防御率基準） |");
        L(sb, $"|---|---|---|---|---|");
        L(sb, $"| プロ野球の係数 | {a.FipHomeRun:0.0} | {a.FipWalk:0.0} | −{a.FipStrikeOut:0.0} | {prior:0.00} |");
        L(sb, $"| このゲームで当てた係数 | {beta[1]:0.0} | {beta[2]:0.0} | {beta[3]:0.0} | {beta[0]:0.00} |");
        L(sb, $"");
        L(sb, $"| 相関（当てはめに使っていない後半の区切り {test.Count} 件） | 値 |");
        L(sb, $"|---|---|");
        L(sb, $"| 同じ区切りの防御率 と FIP（プロの係数） | {Corr(test.Select(Pro), test.Select(p => p.Era)):0.00} |");
        L(sb, $"| 同じ区切りの防御率 と FIP（当てた係数） | {Corr(test.Select(Fit), test.Select(p => p.Era)):0.00} |");
        // 次の区切りの防御率をどれだけ言い当てるか（同じ投手の連続する2区切り）。
        var next = test.Join(test, p => (p.Player, p.Block + 1), q => (q.Player, q.Block), (p, q) => (p, q)).ToList();
        if (next.Count > 2)
        {
            L(sb, $"| 今の防御率 → 次の区切りの防御率（{next.Count} 組） | {Corr(next.Select(x => x.p.Era), next.Select(x => x.q.Era)):0.00} |");
            L(sb, $"| 今の FIP（プロ）→ 次の区切りの防御率 | {Corr(next.Select(x => Pro(x.p)), next.Select(x => x.q.Era)):0.00} |");
            L(sb, $"| 今の FIP（当てた）→ 次の区切りの防御率 | {Corr(next.Select(x => Fit(x.p)), next.Select(x => x.q.Era)):0.00} |");
        }
        var careers = all.GroupBy(x => x.Player).Select(Sum).Where(x => x.Outs >= 900).ToList();
        L(sb, $"| 通算（300回以上の {careers.Count} 人）の防御率 と FIP（プロ） | {Corr(careers.Select(Pro), careers.Select(p => p.Era)):0.00} |");
        L(sb, $"| 通算の防御率 と FIP（当てた） | {Corr(careers.Select(Fit), careers.Select(p => p.Era)):0.00} |");
    }

    private static void Lob(StringBuilder sb, List<PitcherBlock> all, AnalyticsCoefficients a)
    {
        var rows = all.Where(x => x.Outs >= 60).ToList();
        // 失点 ~ p×走者 + s×本塁打。残塁率 = (走者−失点)/(走者−c×本塁打) が本塁打に依らなくなる c＝s/(1−p)。
        var beta = Ols(rows.Select(x => new[] { x.On, x.Hr }).ToList(), rows.Select(x => x.Runs).ToList(), rows.Select(_ => 1.0).ToList());
        double Rate(PitcherBlock p, double c) => (p.On - p.Runs) / (p.On - c * p.Hr);
        var fitted = beta[1] / Math.Max(1e-9, 1 - beta[0]);
        L(sb, $"");
        L(sb, $"## 3. LOB%");
        L(sb, $"");
        L(sb, $"失点 ≒ {beta[0]:0.000}×走者 ＋ {beta[1]:0.00}×本塁打 → 本塁打の係数 c ＝ {fitted:0.00}（プロ野球の値 {a.LobHomeRunFactor:0.0}）");
        L(sb, $"");
        L(sb, $"| c | 平均 | 散らばり | 本塁打/回 との相関 | 防御率との相関 | 次の区切りの LOB% との相関 |");
        L(sb, $"|---|---|---|---|---|---|");
        foreach (var c in new[] { a.LobHomeRunFactor, fitted })
        {
            var v = rows.Select(p => Rate(p, c)).ToList();
            var next = rows.Join(rows, p => (p.Player, p.Block + 1), q => (q.Player, q.Block), (p, q) => (Rate(p, c), Rate(q, c))).ToList();
            L(sb, $"| {c:0.00} | {v.Average():0.000} | {Sd(v):0.000} | {Corr(v, rows.Select(p => p.Hr / p.Outs)):0.00} | {Corr(v, rows.Select(p => p.Era)):0.00} | {Corr(next.Select(x => x.Item1), next.Select(x => x.Item2)):0.00} |");
        }
    }

    // ── 全指標の分位と、能力で決まる分 ──

    /// <summary>指標1つの選手間・選手内の散らばり（<see cref="Variance"/>）。Share＝選手間÷（選手間＋選手内）。</summary>
    public sealed record MetricSpread(string MetricId, int Count, double BetweenSd, double WithinSd, double Share);

    /// <summary>1チーム・1区切りごとに、選手ごとの指標の値を集める（個数・ティア・サンプル不足は除く）。</summary>
    private static Dictionary<string, List<(int Player, double Value)>>[] CollectMetricValues(GameEventLog[] logs, int blocks, AnalyticsCoefficients a, GameContext ctx)
    {
        var values = new Dictionary<string, List<(int Player, double Value)>>[Teams * blocks];
        Parallel.For(0, Teams * blocks, k =>
        {
            var (team, block) = (k % Teams, k / Teams);
            var store = new AnalyticsEventStore();
            foreach (var g in logs) if (g.Header.Sequence % Teams == team && BlockOf(g) == block) store.Add(g);
            var calc = new MetricCalculator(store, null, a, zone: ctx.StrikeZone);
            var map = values[k] = new Dictionary<string, List<(int, double)>>();
            var ids = new SortedSet<int>();
            foreach (var g in store.Games)
                foreach (var pa in g.PlateAppearances)
                    if ((OwnBatting(g, pa) ? pa.BatterId : pa.PitcherId) is { } id) ids.Add(id);
            foreach (var id in ids)
            {
                var q = new AnalyticsQuery(new PlayerKey(MatchRecordBook.ManagerKey, id));
                foreach (var v in calc.EvaluateAll(MetricSubject.Batter, q).Concat(calc.EvaluateAll(MetricSubject.Pitcher, q))
                    .Concat(calc.EvaluateAll(MetricSubject.Fielder, q)))
                {
                    var def = calc.Catalog[v.MetricId];
                    // 個数は出場の多さを映すだけ、ティアは相手が一定＝対象外。下限の無い率は、母数が少ない選手を除くため分母10以上。
                    if (def.Format is MetricFormat.Count or MetricFormat.Innings or MetricFormat.Tier || v.State != MetricState.Normal) continue;
                    if (def.Minimum is null && v.Denominator is { } den && den < 10) continue;
                    if (!map.TryGetValue(v.MetricId, out var list)) map[v.MetricId] = list = new List<(int, double)>();
                    list.Add((id, v.Value!.Value));
                }
            }
        });
        return values;
    }

    private static MetricSpread SpreadOf(string id, List<(int Player, double Value)> all)
    {
        var (between, within) = Variance(all.GroupBy(x => x.Player).Select(g => g.Select(x => x.Value).ToList()).Where(g => g.Count >= 2).ToList());
        var share = between + within > 0 ? between / (between + within) : 0;
        return new MetricSpread(id, all.Count, Math.Sqrt(between), Math.Sqrt(within), share);
    }

    private static int SpreadBlocks(int games) => Math.Max(2, games / (Teams * BlockGames));

    /// <summary><see cref="MetricSpreads"/> が実際に回す試合数（区切りの倍数に丸める・最低2区切り）。</summary>
    public static int MetricSpreadGames(int games) => SpreadBlocks(games) * Teams * BlockGames;

    /// <summary>
    /// 指標ごとの「能力で決まる分」（選手間の散らばり÷全体）。能力の読み取りやすさの表（設計書25 段階6）が使う。
    /// 試合の作りは <see cref="Run"/> と同じ（強さ50のチーム <see cref="Teams"/> 個・1区切り <see cref="BlockGames"/> 試合）。
    /// </summary>
    public static IReadOnlyDictionary<string, MetricSpread> MetricSpreads(int games, ulong seed, string? coefficientsPath = null)
    {
        // 係数ファイルを渡したときはその値で測る（issue #3092）。無ければ従来どおり C#既定。
        var ctx = coefficientsPath is null ? new GameContext() : GameSimulation.BuildContext(coefficientsPath) with { Weather = null };
        var analytics = coefficientsPath is null ? new AnalyticsCoefficients() : CoefficientsLoader.LoadFromFile(coefficientsPath).Analytics;
        var blocks = SpreadBlocks(games);
        var logs = new GameEventLog[blocks * Teams * BlockGames];
        Parallel.For(0, logs.Length, i => logs[i] = PlayGame(i, seed, ctx, null));
        var values = CollectMetricValues(logs, blocks, analytics, ctx);
        var result = new Dictionary<string, MetricSpread>();
        foreach (var def in MetricCatalog.Default.Definitions)
        {
            var all = values.Where(m => m.ContainsKey(def.Id)).SelectMany(m => m[def.Id]).ToList();
            if (all.Count >= 20) result[def.Id] = SpreadOf(def.Id, all);
        }
        return result;
    }

    private static void Metrics(StringBuilder sb, GameEventLog[] logs, int blocks, AnalyticsCoefficients a, GameContext ctx)
    {
        var values = CollectMetricValues(logs, blocks, a, ctx);
        L(sb, $"");
        L(sb, $"## 4. 分位表と、能力で決まる分（1区切り＝{BlockGames}試合・サンプル不足を除く）");
        L(sb, $"");
        L(sb, $"「能力で決まる分」＝選手どうしの本当の散らばり ÷（それ＋1人の中の区切りごとの散らばり）。1に近いほど、20試合の値が実力を映す。");
        L(sb, $"");
        L(sb, $"| 番号 | 名称 | 件数 | 10% | 25% | 50% | 75% | 90% | 能力の散らばり | 揺れ | 能力で決まる分 |");
        L(sb, $"|---|---|---|---|---|---|---|---|---|---|---|");
        foreach (var def in MetricCatalog.Default.Definitions)
        {
            var all = values.Where(m => m.ContainsKey(def.Id)).SelectMany(m => m[def.Id]).ToList();
            if (all.Count < 20) continue;
            var sorted = all.Select(x => x.Value).OrderBy(x => x).ToArray();
            string T(double v) => def.Text(new MetricValue(def.Id, v, null, null, MetricState.Normal));
            var sp = SpreadOf(def.Id, all);
            L(sb, $"| {def.Id} | {def.Name} | {all.Count} | {string.Join(" | ", new[] { .1, .25, .5, .75, .9 }.Select(p => T(Q(sorted, p))))} | {sp.BetweenSd:0.000} | {sp.WithinSd:0.000} | {sp.Share:0.00} |");
        }
    }

    /// <summary>一元配置の分散成分（選手間・選手内）。区切りの数が選手ごとに違ってよい。</summary>
    public static (double Between, double Within) Variance(List<List<double>> groups)
    {
        if (groups.Count < 2) return (0, 0);
        double n = groups.Sum(g => g.Count), k = groups.Count;
        var grand = groups.Sum(g => g.Sum()) / n;
        var ssw = groups.Sum(g => g.Sum(x => (x - g.Average()) * (x - g.Average())));
        var ssb = groups.Sum(g => g.Count * (g.Average() - grand) * (g.Average() - grand));
        if (n - k <= 0) return (0, 0);
        var within = ssw / (n - k);
        var n0 = (n - groups.Sum(g => (double)g.Count * g.Count) / n) / (k - 1);
        return (Math.Max(0, (ssb / (k - 1) - within) / n0), within);
    }

    // ── 既にある個体差が切り口で読めるか ──

    private static void Skills(StringBuilder sb, int games, ulong seed, GameContext baseCtx)
    {
        // 精神面の個体差は大会の段階で効きが変わる。読めるかの上限を見るため、一番強く効く条件（決勝・負けたら引退）にする。
        var ctx = baseCtx with { PressureStageBonus = 3, RetirementOnLine = true };
        Func<Player, Player> With(Skill s) => p => p with { Skills = p.Skills.Acquire(s) };
        (int H, int Ab) Count(GameEventLog[] logs, bool batting, Func<PlateAppearanceEvent, bool> f)
        {
            int h = 0, ab = 0;
            foreach (var g in logs)
                foreach (var pa in g.PlateAppearances)
                    if (pa.IsResolved && OwnBatting(g, pa) == batting && f(pa) && pa.IsAtBat) { ab++; if (pa.Result!.Value.IsHit()) h++; }
            return (h, ab);
        }
        GameEventLog[] Play(Func<Player, Player> change)
        {
            var logs = new GameEventLog[games];
            Parallel.For(0, games, i => logs[i] = PlayGame(i, seed + 77, ctx, p => change(p with { Skills = SkillSet.Empty })));
            return logs;
        }
        var none = Play(p => p);
        L(sb, $"");
        L(sb, $"## 5. 既にある個体差が切り口で読めるか（自校の全員に持たせて {games} 試合・無しと比べる。決勝・負けたら引退の条件＝一番強く効く）");
        L(sb, $"");
        L(sb, $"| 個体差 | 指標 | 無し | 有り | 差 | その場面でない打席の差 | 差の標準誤差 | 1人の差を2標準誤差で見るのに要る打数 |");
        L(sb, $"|---|---|---|---|---|---|---|---|");
        bool Risp(PlateAppearanceEvent p) => p.BaseSecondBefore || p.BaseThirdBefore;
        bool Late(PlateAppearanceEvent p) => p.Inning >= 7;
        bool Lefty(PlateAppearanceEvent p) => p.PitcherThrows == Handedness.Left;
        GameEventLog[]? slowStarterLogs = null;
        foreach (var (name, metric, batting, change, f) in new (string, string, bool, Func<Player, Player>, Func<PlateAppearanceEvent, bool>)[]
                 {
                     ("チャンス○", "得点圏打率", true, With(Skill.ClutchHitter), Risp),
                     ("チャンス×", "得点圏打率", true, With(Skill.ChokeHitter), Risp),
                     ("ピンチ○", "得点圏の被打率", false, With(Skill.ClutchPitcher), Risp),
                     ("ピンチ×", "得点圏の被打率", false, With(Skill.ChokePitcher), Risp),
                     ("尻上がり（投手）", "終盤の被打率（救援込み・効きは5b）", false, With(Skill.SlowStarterPitch), Late),
                     ("目慣れ（野手）", "終盤の打率", true, With(Skill.SlowStarterBat), Late),
                     ("対左の経験ゼロ", "対左投手打率", true, p => p with { LeftExperiencePa = 0 }, Lefty),
                 })
        {
            var logs = Play(change);
            if (name == "尻上がり（投手）") slowStarterLogs = logs;
            var (a, b) = (Count(none, batting, f), Count(logs, batting, f));
            var (c, d) = (Count(none, batting, p => !f(p)), Count(logs, batting, p => !f(p)));
            if (a.Ab == 0 || b.Ab == 0 || c.Ab == 0 || d.Ab == 0) { L(sb, $"| {name} | {metric} | - | - | - | - | - | - |"); continue; }
            double r0 = (double)a.H / a.Ab, r1 = (double)b.H / b.Ab, diff = r1 - r0;
            var se = Math.Sqrt(r0 * (1 - r0) / a.Ab + r1 * (1 - r1) / b.Ab);
            var need = Math.Abs(diff) > 2 * se ? (4 * r0 * (1 - r0) / (diff * diff)).ToString("0", CultureInfo.InvariantCulture) : "差が誤差の内";
            L(sb, $"| {name} | {metric} | {r0:0.000} | {r1:0.000} | {diff:+0.000;-0.000} | {(double)d.H / d.Ab - (double)c.H / c.Ab:+0.000;-0.000} | {se:0.000} | {need} |");
        }
        if (slowStarterLogs is not null) SlowStarterPitchBreakdown(sb, none, slowStarterLogs);
    }

    /// <summary>
    /// 尻上がり（投手）の切り分け（issue #1941）。上の表は救援も含めた「7回以降」で測るので、効く形（登板からの対戦打者数で伸びる）を
    /// 先発だけ・登板からの対戦打者数別に測り直す。自校が守っている打席だけ。先発＝自校の最初の投手。
    /// </summary>
    private static void SlowStarterPitchBreakdown(StringBuilder sb, GameEventLog[] none, GameEventLog[] with)
    {
        var buckets = new (string Name, int From, int To)[] { ("1〜9人目", 0, 8), ("10〜18人目", 9, 17), ("19〜27人目", 18, 26), ("28人目〜", 27, int.MaxValue) };
        // 先発の打席だけを、その投手が登板から何人目かと一緒に集める。
        List<(int PriorBf, int Inning, PlateAppearanceResult R)> Collect(GameEventLog[] logs, bool starterOnly)
        {
            var list = new List<(int, int, PlateAppearanceResult)>();
            foreach (var g in logs)
            {
                var bf = new Dictionary<int, int>();
                int? starter = null;
                foreach (var pa in g.PlateAppearances)
                {
                    if (OwnBatting(g, pa) || pa.PitcherId is not { } id) continue;
                    starter ??= id;
                    if (!pa.IsResolved) continue;
                    var prior = bf.GetValueOrDefault(id);
                    bf[id] = prior + 1;
                    if ((id == starter) == starterOnly) list.Add((prior, pa.Inning, pa.Result!.Value));
                }
            }
            return list;
        }
        string Cell(List<(int PriorBf, int Inning, PlateAppearanceResult R)> xs, List<(int PriorBf, int Inning, PlateAppearanceResult R)> ys)
        {
            double Rate(List<(int PriorBf, int Inning, PlateAppearanceResult R)> v, Func<PlateAppearanceResult, bool> num, Func<PlateAppearanceResult, bool> den)
            { var d = v.Count(x => den(x.R)); return d == 0 ? double.NaN : (double)v.Count(x => num(x.R)) / d; }
            string One(Func<PlateAppearanceResult, bool> num, Func<PlateAppearanceResult, bool> den)
            {
                var (r0, r1) = (Rate(xs, num, den), Rate(ys, num, den));
                int n0 = xs.Count(x => den(x.R)), n1 = ys.Count(x => den(x.R));
                if (n0 == 0 || n1 == 0) return "-";
                var se = Math.Sqrt(r0 * (1 - r0) / n0 + r1 * (1 - r1) / n1);
                return $"{r0:0.000}→{r1:0.000} ({r1 - r0:+0.000;-0.000}±{se:0.000})";
            }
            return $"{xs.Count}/{ys.Count} | {One(r => r.IsHit(), r => r.IsAtBat())} | {One(r => r == PlateAppearanceResult.Walk, _ => true)} | {One(r => r == PlateAppearanceResult.Strikeout, _ => true)}";
        }
        L(sb, $"");
        L(sb, $"### 5b. 尻上がり（投手）の切り分け（無し→有り・差±標準誤差・自校が守る打席）");
        L(sb, $"");
        L(sb, $"| 対象 | 区切り | 打席（無し/有り） | 被打率 | 四球率 | 三振率 |");
        L(sb, $"|---|---|---|---|---|---|");
        foreach (var (label, starterOnly) in new[] { ("先発", true), ("救援", false) })
        {
            var (a, b) = (Collect(none, starterOnly), Collect(with, starterOnly));
            foreach (var (bn, from, to) in buckets)
                L(sb, $"| {label} | 登板から{bn} | {Cell(a.Where(x => x.PriorBf >= from && x.PriorBf <= to).ToList(), b.Where(x => x.PriorBf >= from && x.PriorBf <= to).ToList())} |");
            foreach (var (bn, from, to) in new[] { ("1〜3回", 1, 3), ("4〜6回", 4, 6), ("7回〜", 7, 99) })
                L(sb, $"| {label} | {bn} | {Cell(a.Where(x => x.Inning >= from && x.Inning <= to).ToList(), b.Where(x => x.Inning >= from && x.Inning <= to).ToList())} |");
        }
    }

    // ── 計算 ──

    /// <summary>重みつき最小二乗（正規方程式を掃き出しで解く）。</summary>
    public static double[] Ols(List<double[]> x, List<double> y, List<double> w)
    {
        var n = x[0].Length;
        var m = new double[n, n + 1];
        for (var k = 0; k < x.Count; k++)
            for (var i = 0; i < n; i++)
            {
                for (var j = 0; j < n; j++) m[i, j] += w[k] * x[k][i] * x[k][j];
                m[i, n] += w[k] * x[k][i] * y[k];
            }
        for (var i = 0; i < n; i++)
        {
            var pivot = i;
            for (var r = i + 1; r < n; r++) if (Math.Abs(m[r, i]) > Math.Abs(m[pivot, i])) pivot = r;
            for (var j = 0; j <= n; j++) (m[i, j], m[pivot, j]) = (m[pivot, j], m[i, j]);
            if (Math.Abs(m[i, i]) < 1e-12) continue;
            for (var r = 0; r < n; r++)
            {
                if (r == i) continue;
                var f = m[r, i] / m[i, i];
                for (var j = i; j <= n; j++) m[r, j] -= f * m[i, j];
            }
        }
        return Enumerable.Range(0, n).Select(i => Math.Abs(m[i, i]) < 1e-12 ? 0 : m[i, n] / m[i, i]).ToArray();
    }

    public static double Corr(IEnumerable<double> a, IEnumerable<double> b)
    {
        var (x, y) = (a.ToArray(), b.ToArray());
        if (x.Length < 2) return 0;
        double mx = x.Average(), my = y.Average(), sxy = 0, sx = 0, sy = 0;
        for (var i = 0; i < x.Length; i++) { sxy += (x[i] - mx) * (y[i] - my); sx += (x[i] - mx) * (x[i] - mx); sy += (y[i] - my) * (y[i] - my); }
        return sx > 0 && sy > 0 ? sxy / Math.Sqrt(sx * sy) : 0;
    }

    private static double Sd(List<double> v) { var m = v.Average(); return Math.Sqrt(v.Sum(x => (x - m) * (x - m)) / Math.Max(1, v.Count - 1)); }

    /// <summary>分位点（並べ替え済み・線形補間）。</summary>
    public static double Q(double[] sorted, double p)
    {
        var at = p * (sorted.Length - 1);
        var i = (int)Math.Floor(at);
        return i + 1 < sorted.Length ? sorted[i] + (at - i) * (sorted[i + 1] - sorted[i]) : sorted[i];
    }

    private static string Pct(int n, int of) => of > 0 ? (100.0 * n / of).ToString("0.0", CultureInfo.InvariantCulture) + "%" : "-";
    private static void L(StringBuilder sb, FormattableString s) => sb.AppendLine(FormattableString.Invariant(s));
}
