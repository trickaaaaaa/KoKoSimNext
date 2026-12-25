using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Career;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// 入部予定者の事前開示（設計書04 §2.1 効果2・issue #587）。スカウト網の契約段を上げるほど
/// 「見立てが実態に近づき、？が減る」ことを固定する。表示専用＝選手そのものには触れない。
/// </summary>
public sealed class ProspectScoutingTests
{
    private static readonly RosterCoefficients Roster = new();
    private static readonly TeamStrengthCoefficients Strength = new();
    private static readonly ProspectScoutingCoefficients Scout = new();

    /// <summary>スカウト網の段が上がるほど推定誤差が縮む（Lv1 &gt; Lv2 &gt; Lv3）。</summary>
    [Fact]
    public void HigherContractTier_ShrinksEstimateError()
    {
        var errors = new List<double>();
        foreach (var level in new[] { 1, 2, 3 })
            errors.Add(MeanAbsoluteError(DisclosureOf(level), seed: 560000));

        Assert.True(errors[0] > errors[1], $"Lv1({errors[0]:F2}) が Lv2({errors[1]:F2}) 以下");
        Assert.True(errors[1] > errors[2], $"Lv2({errors[1]:F2}) が Lv3({errors[2]:F2}) 以下");
    }

    /// <summary>未契約（開示0）はいちばん当てにならない。</summary>
    [Fact]
    public void NoContract_HasLargestError()
    {
        var none = MeanAbsoluteError(DisclosureOf(0), seed: 561000);
        var lv1 = MeanAbsoluteError(DisclosureOf(1), seed: 561000);
        Assert.True(none > lv1, $"未契約({none:F2}) が Lv1({lv1:F2}) 以下");
    }

    /// <summary>段が上がるほど隠しパラメータの「？」が減る。</summary>
    [Fact]
    public void HigherContractTier_RevealsMoreHiddenParams()
    {
        var unknowns = new[] { 0, 1, 2, 3 }.Select(lv => MeanUnknownCount(DisclosureOf(lv), seed: 562000)).ToList();
        for (var i = 1; i < unknowns.Count; i++)
            Assert.True(unknowns[i] < unknowns[i - 1],
                $"段{i} の？平均({unknowns[i]:F2}) が段{i - 1}({unknowns[i - 1]:F2}) 以上");
    }

    /// <summary>育成眼が高いほど開示精度が上がる。初期値（20）は上乗せなし・契約と合算して1で頭打ち（設計書04 §1.1・issue #1484）。</summary>
    [Fact]
    public void TalentEye_RaisesDisclosure_OnTopOfContract()
    {
        Assert.Equal(0.45, ProspectScouting.EffectiveDisclosure(0.45, 20, Scout), 9);
        Assert.Equal(0.45, ProspectScouting.EffectiveDisclosure(0.45, 5, Scout), 9);
        var mid = ProspectScouting.EffectiveDisclosure(0.45, 60, Scout);
        var high = ProspectScouting.EffectiveDisclosure(0.45, 99, Scout);
        Assert.True(0.45 < mid && mid < high, $"{mid} {high}");
        Assert.Equal(1.0, ProspectScouting.EffectiveDisclosure(0.95, 99, Scout), 9);
    }

    /// <summary>育成眼が高い監督ほど、同じ契約でも推定誤差が縮み隠しパラメータの「？」が減る。</summary>
    [Fact]
    public void HighTalentEye_ShrinksErrorAndUnknowns()
    {
        var low = ProspectScouting.EffectiveDisclosure(0.15, 20, Scout);
        var high = ProspectScouting.EffectiveDisclosure(0.15, 99, Scout);
        Assert.True(MeanAbsoluteError(low, seed: 564000) > MeanAbsoluteError(high, seed: 564000));
        Assert.True(MeanUnknownCount(low, seed: 565000) > MeanUnknownCount(high, seed: 565000));
    }

    /// <summary>同シード同結果（不変条件#2）。</summary>
    [Fact]
    public void Survey_IsDeterministic()
    {
        var cohort = ProspectGenerator.Intake(1, Roster, new Xoshiro256Random(563000));
        var a = ProspectScouting.Survey(cohort, 0.45, Strength, Scout, new Xoshiro256Random(999));
        var b = ProspectScouting.Survey(cohort, 0.45, Strength, Scout, new Xoshiro256Random(999));

        Assert.Equal(a.Count, b.Count);
        for (var i = 0; i < a.Count; i++)
        {
            Assert.Equal(a[i].Batting, b[i].Batting, 12);
            Assert.Equal(a[i].Pitching, b[i].Pitching, 12);
            Assert.Equal(a[i].UnknownCount, b[i].UnknownCount);
        }
    }

    /// <summary>見立ては選手に触れない（能力・適性は下見の前後で不変）。</summary>
    [Fact]
    public void Survey_DoesNotMutatePlayers()
    {
        var cohort = ProspectGenerator.Intake(1, Roster, new Xoshiro256Random(564000));
        var before = cohort.Select(p => PlayerStrengthProfile.Compute(p, Strength)).ToList();

        ProspectScouting.Survey(cohort, 0.75, Strength, Scout, new Xoshiro256Random(1));

        var after = cohort.Select(p => PlayerStrengthProfile.Compute(p, Strength)).ToList();
        Assert.Equal(before, after);
    }

