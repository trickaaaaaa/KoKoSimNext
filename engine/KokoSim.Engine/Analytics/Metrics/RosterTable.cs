using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Stats;

namespace KokoSim.Engine.Analytics.Metrics;

public enum RosterTableKind { Batting, Pitching }

/// <summary>並べ替えの状態（どの列を・どちら向きで）。</summary>
public readonly record struct RosterSort(string ColumnId, bool Descending);

/// <summary>部員1人（<see cref="Key"/> は呼び出し側が行を引く印。背番号が無ければ null）。</summary>
public sealed record RosterMember(int Key, PlayerKey Player, int? Number, bool HasPitching);

/// <summary>表の1行。<see cref="Values"/> は指標の番号 → 値。</summary>
public sealed record RosterTableRow(int Key, int? Number, IReadOnlyDictionary<string, MetricValue> Values);

/// <summary>並べ替えた結果の1行。<see cref="Dimmed"/>＝規定に届かない選手の行（率の列で並べたときだけ立つ）。</summary>
public sealed record RosterTableLine(RosterTableRow Row, bool Dimmed);

/// <summary>
/// 選手分析の［一覧］の列（左から。2026-12-05 オーナー承認・issue #2107）。指標の名前・向き・書式は <see cref="MetricCatalog"/> が単一ソース。
/// </summary>
public static class RosterTableColumns
{
    public static readonly IReadOnlyList<string> Batting = new[]
    {
        "A12", "A1", "A2", "A3", "A4", "A5", "A6", "A7", "A8", "A9", "A24SB", "A24CS", "A27", "A28", "A29", "A30", "A11",
        "A13", "A14", "A15", "A19", "A20", "A16", "A17", "A18", "A25", "A21", "A22", "A23", "A26",
        "B6", "B8", "B7", "B1", "B2", "B3", "B4", "B5", "B13", "B14", "B15", "B16", "B10", "B11", "B12",
        "C1", "C2", "C3", "C4", "C5", "C6", "C7", "C8", "C9",
    };

    public static readonly IReadOnlyList<string> Pitching = new[]
    {
        "D2", "D1", "D19", "D3", "D4", "D5", "D7", "D20", "D21", "D14", "D18", "D10", "D9", "D8", "D15", "D16", "D13", "D17", "D11", "D12",
        "E1", "E2", "E4", "E5", "E9", "E11",
        "PB6", "PB8", "PB7", "PB1", "PB2", "PB3", "PB4", "PB5", "PB13", "PB15", "PB16",
        "PC9", "PC8", "PC1", "PC2", "PC3", "PC4", "PC5", "PC6", "PC7",
        "E3", "E6", "E7", "E8",
    };

    public static IReadOnlyList<string> Of(RosterTableKind kind) => kind == RosterTableKind.Batting ? Batting : Pitching;

    /// <summary>最初に並べる列（打撃＝打席・投手＝投球回。多い順）。</summary>
    public static RosterSort DefaultSort(RosterTableKind kind) => new(kind == RosterTableKind.Batting ? "A2" : "D3", true);

    /// <summary>率の列か（規定に届かない選手を下へ回す対象）。数える列（個数・投球回）は全員を普通に並べる。</summary>
    public static bool IsRated(MetricDefinition def) => def.Format is not (MetricFormat.Count or MetricFormat.Innings);
}

/// <summary>
/// 選手分析の［一覧］の表（部員全員×列。issue #2107）。値は <see cref="MetricCalculator"/> が出したものを並べるだけで、
/// ここは並び順と規定の判定だけを持つ。
/// </summary>
public sealed class RosterTable
{
    private readonly MetricCatalog _catalog;

    public RosterTable(RosterTableKind kind, IReadOnlyList<RosterTableRow> rows, int requiredPlateAppearances, int requiredOuts, MetricCatalog? catalog = null)
    {
        Kind = kind;
        Rows = rows;
        RequiredPlateAppearances = requiredPlateAppearances;
        RequiredOuts = requiredOuts;
        _catalog = catalog ?? MetricCatalog.Default;
    }

    public RosterTableKind Kind { get; }
    public IReadOnlyList<RosterTableRow> Rows { get; }
    public int RequiredPlateAppearances { get; }
    public int RequiredOuts { get; }

