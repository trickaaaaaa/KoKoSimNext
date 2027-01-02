using KokoSim.Balance;
using KokoSim.Config;
using KokoSim.Engine.Analytics.Metrics;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Balance;

/// <summary>読み取りやすさの表（設計書25 段階6・<see cref="AbilityReadability"/>）の計算の部品。実測は <c>ability-readability</c>。</summary>
public class AbilityReadabilityTests
{
    private static AbilityMetricMatrix.Move MoveOf(double z, double? den) => new("A17", 0.2, 0.1, z, den);

    [Theory]
    [InlineData("A17", AbilityReadability.Kind.PlateAppearance)]
    [InlineData("B13", AbilityReadability.Kind.BattedBall)]
    [InlineData("B9", AbilityReadability.Kind.FlyBall)]
    [InlineData("C7", AbilityReadability.Kind.Pitch)]
    [InlineData("C4", AbilityReadability.Kind.Swing)]
    [InlineData("D9", AbilityReadability.Kind.BattersFaced)]
    [InlineData("D15", AbilityReadability.Kind.Outs)]
    [InlineData("F3", AbilityReadability.Kind.PitchTypePitch)]
    public void KindOf_FollowsTheMinimumOfTheMetric(string id, AbilityReadability.Kind expected)
        => Assert.Equal(expected, AbilityReadability.KindOf(MetricCatalog.Default[id]));

    [Fact]
    public void SamplesToRead_ShrinksWithTheSquareOfTheDifference()
    {
        // チーム全体（分母1000）で 20→80 が 4σ ＝ 差60 の2人を2σで見分けるのに 1000×(2/4)² = 250
        var m = MoveOf(4, 1000);
        Assert.Equal(250, AbilityReadability.SamplesToRead(m, 60, 60)!.Value, 6);
        // 差が1/6（Δ10）なら要る分母は36倍
        Assert.Equal(9000, AbilityReadability.SamplesToRead(m, 60, 10)!.Value, 6);
        // 差が倍（Δ20→Δ10の半分）なら4分の1
        Assert.Equal(AbilityReadability.SamplesToRead(m, 60, 10)!.Value / 4, AbilityReadability.SamplesToRead(m, 60, 20)!.Value, 6);
        // 向きに依らない
        Assert.Equal(250, AbilityReadability.SamplesToRead(MoveOf(-4, 1000), 60, 60)!.Value, 6);
    }

    [Fact]
    public void SamplesToRead_IsNull_WhenThereIsNothingToScale()
    {
        Assert.Null(AbilityReadability.SamplesToRead(MoveOf(0, 1000), 60, 10));      // 動いていない
        Assert.Null(AbilityReadability.SamplesToRead(MoveOf(4, null), 60, 10));      // 分母が無い
        Assert.Null(AbilityReadability.SamplesToRead(MoveOf(99, 1000), 60, 10));     // 揺れが0（z=99 の番兵）
        Assert.Null(AbilityReadability.SamplesToRead(MoveOf(4, 1000), 0, 10));       // 幅が無い
    }

    [Fact]
    public void SpanLv_ReadsLvAndConvertsVelocity_AndHasNoneForSkills()
    {
        var contact = AbilitySweep.Conditions.First(c => c.Id == "contact");
        Assert.Equal(60, AbilityReadability.SpanLv(contact));

        var velocity = AbilitySweep.Conditions.First(c => c.Id == "pitcher_velocity");
        var span = AbilityReadability.SpanLv(velocity)!.Value;
        // 110→150km/h は Lv 約3→93（Lv50 が 132km/h の区分線形・上位で傾きが急）＝約90Lv
        Assert.InRange(span, 85, 95);
        Assert.Equal(
            PitcherAttributes.PhysicalLevelFromVelocityKmhExact(150) - PitcherAttributes.PhysicalLevelFromVelocityKmhExact(110), span, 9);

        var skill = AbilitySweep.Conditions.First(c => c.Unit == AbilitySweep.SkillUnit);
        Assert.Null(AbilityReadability.SpanLv(skill));

        // σ単位（エクステンション・issue #1975）は 1σ＝Lv10: −2σ→+2σ は 40Lv
        var extension = AbilitySweep.Conditions.First(c => c.Id == "pitcher_extension");
        Assert.Equal(AbilityCatalog.SigmaUnit, extension.Unit);
        Assert.Equal(40, AbilityReadability.SpanLv(extension));
    }

