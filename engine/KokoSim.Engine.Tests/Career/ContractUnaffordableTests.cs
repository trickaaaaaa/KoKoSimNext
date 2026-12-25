using KokoSim.Engine.Career;
using KokoSim.Engine.Core;
using Xunit;

namespace KokoSim.Engine.Tests.Career;

/// <summary>
/// 払えない年契約の扱い（issue #2482）。結ぶときの判定（合計＋合宿費が部費と収入の見込みに収まるか）と、
/// 年度末の総括で払えない契約を切ること（差額が消えて契約が続く穴を塞ぐ）を固定する。
/// </summary>
public sealed class ContractUnaffordableTests
{
    private static readonly ContractCatalog Catalog = ContractCatalog.Default;
    private static readonly CareerCoefficients C = new();

    private static ContractSet Signed(params (string id, int lv)[] levels)
    {
        var s = new ContractSet();
        foreach (var (id, lv) in levels) s.SetLevel(id, lv);
        return s;
    }

    private static Manager Poor(double funds)
        => new() { Funds = funds, Trust = 0, Fame = 0 };

    [Fact]
    public void ContractsAffordable_CountsFundsAndExpectedIncomeAgainstCampsAndContracts()
    {
        var net0 = CareerEngine.AnnualFundsNet(0, 0, 0, C);   // 契約なしの年間差引
        // 部費が尽きていても、収入の見込みで払える額までは結べる。超えると結べない。
        Assert.True(CareerEngine.ContractsAffordable(0, 0, 0, net0, C));
        Assert.False(CareerEngine.ContractsAffordable(0, 0, 0, net0 + 1, C));
        // 部費が足りれば、その分だけ結べる。
        Assert.True(CareerEngine.ContractsAffordable(100, 0, 0, net0 + 100, C));
        Assert.False(CareerEngine.ContractsAffordable(100, 0, 0, net0 + 101, C));
    }

    [Fact]
    public void FitToBudget_NothingToCut_WhenEverythingFits()
    {
        var set = Signed(("scouting", 3));
        var cuts = Catalog.FitToBudget(set, 10000);
        Assert.Empty(cuts);
        Assert.Equal(3, set.LevelOf("scouting"));
    }

    [Fact]
    public void FitToBudget_LowersToTheHighestTierThatFits()
    {
        var def = Catalog.Find("scouting")!;
        var set = Signed(("scouting", def.MaxLevel));
        var budget = def.Tiers[1].AnnualCost;   // Lv1 だけ払える
        var cuts = Catalog.FitToBudget(set, budget);
        Assert.Single(cuts);
        Assert.Equal(def.MaxLevel, cuts[0].FromLevel);
        Assert.Equal(1, cuts[0].ToLevel);
        Assert.Equal(1, set.LevelOf("scouting"));
    }

    [Fact]
    public void FitToBudget_CancelsWhenNothingFits_AndLaterContractsGoFirst()
    {
        var scout = Catalog.Find("scouting")!;
        var other = Catalog.Contracts.First(d => d.Id != "scouting" && d.MaxLevel >= 1);
        var set = Signed(("scouting", 1), (other.Id, 1));
        var cuts = Catalog.FitToBudget(set, scout.Tiers[1].AnnualCost);   // 先頭のスカウト網だけで予算を使い切る
        Assert.Equal(1, set.LevelOf("scouting"));
        Assert.Equal(0, set.LevelOf(other.Id));
        Assert.Contains(cuts, x => x.Id == other.Id && x.ToLevel == 0);
    }

    [Fact]
    public void Summary_CutsContractsTheClubCannotPay_InsteadOfDroppingTheBalance()
    {
        var set = Signed(("scouting", 3));
        var fullCost = Catalog.Aggregate(set).AnnualCost;
        var cuts = new System.Collections.Generic.List<ContractCut>();
        const double start = 0;
        var m = Poor(start);
        var rng = new Xoshiro256Random(1);
        ManagerSeasonUpdate.Apply(m, false, false, 0, rng, contracts: Catalog.Aggregate(set), attendSeminar: false,
            fitContracts: budget => { cuts.AddRange(Catalog.FitToBudget(set, budget)); return Catalog.Aggregate(set); });
        Assert.NotEmpty(cuts);
        Assert.True(set.LevelOf("scouting") < 3);

        // 総括後の信頼度・名声から、その年の収入と合宿費を出す（大会の勝ちは無し・一時金も無し）。
        var income = CareerEngine.AnnualBudgetIncome(m.Trust, C) + CareerEngine.AnnualDonationIncome(m.Fame, false, false, C);
        var regular = CareerEngine.RegularIncome(m.Trust, m.Fame, C);
        var camps = CareerEngine.AnnualFixedExpense(0, C, regular);
        var cutCost = Catalog.Aggregate(set).AnnualCost;

        // 切る前の年額なら赤字（差額が黙って消える条件）で、切ったあとの年額は収まっている。
        Assert.True(start + income - camps - fullCost < 0);
        Assert.True(cutCost < fullCost);
        var expected = start + income - camps - cutCost;
        Assert.True(expected > 0);   // 0への丸めが効いていない
        Assert.Equal(expected, m.Funds, 6);
    }

    [Fact]
    public void Summary_WithoutFitHook_KeepsTheOldBehaviour()
    {
        var set = Signed(("scouting", 3));
        var m = Poor(0);
        ManagerSeasonUpdate.Apply(m, false, false, 0, new Xoshiro256Random(1), contracts: Catalog.Aggregate(set));
        Assert.Equal(3, set.LevelOf("scouting"));
        Assert.Equal(0, m.Funds);   // 赤字ぶんは0へ丸められる
    }
}
