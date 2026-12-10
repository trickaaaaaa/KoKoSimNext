using System;
using System.Linq;
using KokoSim.Engine.Analytics;
using KokoSim.Engine.Analytics.Metrics;
using KokoSim.Engine.Analytics.Splits;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Players;
using Xunit;
using static KokoSim.Engine.Tests.Analytics.MetricTestData;
using R = KokoSim.Engine.Match.AtBat.PlateAppearanceResult;

namespace KokoSim.Engine.Tests.Analytics;

/// <summary>
/// 球で切る切り口（G14〜G20）と「指標×切り口」のキー（2026-12-05 オーナー承認・親 issue #2043・設計書24 §8）。
/// 見本（<see cref="MetricTestData.Sample"/>）は、打球になった球がストレート（140km/h）、それ以外がスライダー（120km/h）。
/// 球は全部 y=0.8（真ん中の高さ）で、x=0（真ん中）か x=0.5（右打者の外角・ゾーン外）。
/// </summary>
public sealed class PitchSplitTests
{
    private static readonly MetricCalculator Sampled = new(Store(Sample()));
    private static readonly StrikeZone Zone = new();

    private static MetricValue Bat(string id, params AnalyticsSplit[] splits)
        => Sampled.Evaluate(id, new AnalyticsQuery(Batter) { Splits = splits });
    private static MetricValue Pit(string id, params AnalyticsSplit[] splits)
        => Sampled.Evaluate(id, new AnalyticsQuery(Pitcher) { Splits = splits });

    // ===== 線 =====

    [Theory]
    [InlineData(119.9, VelocityBand.Slow)]
    [InlineData(120.0, VelocityBand.Middle)]
    [InlineData(129.9, VelocityBand.Middle)]
    [InlineData(130.0, VelocityBand.Fast)]
    public void VelocityBand_Edges(double kmh, VelocityBand expected)
        => Assert.Equal(expected, AnalyticsSplits.VelocityBandOf(kmh, new AnalyticsCoefficients()));

    /// <summary>ゾーン 0.50〜1.05m を3等分（1段 0.1833m）。外れた球は近い段。</summary>
    [Theory]
    [InlineData(1.40, ZoneHeight.High)]
    [InlineData(0.90, ZoneHeight.High)]
    [InlineData(0.80, ZoneHeight.Middle)]
    [InlineData(0.70, ZoneHeight.Middle)]
    [InlineData(0.60, ZoneHeight.Low)]
    [InlineData(0.10, ZoneHeight.Low)]
    public void Height_ThirdsOfTheZone(double y, ZoneHeight expected)
        => Assert.Equal(expected, AnalyticsSplits.HeightOf(Zone, 0, y));

    /// <summary>右打席は三塁側（−X）に立つ＝−X が内角。左打席は逆。真ん中の列は打席によらない。</summary>
    [Theory]
    [InlineData(-0.20, Handedness.Right, ZoneSide.Inside)]
    [InlineData(-0.20, Handedness.Left, ZoneSide.Outside)]
    [InlineData(0.50, Handedness.Right, ZoneSide.Outside)]
    [InlineData(0.50, Handedness.Left, ZoneSide.Inside)]
    [InlineData(0.00, Handedness.Right, ZoneSide.Middle)]
    [InlineData(0.00, Handedness.Left, ZoneSide.Middle)]
    public void Side_InsideIsTheBattersSide(double x, Handedness bats, ZoneSide expected)
        => Assert.Equal(expected, AnalyticsSplits.SideOf(Zone, x, 0.8, bats));

    // ===== 数え方 =====

    /// <summary>
    /// 打席は決着した球で数える。ストレートで終わった打席8（打球6＋バント＋ファウルフライ）と、スライダーで終わった打席3（四球・死球・三振）。
    /// 申告敬遠（球の無い打席）はどちらにも入らない。
    /// </summary>
    [Fact]
    public void PlateAppearances_AreCountedByTheDecisivePitch_AndIntentionalWalksFallOutside()
    {
        Assert.Equal(8.0, Bat("A2", AnalyticsSplits.Fastball).Value);
        Assert.Equal(3.0, Bat("A2", AnalyticsSplits.Breaking).Value);
        Assert.Equal(12.0, Bat("A2").Value);
        Assert.Equal(1.0, Bat("A11", AnalyticsSplits.Breaking).Value);   // 三振はスライダーで終わった
    }

