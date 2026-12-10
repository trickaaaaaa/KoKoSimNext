using KokoSim.Balance;
using KokoSim.Engine.Match.Tactics;
using Xunit;

namespace KokoSim.Engine.Tests.Balance;

/// <summary>
/// 試合の経路のセンター方向のゴロの測定（issue #2249・<c>grounder-gap-games</c>）の機構の確認（軽量・非Heavy）。
/// 配置の区分が <see cref="RunnerAlignment"/> の条件と一致すること、同シード同結果、件数の整合を固定する。
/// </summary>
public sealed class GrounderGapGamesTests
{
    private static readonly TacticsCoefficients C = new();

    [Theory]
    // 一塁・2死未満 → 併殺態勢
    [InlineData(true, false, false, 0, GrounderGapGames.Alignment.DoublePlay)]
    [InlineData(true, false, true, 1, GrounderGapGames.Alignment.DoublePlay)]
    // 一二塁・2死未満 → 併殺態勢＋二塁けん制
    [InlineData(true, true, false, 1, GrounderGapGames.Alignment.DoublePlayAndPickoff)]
    // 二塁（2死・または一塁空き）→ 二塁けん制のみ
    [InlineData(false, true, false, 0, GrounderGapGames.Alignment.PickoffOnly)]
    [InlineData(true, true, false, 2, GrounderGapGames.Alignment.PickoffOnly)]
    // 一塁の2死 → 一塁手のベース付きのみ
    [InlineData(true, false, false, 2, GrounderGapGames.Alignment.FirstBaseHoldOnly)]
    // 走者なし・三塁だけ → 寄せ無し
    [InlineData(false, false, false, 0, GrounderGapGames.Alignment.Standard)]
    [InlineData(false, false, true, 1, GrounderGapGames.Alignment.Standard)]
    public void Classify_FollowsRunnerAlignmentConditions(
        bool first, bool second, bool third, int outs, GrounderGapGames.Alignment expected)
    {
        // 采配なし（内野前進は出ない）・序盤
        Assert.Equal(expected, GrounderGapGames.Classify(first, second, third, outs, inning: 1,
            offenseRunsBefore: 0, defenseRunsBefore: 0, GrounderGapGames.BrainKind.None, C));
    }

    [Fact]
    public void Classify_InfieldIn_OnlyWithBrain_LateCloseThirdUnderTwoOuts()
    {
        Assert.Equal(GrounderGapGames.Alignment.InfieldIn, GrounderGapGames.Classify(
            false, false, true, 1, C.InfieldInFromInning, 0, 1, GrounderGapGames.BrainKind.Standard, C));
        // 采配なしでは前進しない
        Assert.Equal(GrounderGapGames.Alignment.Standard, GrounderGapGames.Classify(
            false, false, true, 1, C.InfieldInFromInning, 0, 1, GrounderGapGames.BrainKind.None, C));
        // 守備側が2点リード → 前進しない（一塁が空き＝寄せ無し）
        Assert.Equal(GrounderGapGames.Alignment.Standard, GrounderGapGames.Classify(
            false, false, true, 1, C.InfieldInFromInning, 0, C.InfieldInMaxLead + 1, GrounderGapGames.BrainKind.Standard, C));
    }

    [Fact]
    public void Run_IsDeterministic_AndCountsAreConsistent()
    {
        var a = GrounderGapGames.Run(40, 7UL, GrounderGapGames.BrainKind.None, noRunnerAlignment: false);
        var b = GrounderGapGames.Run(40, 7UL, GrounderGapGames.BrainKind.None, noRunnerAlignment: false);
        Assert.Equal(GrounderGapGames.ToMarkdown(a, GrounderGapGames.BrainKind.None, false, 7UL),
            GrounderGapGames.ToMarkdown(b, GrounderGapGames.BrainKind.None, false, 7UL));

        Assert.Equal(40, a.Games);
        Assert.True(a.AllGrounders > 0);
        // 幅は入れ子（±5° ⊂ ±10° ⊂ ±15°）、抜けた安打 ≤ 抜けた ≤ ゴロ
        Assert.True(a.ByWindow[0].Grounders <= a.ByWindow[1].Grounders);
        Assert.True(a.ByWindow[1].Grounders <= a.ByWindow[2].Grounders);
        Assert.True(a.ByWindow[2].Grounders <= a.AllGrounders);
        foreach (var cell in a.ByWindow)
        {
            Assert.True(cell.ThroughHits <= cell.Through);
            Assert.True(cell.Through <= cell.Grounders);
        }
        // 配置別・走者別の和は全体と一致する
        for (var w = 0; w < 3; w++)
        {
            long byAlign = 0, byBases = 0;
            for (var k = 0; k < GrounderGapGames.AlignmentCount; k++) byAlign += a.ByAlignment[w * GrounderGapGames.AlignmentCount + k].Grounders;
            for (var k = 0; k < 16; k++) byBases += a.ByBases[w * 16 + k].Grounders;
            Assert.Equal(a.ByWindow[w].Grounders, byAlign);
            Assert.Equal(a.ByWindow[w].Grounders, byBases);
        }
    }

    [Fact]
    public void ShiftOverride_Zero_MatchesNoRunnerAlignment()
    {
        // 寄せ量を0に上書きした実行は、反実仮想（--no-runner-alignment）と同じ試合になる。
        var zero = GrounderGapGames.Run(30, 11UL, GrounderGapGames.BrainKind.None, noRunnerAlignment: false,
            shift: new GrounderGapGames.ShiftOverride(0.0, 0.0, 0.0));
        var off = GrounderGapGames.Run(30, 11UL, GrounderGapGames.BrainKind.None, noRunnerAlignment: true);
        Assert.Equal(GrounderGapGames.SummaryRow(off, "x"), GrounderGapGames.SummaryRow(zero, "x"));
        // 上書き無しは寄せ0と違う試合になる（上書きが効いている）
        var current = GrounderGapGames.Run(30, 11UL, GrounderGapGames.BrainKind.None, noRunnerAlignment: false);
        Assert.NotEqual(GrounderGapGames.SummaryRow(off, "x"), GrounderGapGames.SummaryRow(current, "x"));
    }
}