    [Fact]
    public void PerSeason_DividesBatterAcrossTheLineup_AndGivesThePitcherTheAceShare()
    {
        var o = new AbilityReadability.Options(OfficialGames: 10, PracticeGames: 15, Lineup: 9, AceShare: 0.5);
        // チーム全体で 10 試合に 900 → 1試合90・打者は1/9＝10・25試合で 250
        Assert.Equal(250, AbilityReadability.PerSeason(MetricSubject.Batter, 900, 10, o), 9);
        // 投手は1試合90のうち半分＝45・25試合で 1125
        Assert.Equal(1125, AbilityReadability.PerSeason(MetricSubject.Pitcher, 900, 10, o), 9);
        Assert.Equal(0, AbilityReadability.PerSeason(MetricSubject.Batter, 900, 0, o));
        // 捕手の能力の守備側の指標（issue #2072）: 正捕手1人がチームの投球を全部受ける＝チームの分母がそのまま。打者の指標は打順の人数で割る。
        Assert.Equal(2250, AbilityReadability.PerSeason(MetricSubject.Fielder, 900, 10, o, catcher: true), 9);
        Assert.Equal(2250, AbilityReadability.PerSeason(MetricSubject.Pitcher, 900, 10, o, catcher: true), 9);
        Assert.Equal(250, AbilityReadability.PerSeason(MetricSubject.Batter, 900, 10, o, catcher: true), 9);
    }

    [Fact]
    public void ShapeOf_ALine_IsStraight()
    {
        var s = AbilityReadability.ShapeOf(new[] { 0.0, 1, 2, 3, 4 }, new[] { 0.1, 0.1, 0.1, 0.1, 0.1 });
        Assert.Equal(1.0, s.MidSlopeRatio!.Value, 9);
        Assert.Equal(1.0, s.SecondOverFirst!.Value, 9);
        Assert.Equal(0, s.Reversals);
        Assert.False(s.IsBent);
        Assert.Equal("", AbilityReadability.ShapeNote(s));
    }

    [Fact]
    public void ShapeOf_Plateau_IsBentAndSaysSo()
    {
        // 前半で上がりきる頭打ち
        var s = AbilityReadability.ShapeOf(new[] { 0.0, 6, 9, 9.5, 10 }, new[] { 0.1, 0.1, 0.1, 0.1, 0.1 });
        Assert.True(s.SecondOverFirst < 0.5);
        Assert.True(s.IsBent);
        Assert.Contains("頭打ち", AbilityReadability.ShapeNote(s));
    }

    [Fact]
    public void ShapeOf_FlatMiddle_ShowsASlowerMidSlope()
    {
        // 中央（35→65）がほとんど動かず、両端で動く＝中央の傾きは直線より鈍い（実際の選手は 50 付近＝要る分母は増える）
        var s = AbilityReadability.ShapeOf(new[] { 0.0, 3, 3.5, 4, 10 }, new[] { 0.1, 0.1, 0.1, 0.1, 0.1 });
        Assert.True(s.MidSlopeRatio < 0.7);
        Assert.Contains("中央の傾き", AbilityReadability.ShapeNote(s));
    }

    [Fact]
    public void ShapeOf_CountsOnlyReversalsBeyondTwoSigma()
    {
        var se = new[] { 0.1, 0.1, 0.1, 0.1, 0.1 };
        // 3→2.9 は雑音の範囲（2σ=0.28 に届かない）、5→3 は逆転
        Assert.Equal(0, AbilityReadability.ShapeOf(new[] { 0.0, 3, 2.9, 5, 6 }, se).Reversals);
        var rev = AbilityReadability.ShapeOf(new[] { 0.0, 5, 3, 5, 6 }, se);
        Assert.Equal(1, rev.Reversals);
        Assert.Contains("逆転1段", AbilityReadability.ShapeNote(rev));
    }

    [Fact]
    public void ShapeOf_NeedsThreeLevels()
    {
        var s = AbilityReadability.ShapeOf(new[] { 0.0, 4 }, new[] { 0.1, 0.1 });
        Assert.Null(s.MidSlopeRatio);
        Assert.Null(s.SecondOverFirst);
        Assert.False(s.IsBent);
    }

    [Theory]
    [InlineData("steal", "steal_fast", true)]
    [InlineData("pitcher_sense", "pitcher_sense_lopsided", true)]
    [InlineData("contact", "contact", true)]
    [InlineData("arm", "catcher_arm", false)]
    [InlineData("pitcher_stuff", "pitcher_stamina", false)]
    public void SameFamily_TreatsOtherWaysToApplyTheSameAbilityAsOne(string a, string b, bool expected)
    {
        Assert.Equal(expected, AbilityReadability.SameFamily(a, b));
        Assert.Equal(expected, AbilityReadability.SameFamily(b, a));
    }

