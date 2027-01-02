using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Analytics.Splits;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Players;
using KokoSim.Engine.Stats;

namespace KokoSim.Engine.Analytics.Metrics;

/// <summary>
/// 指標の計算の入口（設計書24）。画面はここだけを呼ぶ。乱数を使わない純関数で、試合には触れない。
/// <paramref name="ownStats"/> は自校の成績カウンタ（全期間の基本成績の出どころ）。無ければすべて記録から数える。
/// </summary>
public sealed class MetricCalculator
{
    private readonly AnalyticsEventStore _events;
    private readonly PlayerStatStore? _ownStats;
    private readonly StrikeZone _zone;

    public MetricCalculator(
        AnalyticsEventStore events, PlayerStatStore? ownStats = null, AnalyticsCoefficients? coefficients = null,
        MetricCatalog? catalog = null, StrikeZone? zone = null)
    {
        _events = events;
        _ownStats = ownStats;
        Coefficients = coefficients ?? new AnalyticsCoefficients();
        Catalog = catalog ?? MetricCatalog.Default;
        _zone = zone ?? new StrikeZone();
    }

    /// <summary>計算のもとの試合の記録。</summary>
    public IReadOnlyList<GameEventLog> Games => _events.Games;
    public AnalyticsCoefficients Coefficients { get; }
    public MetricCatalog Catalog { get; }

    /// <summary>1つの指標。<paramref name="team"/> を渡すとチーム内の順位も出す（本人を含む一覧）。</summary>
    public MetricValue Evaluate(string metricId, AnalyticsQuery query, IReadOnlyList<PlayerKey>? team = null)
    {
        var def = Catalog[metricId];
        return Ranked(def, Compute(def, InputsFor(query)), query, TeamInputs(query, team));
    }

    /// <summary>指定した指標をまとめて（材料を1回だけ集める）。順位は付けない。同じ範囲・切り口で何本も出すときに <see cref="Evaluate"/> を並べない。</summary>
    public IReadOnlyDictionary<string, MetricValue> EvaluateMany(IEnumerable<string> metricIds, AnalyticsQuery query)
    {
        var inputs = InputsFor(query);
        var result = new Dictionary<string, MetricValue>();
        foreach (var id in metricIds) result[id] = Compute(Catalog[id], inputs);
        return result;
    }

    /// <summary>
    /// 「指標×切り口」のキー（<see cref="MetricKeys"/>）でまとめて。切り口ごとに材料を1回だけ集め、問い合わせの切り口に足して数える。
    /// 返す値の <see cref="MetricValue.MetricId"/> はキーのまま。順位は付けない。
    /// </summary>
    public IReadOnlyDictionary<string, MetricValue> EvaluateKeys(IEnumerable<string> keys, AnalyticsQuery query)
    {
        var result = new Dictionary<string, MetricValue>();
        foreach (var group in keys.Distinct().Select(k => (Key: k, Parsed: MetricKeys.Parse(k))).GroupBy(x => x.Parsed.Split?.Id ?? ""))
        {
            var split = group.First().Parsed.Split;
            var inputs = InputsFor(split is null ? query : query with { Splits = query.Splits.Append(split).ToList() });
            foreach (var (key, (id, _)) in group) result[key] = Compute(Catalog[id], inputs) with { MetricId = key };
        }
        return result;
    }

    /// <summary>ある対象の全指標（材料を1回だけ集める）。</summary>
    public IReadOnlyList<MetricValue> EvaluateAll(MetricSubject subject, AnalyticsQuery query, IReadOnlyList<PlayerKey>? team = null)
    {
        var inputs = InputsFor(query);
        var others = TeamInputs(query, team);
        return Catalog.For(subject).Select(d => Ranked(d, Compute(d, inputs), query, others)).ToList();
    }

    /// <summary>
    /// 複数の対象（打者と投手など）の全指標を、材料と順位の比較用の材料を1回ずつだけ集めて出す（issue #2537）。
    /// 値は <see cref="EvaluateAll"/> を対象ごとに呼んだときと同じ。
    /// </summary>
    public IReadOnlyDictionary<MetricSubject, IReadOnlyList<MetricValue>> EvaluateSubjects(
        IReadOnlyList<MetricSubject> subjects, AnalyticsQuery query, IReadOnlyList<PlayerKey>? team = null)
    {
        var inputs = InputsFor(query);
        var others = TeamInputs(query, team);
        var result = new Dictionary<MetricSubject, IReadOnlyList<MetricValue>>();
        foreach (var subject in subjects)
            result[subject] = Catalog.For(subject).Select(d => Ranked(d, Compute(d, inputs), query, others)).ToList();
        return result;
    }

