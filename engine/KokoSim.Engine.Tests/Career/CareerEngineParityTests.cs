using System.Linq;
using KokoSim.Engine.Career;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation;
using Xunit;

namespace KokoSim.Engine.Tests.Career;

/// <summary>統計シム（CareerEngine）が実ゲームと同じ監督メタ経路を通ること（issue #1222）。</summary>
public sealed class CareerEngineParityTests
{
    private static readonly SchoolNameVocab Vocab = new();
    private static readonly NationCoefficients NationCoeff = new();
    private static readonly CareerCoefficients C = new();

    [Theory]
    [InlineData(1UL)]
    [InlineData(42UL)]
    [InlineData(99UL)]
    public void ForcedTransfer_StaysInSamePrefecture(ulong seed)
    {
        var t = CareerEngine.Run(28, new Manager(), Vocab, NationCoeff, C, new Xoshiro256Random(seed));
        var forced = 0;
        for (var i = 1; i < t.Years.Count; i++)
        {
            var y = t.Years[i];
            if (!y.Transferred || y.Status != ManagerStatus.Teacher) continue;
            forced++;
            Assert.Equal(t.Years[i - 1].Prefecture, y.Prefecture);
        }
        Assert.True(forced > 0, "強制転任が1度も起きないシードでは検証にならない");
    }

    /// <summary>フリー化して本拠地へ移った年も、信頼度は転任のリセット（設計書04 §1.3・issue #2980）。</summary>
    [Theory]
    [InlineData(1UL)]
    [InlineData(42UL)]
    [InlineData(99UL)]
    public void BecomingFree_ResetsTrust(ulong seed)
    {
        var t = CareerEngine.Run(28, new Manager(), Vocab, NationCoeff, C, new Xoshiro256Random(seed));
        var free = t.Years.FirstOrDefault(y => y.Status == ManagerStatus.Free);
        Assert.True(free != null, "フリー化しないシードでは検証にならない");
        Assert.True(free!.Transferred);
        Assert.Equal(C.TrustReset, free.Trust, 6);
    }

    [Fact]
    public void NewGameHasNoScoutContract_SoNoScoutCostIsDeducted()
    {
        var m = new Manager();
        var funds0 = m.Funds;
        var t = CareerEngine.Run(1, m, Vocab, NationCoeff, C, new Xoshiro256Random(5));
        var y = t.Years[0];
        Assert.False(y.Transferred);
        Assert.False(y.ReachedKoshien);
        var expected = funds0
            + CareerEngine.AnnualBudgetIncome(m.Trust, C)
            + CareerEngine.AnnualDonationIncome(m.Fame, y.ReachedKoshien, y.NationalChampion, C)
            + CareerEngine.TournamentPrizeIncome(y.Wins, 0, C)   // 大会報奨（issue #1469）。この年は甲子園に出ていない
            - CareerEngine.AnnualFixedExpense(0, C, CareerEngine.RegularIncome(m.Trust, m.Fame, C));   // 合宿費は総括の時点の収入から（#2294）
        // キャリアシムは講習会に「参加する」固定（issue #1483）。資金が足りる年は費用を払う。
        var seminar = new ManagerGrowthCoefficients();
        if (expected >= seminar.SeminarCost) expected -= seminar.SeminarCost;
        Assert.Equal(System.Math.Max(0, expected), m.Funds, 6);
    }

    [Fact]
    public void YearlyUpdate_GoesThroughManagerSeasonUpdate()
    {
        var m = new Manager();
        var start = m.TeamManagerGrade;
        CareerEngine.Run(2, m, Vocab, NationCoeff, C, new Xoshiro256Random(5));
        Assert.Equal(start + 2, m.TeamManagerGrade);
    }
}