    [Fact]
    public void RealEffect_ScalesAbilitiesByTheirSpan_AndKeepsPresenceAsIs()
    {
        Assert.Equal(1.0, AbilityReadability.RealEffect(6.0, 60, 10), 9);
        Assert.Equal(6.0, AbilityReadability.RealEffect(6.0, null, 10), 9);
    }

    [Fact]
    public void Mixing_RanksByRatio_AndLeavesOutTheSameAbilityAndNoise()
    {
        var others = new[]
        {
            ("discipline", "選球眼", 0.4, 6.0),
            ("power", "パワー", -1.5, 10.0),          // 逆向きでも大きさで並ぶ
            ("contact_fast", "ミート（場面）", 5.0, 20.0),   // 同じ能力の別の当て方＝除く
            ("speed", "走力", 9.0, 1.2),              // 揺れの3倍に届かない＝除く
            ("steal", "盗塁", 0.1, 4.0),
        };
        var mix = AbilityReadability.Mixing("contact", 1.0, others);
        Assert.Equal(new[] { "power", "discipline", "steal" }, mix.Select(m => m.ConditionId).ToArray());
        Assert.Equal(-1.5, mix[0].Ratio, 9);
        Assert.Equal(2, AbilityReadability.Mixing("contact", 1.0, others, take: 2).Count);
    }

    [Fact]
    public void Mixing_IsEmpty_WhenTheOwnAbilityDoesNotMoveTheMetric()
        => Assert.Empty(AbilityReadability.Mixing("contact", 0.0, new[] { ("power", "パワー", 1.0, 10.0) }));

    [Theory]
    [InlineData(null, "読めない")]
    [InlineData(0.5, "1年以内")]
    [InlineData(1.0, "1年以内")]
    [InlineData(2.5, "3年以内")]
    [InlineData(3.5, "3年超")]
    public void YearsLabel_BucketsByTenure(double? years, string expected)
        => Assert.Equal(expected, AbilityReadability.YearsLabel(years));

    [Fact]
    public void VisibilityOf_ReadsTheCatalog_AlsoForScenes()
    {
        Assert.Equal("見えない", AbilityReadability.VisibilityOf("discipline"));
        Assert.Equal("見える", AbilityReadability.VisibilityOf("contact"));
        Assert.Equal("見えない", AbilityReadability.VisibilityOf("pitcher_sense_lopsided"));
        Assert.Equal("見える", AbilityReadability.VisibilityOf("steal_fast"));   // 場面も能力の見え方に従う（盗塁は #3669 で見える側へ戻した）
        Assert.Equal("見えない", AbilityReadability.VisibilityOf("baserunning"));
    }

    /// <summary>少ない試合数でも、台帳の能力から表の行が出て、レポートが書ける（数字の吟味は <c>ability-readability</c> の実測）。</summary>
    [Fact]
    public void RowsAndReport_ComeOutOfASmallSweep()
    {
        var targets = BalanceTargetsLoader.LoadAbilitySensitivityFromFile(TestData.Find("balance-targets.yaml"));
        var result = AbilitySweep.Run(24, 11UL, only: new HashSet<string> { "contact", "pitcher_sense" }, metrics: true);
        var o = new AbilityReadability.Options();

        var rows = AbilityReadability.Rows(result, targets, o, null);
        var contact = rows.Where(x => x.ConditionId == "contact").ToList();
        Assert.Equal(targets.Abilities["contact"].Metrics.Where(m => !m.Value.IsInvariant).Select(m => m.Key).OrderBy(x => x),
            contact.Select(x => x.MetricId).OrderBy(x => x));
        Assert.All(contact, x => Assert.True(x.FromExpectation));
        Assert.All(contact, x => Assert.Equal(60, x.SpanLv));
        // 期待の無い能力（投手センス）は実測の上位が載る
        Assert.Contains(rows, x => x.ConditionId == "pitcher_sense");
        Assert.DoesNotContain(rows, x => x.ConditionId == "pitcher_sense" && x.FromExpectation);

        var text = AbilityReadability.Report(result, targets, o, null, 0);
        Assert.Contains("# 見えない能力の読み取りやすさ", text);
        Assert.Contains("ミート", text);
        Assert.Contains("## 4. 混ざり", text);
    }
}