    /// <summary>打撃・投手の2つの表を一度に作る（部員1人につき材料を1回だけ集める）。規定は記録室と同じ式（選手の最大出場試合数が基準）。</summary>
    public static (RosterTable Batting, RosterTable Pitching) BuildBoth(
        MetricCalculator calc, AnalyticsScope scope, IReadOnlyList<RosterMember> members, RecordsCoefficients? records = null)
    {
        var ids = RosterTableColumns.Batting.Concat(RosterTableColumns.Pitching).Distinct().ToList();
        var evaluated = members.Select(m => (Member: m, Values: (IReadOnlyDictionary<string, MetricValue>)
            calc.EvaluateMany(ids, new AnalyticsQuery(m.Player) { Scope = scope }))).ToList();
        var teamGames = evaluated.Select(e => (int)Math.Max(ValueOf(e.Values, "A1"), ValueOf(e.Values, "D1"))).DefaultIfEmpty(0).Max();
        var (pa, outs) = RecordRoom.QualificationForGames(teamGames, records);
        var batting = evaluated.Select(e => new RosterTableRow(e.Member.Key, e.Member.Number, e.Values)).ToList();
        var pitching = evaluated.Where(e => e.Member.HasPitching).Select(e => new RosterTableRow(e.Member.Key, e.Member.Number, e.Values)).ToList();
        return (new RosterTable(RosterTableKind.Batting, batting, pa, outs, calc.Catalog),
            new RosterTable(RosterTableKind.Pitching, pitching, pa, outs, calc.Catalog));
    }

    private static double ValueOf(IReadOnlyDictionary<string, MetricValue> values, string id)
        => values.TryGetValue(id, out var v) && v.Value is { } x ? x : 0;

    /// <summary>規定に届いているか（記録室と同じ。打撃＝規定打席以上で打数あり／投手＝規定投球回以上）。</summary>
    public bool IsQualified(RosterTableRow row)
        => Kind == RosterTableKind.Batting
            ? ValueOf(row.Values, "A2") >= RequiredPlateAppearances && ValueOf(row.Values, "A3") > 0
            : ValueOf(row.Values, "D3") >= RequiredOuts;

    /// <summary>
    /// 見出しを押したときの並び。別の列なら最初の向き（率の列は指標の向きで良い方が上・優劣の無い列と数える列は大きい順）、
    /// 同じ列なら逆向き。
    /// </summary>
    public RosterSort Press(RosterSort? current, string columnId)
    {
        if (current is { } c && c.ColumnId == columnId) return c with { Descending = !c.Descending };
        var def = _catalog[columnId];
        var lowerFirst = RosterTableColumns.IsRated(def) && def.Baseline == MetricBaseline.LowerIsBetter;
        return new RosterSort(columnId, !lowerFirst);
    }

    /// <summary>
    /// 並べた行。「-」（値なし）は向きによらず最下段。率の列では規定に届かない選手をその上の値のある行の下へまとめる
    /// （サンプル不足の値は値どおりに並べる）。同値は背番号の小さい順（背番号なしは後ろ）。
    /// </summary>
    public IReadOnlyList<RosterTableLine> Order(RosterSort sort)
    {
        var rated = RosterTableColumns.IsRated(_catalog[sort.ColumnId]);
        var keyed = Rows.Select(r =>
        {
            var v = r.Values.TryGetValue(sort.ColumnId, out var mv) ? mv : null;
            var dash = v is null || v.State == MetricState.None || v.Value is null;
            return (Row: r, Dash: dash, Value: dash ? 0.0 : v!.Value!.Value, Dimmed: rated && !IsQualified(r));
        });
        IOrderedEnumerable<(RosterTableRow Row, bool Dash, double Value, bool Dimmed)> ordered = keyed.OrderBy(x => x.Dash).ThenBy(x => x.Dimmed);
        ordered = sort.Descending ? ordered.ThenByDescending(x => x.Value) : ordered.ThenBy(x => x.Value);
        return ordered.ThenBy(x => x.Row.Number ?? int.MaxValue).ThenBy(x => x.Row.Key)
            .Select(x => new RosterTableLine(x.Row, x.Dimmed)).ToList();
    }
}
