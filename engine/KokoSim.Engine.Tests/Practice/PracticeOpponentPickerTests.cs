using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Practice;
using Xunit;

namespace KokoSim.Engine.Tests.Practice;

/// <summary>練習試合の目的ごとの相手選び（設計書06 §3.3c・2026-12-30 オーナー決定）。</summary>
public sealed class PracticeOpponentPickerTests
{
    private static readonly PracticeMatchCoefficients C = new();
    private static readonly PracticeAim[] HomeAims =
        { PracticeAim.EvenMatch, PracticeAim.Stronger, PracticeAim.GoodPitching, PracticeAim.StrongBatting, PracticeAim.Revenge };

    /// <summary>自校のランクに対する見込みを、本物の受諾の式から付けた県の学校。</summary>
    private static List<PracticeCandidate> Prefecture(double own, int count = 200, ulong seed = 11)
    {
        var rng = new Xoshiro256Random(seed);
        var ownTier = Tiers.FromDisplayed(own);
        var list = new List<PracticeCandidate>();
        for (var i = 0; i < count; i++)
        {
            var overall = 15 + 75 * rng.NextDouble() * rng.NextDouble() + 5 * rng.NextDouble();
            var tier = Tiers.FromDisplayed(overall);
            list.Add(new PracticeCandidate(i, tier, overall, overall + 20 * rng.NextDouble() - 10, overall + 20 * rng.NextDouble() - 10,
                PracticeMatchModel.AcceptChance(ownTier, tier, 0, C), rng.NextDouble() < 0.06 ? 1000 - i : null, i % 9 == 0));
        }
        return list;
    }

    private static IReadOnlyList<PracticeCandidate> Pick(PracticeAim aim, IReadOnlyList<PracticeCandidate> all, double own)
        => PracticeOpponentPicker.Pick(aim, all, Tiers.FromDisplayed(own), own, C);

    [Fact]
    public void EvenMatch_IsTheEightClosestSchools()
    {
        var all = Prefecture(35);
        var got = Pick(PracticeAim.EvenMatch, all, 35);
        Assert.Equal(8, got.Count);
        var worst = got.Max(x => Math.Abs(x.Overall - 35));
        Assert.All(all.Where(x => !x.IsAway).Except(got), x => Assert.True(Math.Abs(x.Overall - 35) >= worst));
        Assert.Equal(got.OrderBy(x => Math.Abs(x.Overall - 35)).Select(x => x.SchoolId), got.Select(x => x.SchoolId));
    }

    [Fact]
    public void EvenMatch_PutsTheStrongerFirst_WhenEquallyClose()
    {
        var all = new List<PracticeCandidate>
        {
            new(1, Tier.F, 30, 30, 30, 0.8), new(2, Tier.E, 40, 40, 40, 0.6), new(3, Tier.F, 34, 34, 34, 0.8),
        };
        Assert.Equal(new[] { 3, 2, 1 }, Pick(PracticeAim.EvenMatch, all, 35).Select(x => x.SchoolId));
    }

    [Fact]
    public void Stronger_IsHigherRankOnly_AndTheStrongestWithinReachComeFirst()
    {
        var all = Prefecture(35);   // F。見込み20%以上で届くのは C まで
        var own = Tiers.FromDisplayed(35.0);
        var got = Pick(PracticeAim.Stronger, all, 35);
        Assert.Equal(8, got.Count);
        Assert.All(got, x => Assert.True(x.Tier > own));
        Assert.All(got, x => Assert.True(x.AcceptChance >= 0.2 - 1e-9));
        Assert.Contains(got, x => Math.Abs(x.AcceptChance - 0.2) < 1e-9);   // 境目ちょうどの学校を落とさない
        var reach = all.Where(x => !x.IsAway && x.Tier > own && x.AcceptChance >= 0.2 - 1e-9).OrderByDescending(x => x.Overall);
        Assert.Equal(reach.Take(8).Select(x => x.SchoolId), got.Select(x => x.SchoolId));
    }

