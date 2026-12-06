using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Analytics.Metrics;
using KokoSim.Engine.Stats;
using Xunit;
using static KokoSim.Engine.Tests.Analytics.MetricTestData;

namespace KokoSim.Engine.Tests.Analytics;

/// <summary>選手分析の［一覧］の列・並び・規定（issue #2107）。</summary>
public sealed class RosterTableTests
{
    private static MetricValue V(string id, double? v, MetricState s = MetricState.Normal) => new(id, v, null, null, v is null ? MetricState.None : s);

    private static RosterTableRow Row(int key, int? number, params (string Id, double? V)[] values)
        => new(key, number, values.ToDictionary(x => x.Id, x => V(x.Id, x.V)));

    private static RosterTable Batting(int requiredPa, params RosterTableRow[] rows)
        => new(RosterTableKind.Batting, rows, requiredPa, 3);

    private static List<int> Keys(IEnumerable<RosterTableLine> lines) => lines.Select(l => l.Row.Key).ToList();

    [Fact]
    public void Columns_AreExactlyTheApprovedOnes()
    {
        Assert.Equal(54, RosterTableColumns.Batting.Count);
        Assert.Equal(50, RosterTableColumns.Pitching.Count);
        foreach (var (ids, subject) in new[] { (RosterTableColumns.Batting, MetricSubject.Batter), (RosterTableColumns.Pitching, MetricSubject.Pitcher) })
        {
            Assert.Equal(ids.Count, ids.Distinct().Count());
            foreach (var id in ids) Assert.Equal(subject, MetricCatalog.Default[id].Subject);
        }
        // 出さないと決めたもの: 四死球の合算・IFFB%・対戦相手強度（打撃）／四死球の合算・被IFFB%・対戦相手強度（投手）
        foreach (var id in new[] { "A10", "B9", "G13B", "D6", "PB9", "G13P" })
        {
            Assert.DoesNotContain(id, RosterTableColumns.Batting);
            Assert.DoesNotContain(id, RosterTableColumns.Pitching);
        }
    }

    [Fact]
    public void DefaultSort_IsPlateAppearancesAndInnings_MostFirst()
    {
        Assert.Equal(new RosterSort("A2", true), RosterTableColumns.DefaultSort(RosterTableKind.Batting));
        Assert.Equal(new RosterSort("D3", true), RosterTableColumns.DefaultSort(RosterTableKind.Pitching));
    }

    [Fact]
    public void Press_FirstClickIsTheGoodSide_ForRatesAndMostFirstForCounts_ThenFlips()
    {
        var t = Batting(1);
        Assert.Equal(new RosterSort("A12", true), t.Press(null, "A12"));      // 打率＝高いほど良い
        Assert.Equal(new RosterSort("A17", false), t.Press(null, "A17"));     // K%＝低いほど良い
        Assert.Equal(new RosterSort("A16", true), t.Press(null, "A16"));      // BB%＝優劣なし→大きい順
        Assert.Equal(new RosterSort("A11", true), t.Press(null, "A11"));      // 三振（数）＝向きによらず多い順から
        Assert.Equal(new RosterSort("A24CS", true), t.Press(null, "A24CS"));
        var pit = new RosterTable(RosterTableKind.Pitching, new List<RosterTableRow>(), 1, 3);
        Assert.Equal(new RosterSort("D2", false), pit.Press(null, "D2"));     // 防御率＝低いほど良い
        Assert.Equal(new RosterSort("D4", true), pit.Press(null, "D4"));      // 被安打（数）

        var first = t.Press(null, "A17");
        Assert.Equal(new RosterSort("A17", true), t.Press(first, "A17"));
        Assert.Equal(new RosterSort("A17", false), t.Press(t.Press(first, "A17"), "A17"));
        Assert.Equal(new RosterSort("A12", true), t.Press(first, "A12"));      // 別の列へ移ったら最初の向きに戻る
    }

    [Fact]
    public void Count_Column_SortsEveryoneNormally_AndNeverDims()
    {
        var t = Batting(10, Row(1, 1, ("A2", 5), ("A3", 5), ("A4", 1)), Row(2, 2, ("A2", 40), ("A3", 35), ("A4", 20)), Row(3, 3, ("A2", 0), ("A3", 0), ("A4", 0)));
        var lines = t.Order(new RosterSort("A4", true));
        Assert.Equal(new[] { 2, 1, 3 }, Keys(lines));
        Assert.All(lines, l => Assert.False(l.Dimmed));
        Assert.Equal(new[] { 3, 1, 2 }, Keys(t.Order(new RosterSort("A4", false))));
    }

    [Fact]
    public void RateColumn_PutsUnqualifiedBelow_AndDimsThem()
    {
        var t = Batting(10,
            Row(1, 1, ("A2", 5), ("A3", 5), ("A12", 0.600)),      // 規定未満だが打率は最高
            Row(2, 2, ("A2", 40), ("A3", 35), ("A12", 0.300)),
            Row(3, 3, ("A2", 30), ("A3", 28), ("A12", 0.350)));
        var lines = t.Order(new RosterSort("A12", true));
        Assert.Equal(new[] { 3, 2, 1 }, Keys(lines));
        Assert.Equal(new[] { false, false, true }, lines.Select(l => l.Dimmed).ToArray());
        // 逆向きでも規定未満は下
        Assert.Equal(new[] { 2, 3, 1 }, Keys(t.Order(new RosterSort("A12", false))));
    }

