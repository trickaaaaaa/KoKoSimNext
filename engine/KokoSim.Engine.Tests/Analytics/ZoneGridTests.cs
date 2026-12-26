using System.Linq;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Analytics.Metrics;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Players;
using Xunit;
using static KokoSim.Engine.Tests.Analytics.MetricTestData;
using R = KokoSim.Engine.Match.AtBat.PlateAppearanceResult;

namespace KokoSim.Engine.Tests.Analytics;

/// <summary>ゾーン別打率（3×3）と投球位置（5×5）の集計（設計書24・issue #1968）。</summary>
public sealed class ZoneGridTests
{
    private static readonly StrikeZone Zone = new();   // 幅 ±0.216m・高さ 0.50〜1.05m＝マスは幅 0.144m・高さ 約0.1833m

    // ===== マス割り =====

    [Theory]
    [InlineData(0.0, 0.775, 4)]          // ど真ん中
    [InlineData(-0.20, 1.00, 0)]         // 左上（捕手から見て左＝三塁側＝−X）
    [InlineData(0.20, 1.00, 2)]          // 右上
    [InlineData(-0.20, 0.55, 6)]         // 左下
    [InlineData(0.20, 0.55, 8)]          // 右下
    [InlineData(-0.071, 0.775, 4)]       // 列の境目 −0.072 のすぐ右＝真ん中の列
    [InlineData(-0.073, 0.775, 3)]       // 列の境目のすぐ左＝左の列
    [InlineData(0.216, 1.05, 2)]         // 右上の角ちょうど＝ゾーン内の右上
    [InlineData(-0.216, 0.50, 6)]        // 左下の角ちょうど＝ゾーン内の左下
    public void Cell3_SplitsTheZoneIntoNine(double x, double y, int cell)
        => Assert.Equal(cell, ZoneGrid.Cell3(Zone, x, y));

    [Theory]
    [InlineData(0.0, 1.60, 1)]           // 高めに外れた球＝上の段の真ん中
    [InlineData(0.0, 0.10, 7)]           // 低めに外れた球＝下の段の真ん中
    [InlineData(-0.60, 0.775, 3)]        // 三塁側に外れた球＝真ん中の段の左
    [InlineData(0.60, 0.775, 5)]         // 一塁側に外れた球＝真ん中の段の右
    [InlineData(0.50, 0.20, 8)]          // 右下に外れた球＝右下の角
    public void Cell3_RoundsBallsOutsideTheZoneToTheNearestCell(double x, double y, int cell)
        => Assert.Equal(cell, ZoneGrid.Cell3(Zone, x, y));

    [Theory]
    [InlineData(0.0, 0.775, 12)]         // ど真ん中＝25マスの真ん中
    [InlineData(-0.20, 1.00, 6)]         // ゾーンの左上＝内側3×3 の左上（行1・列1）
    [InlineData(0.20, 0.55, 18)]         // ゾーンの右下（行3・列3）
    [InlineData(0.0, 1.10, 2)]           // ゾーンのすぐ上＝外側1周の上の段
    [InlineData(-0.30, 0.775, 10)]       // ゾーンのすぐ左＝外側1周の左の列
    [InlineData(0.30, 0.60, 19)]         // ゾーンの下の段の高さで右に外れた球＝行3・列4
    [InlineData(0.30, 0.40, 24)]         // ゾーンの右下の外＝外側1周の右下の角
    public void Cell5_PutsTheZoneInTheMiddleThreeByThree(double x, double y, int cell)
        => Assert.Equal(cell, ZoneGrid.Cell5(Zone, x, y));

    [Theory]
    [InlineData(0.216, 0.775, 13)]       // 右端の線上＝内側の右の列（#3002-2）
    [InlineData(-0.216, 0.775, 11)]      // 左端の線上
    [InlineData(0.0, 0.50, 17)]          // 下端の線上＝内側の下の段
    [InlineData(0.0, 1.05, 7)]           // 上端の線上
    [InlineData(0.216, 0.50, 18)]        // 右下の隅ちょうど
    [InlineData(-0.216, 1.05, 6)]        // 左上の隅ちょうど
    [InlineData(0.217, 0.775, 14)]       // 1mm 外側は外側1周のまま
    [InlineData(0.0, 0.499, 22)]
    public void Cell5_PutsBallsOnTheZoneEdgeInTheInnerThreeByThree(double x, double y, int cell)
        => Assert.Equal(cell, ZoneGrid.Cell5(Zone, x, y));

    [Theory]
    [InlineData(0.0, 3.00, 2)]           // 大きく高く外れた球＝外側1周の上の段の真ん中
    [InlineData(-2.0, 0.775, 10)]        // 大きく三塁側に外れた球＝外側1周の左の列の真ん中
    [InlineData(2.0, -1.0, 24)]          // 大きく右下に外れた球＝右下の角
    [InlineData(-2.0, 3.0, 0)]           // 大きく左上に外れた球＝左上の角
    public void Cell5_RoundsWildBallsToTheOuterRing(double x, double y, int cell)
        => Assert.Equal(cell, ZoneGrid.Cell5(Zone, x, y));

    // ===== ゾーン別打率 =====

    private static PitchEvent At(PitchKind kind, double x, double y, PitchBattingOverride? sign = null, bool pitchout = false,
        Handedness side = Handedness.Right)
        => P(kind, true, sign, pitchout) with { LocationX = x, LocationY = y, BatterSide = side };