    [Fact]
    public void Stronger_WhenOnlyFarSchoolsAreAbove_ListsTheNearestOnes()
    {
        var all = new List<PracticeCandidate>
        {
            new(1, Tier.S, 95, 90, 90, 0.02), new(2, Tier.A, 82, 80, 80, 0.02), new(3, Tier.A, 85, 80, 80, 0.02),
            new(4, Tier.G, 20, 20, 20, 0.80), new(5, Tier.D, 52, 50, 50, 0.20),
        };
        // 届く学校（5）→ 残りは見込みが同じなので弱い順。自校と同じか下（4）は出ない
        Assert.Equal(new[] { 5, 2, 3, 1 }, Pick(PracticeAim.Stronger, all, 22).Select(x => x.SchoolId));
        Assert.Empty(PracticeOpponentPicker.Pick(PracticeAim.Stronger, all, Tier.S, 97, C));
    }

    [Theory]
    [InlineData(PracticeAim.GoodPitching)]
    [InlineData(PracticeAim.StrongBatting)]
    public void PitchingAndBatting_AreTheBestAmongLikelyAcceptors(PracticeAim aim)
    {
        double V(PracticeCandidate x) => aim == PracticeAim.GoodPitching ? x.Pitching : x.Batting;
        var all = Prefecture(35);
        var got = Pick(aim, all, 35);
        Assert.Equal(all.Where(x => !x.IsAway && x.AcceptChance >= 0.4 - 1e-9).OrderByDescending(V).Take(8).Select(x => x.SchoolId),
            got.Select(x => x.SchoolId));
        // 受けてくれそうな学校が足りない県では、見込みの高い順に続ける
        var few = new List<PracticeCandidate>
        {
            new(1, Tier.B, 72, 99, 99, 0.02), new(2, Tier.D, 52, 60, 60, 0.20), new(3, Tier.G, 20, 20, 20, 0.80), new(4, Tier.F, 32, 30, 30, 0.60),
        };
        Assert.Equal(new[] { 4, 3, 2, 1 }, Pick(aim, few, 22).Select(x => x.SchoolId));
    }

    [Fact]
    public void Revenge_IsSchoolsWeLostTo_MostRecentFirst()
    {
        var all = Prefecture(35);
        var got = Pick(PracticeAim.Revenge, all, 35);
        Assert.NotEmpty(got);
        Assert.Equal(all.Where(x => !x.IsAway && x.LostSequence != null).OrderByDescending(x => x.LostSequence).Take(8).Select(x => x.SchoolId),
            got.Select(x => x.SchoolId));
    }

    [Fact]
    public void AwaySchools_AppearOnlyUnderAway()
    {
        var all = Prefecture(35);
        foreach (var aim in HomeAims) Assert.DoesNotContain(Pick(aim, all, 35), x => x.IsAway);
        var away = Pick(PracticeAim.Away, all, 35);
        Assert.Equal(8, away.Count);
        Assert.All(away, x => Assert.True(x.IsAway));
    }

    // 弱い学校から強い学校まで、どの自校でも同じ学校が2枚出ず、並びが材料の順番に左右されない
    [Theory]
    [InlineData(18)] [InlineData(35)] [InlineData(55)] [InlineData(75)] [InlineData(95)]
    public void EveryAim_HasNoDuplicates_AndDoesNotDependOnInputOrder(double own)
    {
        var all = Prefecture(own);
        var reversed = Enumerable.Reverse(all).ToList();
        foreach (var aim in HomeAims.Append(PracticeAim.Away))
        {
            var ids = Pick(aim, all, own).Select(x => x.SchoolId).ToList();
            Assert.True(ids.Count <= 8);
            Assert.Equal(ids.Distinct(), ids);
            Assert.Equal(ids, Pick(aim, reversed, own).Select(x => x.SchoolId));
        }
    }

    [Fact]
    public void Refused_LastsOnlyThatWeek_AndIsClearedByRestore()
    {
        var s = new PracticeMatchScheduler(C);
        Assert.False(s.WasRefused(7, 0));
        s.MarkRefused(7, 12);
        s.MarkRefused(8, 12);
        Assert.True(s.WasRefused(7, 12));
        Assert.True(s.WasRefused(8, 12));
        Assert.False(s.WasRefused(9, 12));
        Assert.False(s.WasRefused(7, 13));
        s.MarkRefused(9, 13);
        Assert.False(s.WasRefused(7, 12));   // 前の週の印は残さない
        Assert.False(s.WasRefused(7, 13));   // 前の週に断られた学校が、今週の印に混ざらない
        Assert.True(s.WasRefused(9, 13));
        s.Restore(null);
        Assert.False(s.WasRefused(9, 13));   // 別の進行を読み込んだら消える
    }
}