    /// <summary>1球の指標は球で数える。ストレート7球（バントを除く）は全部振られ、スライダー11球のゾーン内は3球。</summary>
    [Fact]
    public void Pitches_AreCountedOneByOne()
    {
        Assert.Equal((1.0, 7.0), (Bat("C1", AnalyticsSplits.Fastball).Value!.Value, Bat("C1", AnalyticsSplits.Fastball).Denominator!.Value));
        Assert.Equal(3 / 11.0, Pit("PC9", AnalyticsSplits.Breaking).Value!.Value, 12);
        // 球速帯: ストレート 140＝速い・スライダー 120＝中・遅い帯は無し。
        Assert.Equal(Bat("C1", AnalyticsSplits.Fastball).Value, Bat("C1", AnalyticsSplits.OfVelocity(VelocityBand.Fast)).Value);
        Assert.Equal(Pit("PC9", AnalyticsSplits.Breaking).Value, Pit("PC9", AnalyticsSplits.OfVelocity(VelocityBand.Middle)).Value);
        Assert.Equal(MetricState.None, Bat("C1", AnalyticsSplits.OfVelocity(VelocityBand.Slow)).State);
        // 球種1つ: 投手側の「球種別」（AnalyticsQuery.PitchType）と同じ数え方。
        var bySplit = Pit("PC9", AnalyticsSplits.OfPitchType(PitchType.Slider));
        Assert.Equal(bySplit.Value, Pit("PC9", AnalyticsSplits.Breaking).Value);
        var byQuery = Sampled.Evaluate("PC9", new AnalyticsQuery(Pitcher) { PitchType = PitchType.Slider });
        Assert.Equal((byQuery.Value, byQuery.Denominator), (bySplit.Value, bySplit.Denominator));
    }

    /// <summary>高さ・内外。全部が真ん中の高さ＝高めは「なし」。外れ球（x=0.5）は右打者の外角＝ボール球のスイング率と同じ。</summary>
    [Fact]
    public void Height_And_Side_SplitThePitches()
    {
        Assert.Equal(Bat("C1").Value, Bat("C1", AnalyticsSplits.OfHeight(ZoneHeight.Middle)).Value);
        Assert.Equal(MetricState.None, Bat("C1", AnalyticsSplits.OfHeight(ZoneHeight.High)).State);
        var outside = Bat("C1", AnalyticsSplits.OfSide(ZoneSide.Outside));
        Assert.Equal((Bat("C3").Value, Bat("C3").Denominator), (outside.Value, outside.Denominator));
        Assert.Equal(MetricState.None, Bat("C1", AnalyticsSplits.OfSide(ZoneSide.Inside)).State);
    }

    /// <summary>打球の指標は決着した球の切り口で数える（打球は全部ストレート＝変化球の打球は無し）。投手側の被打球も同じ。</summary>
    [Fact]
    public void BattedBalls_FollowTheDecisivePitch()
    {
        Assert.Equal(Bat("B13").Value, Bat("B13", AnalyticsSplits.Fastball).Value);
        Assert.Equal(MetricState.None, Bat("B13", AnalyticsSplits.Breaking).State);
        Assert.Equal(Pit("PB13").Value, Pit("PB13", AnalyticsSplits.Fastball).Value);
        Assert.Equal(815 / 6.0, Pit("PB13").Value!.Value, 9);
    }

    // ===== キー =====

    [Fact]
    public void Find_GivesBackEverySplitByItsId_AndRefusesUnknownOnes()
    {
        var splits = AnalyticsSplits.All
            .Concat(new[] { AnalyticsSplits.VsRightBatter, AnalyticsSplits.VsLeftBatter, AnalyticsSplits.Fastball, AnalyticsSplits.Breaking })
            .Concat(Enum.GetValues<PitchType>().Select(AnalyticsSplits.OfPitchType))
            .Concat(Enum.GetValues<VelocityBand>().Select(AnalyticsSplits.OfVelocity))
            .Concat(Enum.GetValues<ZoneHeight>().Select(AnalyticsSplits.OfHeight))
            .Concat(Enum.GetValues<ZoneSide>().Select(AnalyticsSplits.OfSide))
            .Concat(new[] { PitchGroup.Vertical, PitchGroup.Horizontal }.Select(AnalyticsSplits.OfPitchGroup))
            .ToList();
        Assert.Equal(splits.Count, splits.Select(s => s.Id).Distinct().Count());
        foreach (var s in splits) Assert.Equal((s.Id, s.Name), (AnalyticsSplits.Find(s.Id)!.Id, AnalyticsSplits.Find(s.Id)!.Name));
        foreach (var bad in new[] { "G5", "G12", "G14.3", "G14.slider", "G17", "G18.Top", "G20", "G20.None", "G20.Up", "X1" }) Assert.Null(AnalyticsSplits.Find(bad));
    }