    [Fact]
    public void BattingAverage_CountsTheDecidingPitchOfEachAtBat()
    {
        var calc = Calc(
            // ど真ん中で決着した安打（前の球は左上でも、数えるのは最後の球）
            Pa(R.Single, At(PitchKind.Ball, -0.2, 1.0), At(PitchKind.InPlay, 0.0, 0.775)),
            // ど真ん中で決着した凡打
            Pa(R.InPlayOut, At(PitchKind.InPlay, 0.0, 0.775)),
            // 左上で空振り三振＝三振も打数に入る
            Pa(R.Strikeout, At(PitchKind.SwingingStrike, -0.2, 1.0)),
            // 高めのボール球を振って三振＝枠の外の球はいちばん近いマス（上の段の真ん中）
            Pa(R.Strikeout, At(PitchKind.SwingingStrike, 0.0, 1.6)),
            // 四球・死球・犠飛・犠打は打数でないので数えない
            Pa(R.Walk, At(PitchKind.Ball, 0.0, 0.775)),
            Pa(R.HitByPitch, At(PitchKind.HitByPitch, 0.0, 0.775)),
            Pa(R.InPlayOut, At(PitchKind.InPlay, 0.0, 0.775)) with { SacFly = true },
            Pa(R.InPlayOut, At(PitchKind.InPlay, 0.0, 0.775, PitchBattingOverride.Bunt)) with { SacBunt = true });

        var cells = calc.ZoneBattingAverage(new AnalyticsQuery(Batter));

        Assert.Equal(9, cells.Count);
        Assert.Equal(("ZA4", 0.5, 1.0, 2.0), (cells[4].MetricId, cells[4].Value!.Value, cells[4].Numerator!.Value, cells[4].Denominator!.Value));
        Assert.Equal((0.0, 1.0), (cells[0].Value!.Value, cells[0].Denominator!.Value));
        Assert.Equal((0.0, 1.0), (cells[1].Value!.Value, cells[1].Denominator!.Value));
        // 打数0のマスは「なし」
        Assert.All(new[] { 2, 3, 5, 6, 7, 8 }, i => Assert.Equal(MetricState.None, cells[i].State));
        Assert.All(new[] { 2, 3, 5, 6, 7, 8 }, i => Assert.Null(cells[i].Value));
    }

    [Fact]
    public void BattingAverage_IsInsufficientBelowTwentyAtBats()
    {
        var nineteen = Enumerable.Range(0, 19).Select(_ => Pa(R.Single, At(PitchKind.InPlay, 0.0, 0.775))).ToArray();
        var twenty = nineteen.Append(Pa(R.InPlayOut, At(PitchKind.InPlay, 0.0, 0.775))).ToArray();

        Assert.Equal(MetricState.Insufficient, Calc(nineteen).ZoneBattingAverage(new AnalyticsQuery(Batter))[4].State);
        var full = Calc(twenty).ZoneBattingAverage(new AnalyticsQuery(Batter))[4];
        Assert.Equal((MetricState.Normal, 19 / 20.0), (full.State, full.Value!.Value));
    }

    // ===== 投球位置 =====

    [Fact]
    public void PitchLocation_SplitsByTheBattersSideAndSkipsPitchoutsAndBunts()
    {
        var calc = Calc(
            Pa(R.Strikeout,
                At(PitchKind.CalledStrike, 0.0, 0.775),                                  // 右打者・ど真ん中
                At(PitchKind.Ball, 0.0, 3.0),                                            // 右打者・大きく高め＝外側の上の段の真ん中
                At(PitchKind.Ball, 0.5, 0.775, pitchout: true),                          // ピッチアウトは数えない
                At(PitchKind.Foul, 0.0, 0.775, PitchBattingOverride.Bunt),               // バントの構えは数えない
                At(PitchKind.SwingingStrike, 0.0, 0.775)),                               // 右打者・ど真ん中
            Pa(R.InPlayOut, At(PitchKind.InPlay, -0.3, 0.775, side: Handedness.Left)) with { BatterSide = Handedness.Left });

        var query = new AnalyticsQuery(Pitcher);
        var right = calc.PitchLocation(query, Handedness.Right);
        var left = calc.PitchLocation(query, Handedness.Left);

        Assert.Equal(25, right.Count);
        Assert.Equal(("ZPR12", 2 / 3.0, 3.0), (right[12].MetricId, right[12].Value!.Value, right[12].Denominator!.Value));
        Assert.Equal(1 / 3.0, right[2].Value!.Value, 9);
        Assert.Equal(0.0, right[0].Value!.Value);
        Assert.Equal(("ZPL10", 1.0, 1.0), (left[10].MetricId, left[10].Value!.Value, left[10].Denominator!.Value));
        // どちらも50球未満＝サンプル不足（全マス同じ状態）
        Assert.All(right, v => Assert.Equal(MetricState.Insufficient, v.State));
    }

    [Fact]
    public void PitchLocation_IsNoneWithoutPitchesAndNormalFromFiftyPitches()
    {
        var calc = Calc(Pa(R.Strikeout, Enumerable.Range(0, 50).Select(_ => At(PitchKind.Ball, 0.0, 0.775)).ToArray()));
        var query = new AnalyticsQuery(Pitcher);

        Assert.All(calc.PitchLocation(query, Handedness.Left), v => Assert.Equal(MetricState.None, v.State));
        var right = calc.PitchLocation(query, Handedness.Right);
        Assert.All(right, v => Assert.Equal(MetricState.Normal, v.State));
        Assert.Equal(1.0, right[12].Value!.Value);
    }

    private static MetricCalculator Calc(params PlateAppearanceEvent[] pas) => new(Store(Game(Header(), pas)));
}