    [Fact]
    public void Dash_IsAlwaysLast_InBothDirections_EvenBelowUnqualified()
    {
        var t = Batting(10,
            Row(1, 1, ("A2", 40), ("A3", 35), ("A12", null)),     // 規定以上だが値が「-」
            Row(2, 2, ("A2", 5), ("A3", 5), ("A12", 0.200)),      // 規定未満
            Row(3, 3, ("A2", 30), ("A3", 28), ("A12", 0.250)));
        Assert.Equal(new[] { 3, 2, 1 }, Keys(t.Order(new RosterSort("A12", true))));
        Assert.Equal(new[] { 3, 2, 1 }, Keys(t.Order(new RosterSort("A12", false))));
    }

    [Fact]
    public void InsufficientValue_IsSortedByValue_NotMovedDown()
    {
        var rows = new[]
        {
            new RosterTableRow(1, 1, new Dictionary<string, MetricValue> { ["A2"] = V("A2", 30), ["A3"] = V("A3", 28), ["A12"] = V("A12", 0.5, MetricState.Insufficient) }),
            Row(2, 2, ("A2", 30), ("A3", 28), ("A12", 0.3)),
        };
        Assert.Equal(new[] { 1, 2 }, Keys(Batting(10, rows).Order(new RosterSort("A12", true))));
    }

    [Fact]
    public void Ties_BreakByUniformNumber_NumberlessLast_InBothDirections()
    {
        var t = Batting(1, Row(1, null, ("A2", 10), ("A3", 10), ("A4", 3)), Row(2, 9, ("A2", 10), ("A3", 10), ("A4", 3)), Row(3, 2, ("A2", 10), ("A3", 10), ("A4", 3)));
        Assert.Equal(new[] { 3, 2, 1 }, Keys(t.Order(new RosterSort("A4", true))));
        Assert.Equal(new[] { 3, 2, 1 }, Keys(t.Order(new RosterSort("A4", false))));
    }

    [Fact]
    public void Pitching_QualifiesByOuts()
    {
        var t = new RosterTable(RosterTableKind.Pitching, new[]
        {
            Row(1, 1, ("D3", 9), ("D2", 0.0)),      // 3回・防御率0.00だが規定（アウト18）に届かない
            Row(2, 10, ("D3", 30), ("D2", 3.5)),
        }, 5, 18);
        var lines = t.Order(new RosterSort("D2", false));
        Assert.Equal(new[] { 2, 1 }, Keys(lines));
        Assert.True(lines[1].Dimmed);
    }

    /// <summary>規定は記録室と同じ式（選手の最大出場試合数×2.0打席・×3.0アウト）。</summary>
    [Fact]
    public void BuildBoth_UsesTheRecordRoomQualification_AndOnlyPitchersInThePitchingTable()
    {
        var calc = new MetricCalculator(Store(Sample()));
        var members = new[] { new RosterMember(0, Batter, 5, false), new RosterMember(1, Pitcher, null, true) };
        var (bat, pit) = RosterTable.BuildBoth(calc, AnalyticsScope.Career, members);

        Assert.Equal(2, bat.Rows.Count);                       // 打撃は部員全員
        Assert.Equal(new[] { 1 }, pit.Rows.Select(r => r.Key)); // 投手は投球の記録がある部員だけ
        Assert.Equal(54, RosterTableColumns.Batting.Count(id => bat.Rows[0].Values.ContainsKey(id)));
        Assert.Equal(12, bat.Rows[0].Values["A2"].Value);
        Assert.Equal((2, 3), (bat.RequiredPlateAppearances, bat.RequiredOuts));   // 1試合 → ceil(1×2.0)・ceil(1×3.0)
        Assert.True(bat.IsQualified(bat.Rows[0]));              // 12打席・打数7
        Assert.False(bat.IsQualified(bat.Rows[1]));             // 出場なし
        Assert.True(pit.IsQualified(pit.Rows[0]));              // 6アウト
        var lines = bat.Order(new RosterSort("A12", true));
        Assert.Equal(new[] { 0, 1 }, Keys(lines));
        Assert.Equal(MetricState.None, lines[1].Row.Values["A12"].State);
    }

    [Fact]
    public void BuildBoth_SamePlayerSetEverywhere_ValuesMatchSingleEvaluation()
    {
        var calc = new MetricCalculator(Store(Sample()));
        var (bat, _) = RosterTable.BuildBoth(calc, AnalyticsScope.Career, new[] { new RosterMember(0, Batter, 5, false) });
        foreach (var id in RosterTableColumns.Batting)
            Assert.Equal(calc.Evaluate(id, new AnalyticsQuery(Batter)).Value, bat.Rows[0].Values[id].Value);
    }
}