    /// <summary>G20（#2051）: 縦＝カーブ・フォーク・チェンジアップ・シンカー／横＝ツーシーム・カット・スライダー・シュート。ストレートはどちらにも入らない。</summary>
    [Fact]
    public void PitchGroup_SplitsTheEightBreakingBallsIntoFourAndFour()
    {
        Assert.Equal(PitchGroup.None, PitchSlot.GroupOf(PitchType.Fastball));
        var vertical = new[] { PitchType.Curve, PitchType.Fork, PitchType.Changeup, PitchType.Sinker };
        var horizontal = new[] { PitchType.TwoSeam, PitchType.Cutter, PitchType.Slider, PitchType.Shuuto };
        foreach (var t in vertical) Assert.Equal(PitchGroup.Vertical, PitchSlot.GroupOf(t));
        foreach (var t in horizontal) Assert.Equal(PitchGroup.Horizontal, PitchSlot.GroupOf(t));
        foreach (var t in Enum.GetValues<PitchType>()) Assert.Equal(PitchSlot.IsBreaking(t), PitchSlot.GroupOf(t) != PitchGroup.None);
        Assert.Equal(("G20.Vertical", "対縦の変化球"), (AnalyticsSplits.OfPitchGroup(PitchGroup.Vertical).Id, AnalyticsSplits.OfPitchGroup(PitchGroup.Vertical).Name));
        Assert.Equal("Swing%（対横の変化球）", MetricKeys.NameOf(MetricCatalog.Default, "C1@G20.Horizontal"));
    }

    [Fact]
    public void Keys_ParseAndName()
    {
        Assert.Equal(("PC7", "G16"), (MetricKeys.Parse("PC7@G16").MetricId, MetricKeys.Parse("PC7@G16").Split!.Id));
        Assert.Equal(("PC7", (AnalyticsSplit?)null), MetricKeys.Parse("PC7"));
        Assert.Equal("SwStr%（対変化球）", MetricKeys.NameOf(MetricCatalog.Default, "PC7@G16"));
        Assert.Equal("被Exit Velocity（高め）", MetricKeys.NameOf(MetricCatalog.Default, "PB13@G18.High"));
        Assert.Equal("Swing%（対スライダー）", MetricKeys.NameOf(MetricCatalog.Default, "C1@G14.Slider"));
        Assert.Throws<ArgumentException>(() => MetricKeys.Parse("PC7@G99"));
        Assert.Equal("PB13", MetricKeys.MetricIdOf("PB13@G18.High"));
    }

    /// <summary>キーでまとめて出す値は、切り口を問い合わせに足して1本ずつ出した値と同じ。値の Id はキーのまま。</summary>
    [Fact]
    public void EvaluateKeys_MatchesOneByOne()
    {
        var keys = new[] { "C1", "C1@G15", "PC9@G16", "PB13@G15", "B13@G16", "C3@G19.Outside" };
        var q = new AnalyticsQuery(Batter);
        var many = Sampled.EvaluateKeys(keys.Where(k => !k.StartsWith("P")), q)
            .Concat(Sampled.EvaluateKeys(keys.Where(k => k.StartsWith("P")), new AnalyticsQuery(Pitcher)))
            .ToDictionary(kv => kv.Key, kv => kv.Value);
        foreach (var key in keys)
        {
            var (id, split) = MetricKeys.Parse(key);
            var one = Sampled.Evaluate(id, new AnalyticsQuery(key.StartsWith("P") ? Pitcher : Batter) { Splits = split is null ? Array.Empty<AnalyticsSplit>() : new[] { split } });
            Assert.Equal((key, one.Value, one.Denominator, one.State), (many[key].MetricId, many[key].Value, many[key].Denominator, many[key].State));
        }
    }

    /// <summary>問い合わせにすでにある切り口とは重ねて数える（例: 終盤×変化球）。</summary>
    [Fact]
    public void EvaluateKeys_StacksOnTheQuerysSplits()
    {
        var g = Game(Header(),
            Pa(R.Strikeout, P(PitchKind.SwingingStrike, true)) with { Inning = 8 },
            Pa(R.Strikeout, P(PitchKind.SwingingStrike, true)),
            Pa(R.InPlayOut, P(PitchKind.InPlay, true)) with { Inning = 8, BattedBall = Ball(120, 5, 0, BattedBallClass.Grounder, FieldPosition.Shortstop) });
        var calc = new MetricCalculator(Store(g));
        var v = calc.EvaluateKeys(new[] { "A2@G16" }, new AnalyticsQuery(Batter) { Splits = new[] { AnalyticsSplits.Late } })["A2@G16"];
        Assert.Equal(1.0, v.Value);
    }
}