    /// <summary>年度別推移（G12）。学年1〜3×春夏秋の9点を古い順に。試合が無い期は「なし」＝線を切る。</summary>
    public IReadOnlyList<(int Grade, SeasonPeriod Period, MetricValue Value)> Trend(string metricId, AnalyticsQuery query)
    {
        var points = new List<(int, SeasonPeriod, MetricValue)>();
        for (var grade = 1; grade <= 3; grade++)
            foreach (var period in new[] { SeasonPeriod.Spring, SeasonPeriod.Summer, SeasonPeriod.Autumn })
            {
                var split = AnalyticsSplits.GradePeriod(grade, period);
                var q = query with { Splits = query.Splits.Append(split).ToList() };
                var inputs = InputsFor(q);
                var def = Catalog[metricId];
                var played = def.Subject switch
                {
                    MetricSubject.Batter => inputs.Batting.Games,
                    MetricSubject.Fielder => inputs.FieldingGames,
                    _ => inputs.Pitching.Games,
                };
                points.Add((grade, period, played > 0 ? Compute(def, inputs) : new MetricValue(metricId, null, null, null, MetricState.None)));
            }
        return points;
    }

    /// <summary>その範囲・切り口で投げた球種（多い順。バントの構え・ピッチアウトの球は数えない）。</summary>
    public IReadOnlyList<PitchType> PitchTypesOf(AnalyticsQuery query)
        => InputsFor(query with { PitchType = null }).Thrown.GroupBy(p => p.Type)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => g.Key).ToList();

    /// <summary>ゾーン別打率（3×3・9マス。上の段の左から。捕手から見た向き）。順位・全国の位置は付けない（issue #1968）。</summary>
    public IReadOnlyList<MetricValue> ZoneBattingAverage(AnalyticsQuery query)
        => ZoneGridMetrics.BattingAverage(InputsFor(query));

    /// <summary>投球位置（5×5・25マス。真ん中の3×3 がゾーン）。打者の打席側ごと。順位・全国の位置は付けない（issue #1968）。</summary>
    public IReadOnlyList<MetricValue> PitchLocation(AnalyticsQuery query, Handedness batterSide)
        => ZoneGridMetrics.PitchLocation(InputsFor(query), batterSide);

    /// <summary>打った打球（R5）と立った打席側。打球方向の点の図用（issue #1969）。切り口・範囲が掛かる。</summary>
    public IReadOnlyList<(BattedBallEvent Ball, Handedness Side)> BattedBalls(AnalyticsQuery query)
        => InputsFor(query).Balls;

    /// <summary>出場した試合の行（新しい順。直近の試合・登板の記録＝issue #1969・#1960）。範囲だけを見る。</summary>
    public IReadOnlyList<PlayerGameLogRow> GameLog(AnalyticsQuery query, int limit = int.MaxValue)
        => PlayerGameLog.Build(_events, query, limit);

    /// <summary>
    /// 投げた球の変化量（R4。球種・横変化[cm]＝投げ手側が＋・縦変化[cm]）。変化量の散布図用（issue #1960）。
    /// 球種の指定は効かない（全球種）。
    /// </summary>
    public IReadOnlyList<(PitchType Type, double ArmSideCm, double VerticalCm)> PitchMovements(AnalyticsQuery query)
        => InputsFor(query with { PitchType = null }).Thrown
            .Select(p => (p.Type, MetricInputs.ArmSideBreakM(p) * 100.0, p.VerticalBreakM * 100.0)).ToList();

    private MetricInputs InputsFor(AnalyticsQuery q) => MetricInputs.Build(_events, _ownStats, Coefficients, _zone, q);

    private List<(PlayerKey Player, MetricInputs Inputs)> TeamInputs(AnalyticsQuery query, IReadOnlyList<PlayerKey>? team)
        => (team ?? new List<PlayerKey>()).Where(p => p != query.Player).Distinct()
            .Select(p => (p, InputsFor(query with { Player = p }))).ToList();

    private MetricValue Compute(MetricDefinition def, MetricInputs inputs)
    {
        var raw = def.Compute(inputs);
        var state = raw.Value is null ? MetricState.None
            : def.Minimum is { } min && raw.Sample is { } n && n < min(Coefficients) ? MetricState.Insufficient
            : MetricState.Normal;
        return new MetricValue(def.Id, raw.Value, raw.Numerator, raw.Denominator, state);
    }

    /// <summary>チーム内の順位。比べるのは「正常」の値どうしだけ（サンプル不足・なしの選手は順位の外）。</summary>
    private MetricValue Ranked(
        MetricDefinition def, MetricValue mine, AnalyticsQuery query, List<(PlayerKey Player, MetricInputs Inputs)> others)
    {
        if (others.Count == 0 || def.Baseline == MetricBaseline.None || mine.State != MetricState.Normal) return mine;
        var better = 0;
        foreach (var (_, inputs) in others)
        {
            var v = Compute(def, inputs);
            if (v.State != MetricState.Normal) continue;
            if (def.Baseline == MetricBaseline.HigherIsBetter ? v.Value > mine.Value : v.Value < mine.Value) better++;
        }
        return mine with { Rank = better + 1 };
    }
}