    /// <summary>推定値は 0〜100 に収まる（極端な乱数でも画面がはみ出さない）。</summary>
    [Fact]
    public void Estimates_StayInRange()
    {
        for (var s = 0; s < 200; s++)
        {
            var cohort = ProspectGenerator.Intake(1, Roster, new Xoshiro256Random((ulong)(565000 + s)));
            foreach (var r in ProspectScouting.Survey(cohort, 0.0, Strength, Scout, new Xoshiro256Random((ulong)s)))
            {
                Assert.InRange(r.Batting, 0.0, 100.0);
                Assert.InRange(r.Mobility, 0.0, 100.0);
                Assert.InRange(r.Defense, 0.0, 100.0);
                Assert.InRange(r.Pitching, 0.0, 100.0);
                Assert.InRange(r.UnknownCount, 0, 4);
            }
        }
    }

    /// <summary>開示精度は契約段で単調に上がる（カタログ側の固定）。</summary>
    [Fact]
    public void ContractCatalog_DisclosureIsMonotonic()
    {
        var d = new[] { 0, 1, 2, 3 }.Select(DisclosureOf).ToList();
        for (var i = 1; i < d.Count; i++) Assert.True(d[i] > d[i - 1], $"段{i} の開示が段{i - 1} 以下");
        Assert.InRange(d[^1], 0.0, 1.0);
    }

    /// <summary>issue #2484: 段1（4分野を持たない見立て）の口説き落とし組は、0の4連でなく契約の開示で引き直した見立てになる。</summary>
    [Fact]
    public void FromRecruit_Tier1_ReSurveysInsteadOfZeros()
    {
        var cohort = ProspectGenerator.Intake(1, Roster, new Xoshiro256Random(2484));
        var p = cohort[0];
        var tier1 = new ScoutReport { Tier = 1 };   // 4分野は0のまま
        var r = ProspectScouting.FromRecruit(p, tier1, DisclosureOf(1), Strength, Scout, new Xoshiro256Random(1));
        var actual = PlayerStrengthProfile.Compute(p, Strength);
        Assert.True(r.Batting > 0 || r.Mobility > 0 || r.Defense > 0 || r.Pitching > 0);
        Assert.Equal(p.Name, r.Name);
        Assert.InRange(Math.Abs(r.Batting - actual.Batting), 0, 60);
        var again = ProspectScouting.FromRecruit(p, tier1, DisclosureOf(1), Strength, Scout, new Xoshiro256Random(1));
        Assert.Equal(r.Batting, again.Batting);
    }

    /// <summary>issue #2484: 段2以上は候補一覧で見えていた値のまま。</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void FromRecruit_Tier2Plus_KeepsVisibleValues(int tier)
    {
        var p = ProspectGenerator.Intake(1, Roster, new Xoshiro256Random(2485))[0];
        var rep = new ScoutReport { Tier = tier, Batting = 61, Mobility = 42, Defense = 55, Pitching = 17 };
        var r = ProspectScouting.FromRecruit(p, rep, DisclosureOf(tier), Strength, Scout, new Xoshiro256Random(1));
        Assert.Equal((61.0, 42.0, 55.0, 17.0), (r.Batting, r.Mobility, r.Defense, r.Pitching));
    }

    /// <summary>issue #2991: 隠し項目は段1〜3で同じ扱い（段2以上でも必ず「？×4」にならない）。開示が高いほど判明が増える。</summary>
    [Fact]
    public void FromRecruit_HiddenFlags_DrawnForAllTiers()
    {
        var p = ProspectGenerator.Intake(1, Roster, new Xoshiro256Random(2991))[0];
        foreach (var tier in new[] { 1, 2, 3 })
        {
            var rep = new ScoutReport { Tier = tier, Batting = 61, Mobility = 42, Defense = 55, Pitching = 17 };
            var known = 0;
            for (var s = 0; s < 400; s++)
            {
                var r = ProspectScouting.FromRecruit(p, rep, DisclosureOf(tier), Strength, Scout, new Xoshiro256Random((ulong)(s + 1)));
                known += (r.KnowsGrowthType ? 1 : 0) + (r.KnowsPotential ? 1 : 0)
                       + (r.KnowsPersonality ? 1 : 0) + (r.KnowsInjuryResistance ? 1 : 0);
            }
            Assert.True(known > 0, $"段{tier} で隠し項目が1つも判明しない");
        }
    }

    // --- 補助 ---

    private static double DisclosureOf(int scoutingLevel)
    {
        var set = new ContractSet();
        set.SetLevel("scouting", scoutingLevel);
        return ContractCatalog.Default.Aggregate(set).ProspectDisclosure;
    }

    private static double MeanAbsoluteError(double disclosure, int seed)
    {
        double sum = 0;
        var n = 0;
        for (var s = 0; s < 300; s++)
        {
            var cohort = ProspectGenerator.Intake(1, Roster, new Xoshiro256Random((ulong)(seed + s)));
            var reports = ProspectScouting.Survey(
                cohort, disclosure, Strength, Scout, new Xoshiro256Random((ulong)(seed + 100000 + s)));
            for (var i = 0; i < cohort.Count; i++)
            {
                var actual = PlayerStrengthProfile.Compute(cohort[i], Strength);
                sum += Math.Abs(actual.Batting - reports[i].Batting)
                       + Math.Abs(actual.Pitching - reports[i].Pitching);
                n += 2;
            }
        }
        return sum / n;
    }

    private static double MeanUnknownCount(double disclosure, int seed)
    {
        double sum = 0;
        var n = 0;
        for (var s = 0; s < 300; s++)
        {
            var cohort = ProspectGenerator.Intake(1, Roster, new Xoshiro256Random((ulong)(seed + s)));
            foreach (var r in ProspectScouting.Survey(
                         cohort, disclosure, Strength, Scout, new Xoshiro256Random((ulong)(seed + 100000 + s))))
            {
                sum += r.UnknownCount;
                n++;
            }
        }
        return sum / n;
    }
}
