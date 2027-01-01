using System;
using System.Collections.Generic;
using KokoSim.Engine.Career;
using KokoSim.Engine.Core;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Career;

/// <summary>フリー監督の3年契約（issue #3638・設計書04 §1.3）: 年の数え方・目標・達成の判定・部費。</summary>
public sealed class ManagerContractTests
{
    private const int Me = 7;
    private static readonly CareerCoefficients C = new();

    // ===== 年の数え方 =====

    [Fact]
    public void ThreeSummers_AreCountedOnceEach()
    {
        var c = new ManagerContract { Target = ContractTarget.Best8, AnnualFunds = 500 };
        var results = new[] { true, false, true };
        for (var y = 0; y < 3; y++)
        {
            Assert.False(c.Finished);
            c = c.CountSummer(results[y]);
            Assert.Equal(y + 1, c.YearsDone);
            Assert.Equal(c, c.CountSummer(!results[y]));   // 同じ年度に2回数えない
            c = c.CloseYear(reachedKoshien: !results[y]);  // 夏を数えた年は、年度末の拾い直しが効かない
            Assert.Equal(y + 1, c.YearsDone);
        }
        Assert.True(c.Finished);
        Assert.Equal(new[] { true, false, true }, new[] { c.Hit(0), c.Hit(1), c.Hit(2) });
        Assert.Equal(2, c.Hits);
        Assert.Equal((ContractTarget.Best8, 500.0), (c.Target, c.AnnualFunds));
        Assert.Equal(c, c.CountSummer(true));              // 選ばないまま次の夏に入っても、4年目は数えない
    }

    /// <summary>夏を数えそこねた年も、年度末に必ず1年進む＝契約が終わらないまま止まらない。甲子園に出ていれば達成。</summary>
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void CloseYear_PicksUpAMissedSummer(bool koshien, int hits)
    {
        var c = new ManagerContract().CloseYear(koshien);
        Assert.Equal(1, c.YearsDone);
        Assert.Equal(hits, c.Hits);
        Assert.False(c.SummerCounted);
    }

    [Theory]
    [InlineData(0b000, false)]
    [InlineData(0b010, false)]
    [InlineData(0b101, true)]
    [InlineData(0b111, true)]
    public void Kept_NeedsTwoOfThree(int mask, bool kept)
        => Assert.Equal(kept, ManagerContracts.Kept(new ManagerContract { YearsDone = 3, HitMask = mask }, C));

    /// <summary>逆転の目（2027-01-01 オーナー決定）: 2年続けて未達成でも、3年目に甲子園に出れば続く。1・2年目の甲子園は、ふつうの達成1回ぶん。</summary>
    [Theory]
    [InlineData(2, true)]
    [InlineData(1, false)]
    [InlineData(0, false)]
    public void KoshienInTheLastYear_KeepsTheContract(int koshienYear, bool kept)
    {
        var c = new ManagerContract { Target = ContractTarget.Champion };
        for (var y = 0; y < 3; y++) c = ManagerContracts.CountSummer(c, y == koshienYear ? new[] { Win(2), Win(1) } : new[] { Lose(5) }, Me).CloseYear(false);
        Assert.Equal(1, c.Hits);
        Assert.Equal(koshienYear == 2, c.LastYearKoshien);
        Assert.Equal(kept, ManagerContracts.Kept(c, C));
        // 3年目に目標だけ達成しても（甲子園には出ない）、1回では続かない
        var onlyTarget = new ManagerContract { Target = ContractTarget.OneWin, YearsDone = 2 }.CountSummer(reached: true);
        Assert.False(ManagerContracts.Kept(onlyTarget, C));
    }

    /// <summary>途中の年の会話は、達成の数と残りの年で決まる。3年を終えた年と、まだ1年も終えていない年は出さない。</summary>
    [Theory]
    [InlineData(0, 0b000, null)]
    [InlineData(1, 0b001, TransferTalk.FirstHit)]
    [InlineData(1, 0b000, TransferTalk.FirstMiss)]
    [InlineData(2, 0b011, TransferTalk.Secured)]
    [InlineData(2, 0b001, TransferTalk.LastChance)]
    [InlineData(2, 0b010, TransferTalk.LastChance)]
    [InlineData(2, 0b000, TransferTalk.KoshienOnly)]
    [InlineData(3, 0b011, null)]
    public void ContractYearTalk_FollowsTheRecord(int done, int mask, string? expected)
        => Assert.Equal(expected, TransferTalk.ContractYearEventIdOf(new ManagerContract { YearsDone = done, HitMask = mask }, C));

    // ===== 達成の判定 =====

    private static BracketMatch Win(int left, string round = "") => new(round, left, "", "", Me, 1, 1, 0, true);
    private static BracketMatch Lose(int left, string round = "") => new(round, left, "", "", 1, Me, 1, 0, true);

    /// <summary>負けた回戦ごとに、どの目標まで達成になるか（達成した一番高い目標。-1＝どれも達成しない）。</summary>
    [Theory]
    [InlineData(6, 0)]    // ベスト64で敗退
    [InlineData(5, 0)]
    [InlineData(4, 1)]    // ベスト16
    [InlineData(3, 2)]    // ベスト8
    [InlineData(2, 3)]    // ベスト4
    [InlineData(1, 3)]    // 準優勝は、優勝の目標には届いていない
    [InlineData(0, 4)]    // 優勝
    public void Reached_FollowsThePlacing(int lostWith, int highest)
    {
        var matches = new List<BracketMatch>();
        for (var left = 7; left > lostWith; left--) matches.Add(Win(left));
        if (lostWith > 0) matches.Add(Lose(lostWith));
        matches.Add(new BracketMatch("", 5, "", "", 2, 3, 9, 0, false));   // ほかの学校の試合は関係ない
        foreach (ContractTarget t in Enum.GetValues(typeof(ContractTarget)))
            Assert.Equal((int)t <= highest, ManagerContracts.Reached(t, matches, Me));
    }

    [Fact]
    public void Reached_NeedsAWin_AndIgnoresTheThirdPlaceMatch()
    {
        // 不戦勝でベスト16に入って、初戦で負けた
        Assert.False(ManagerContracts.Reached(ContractTarget.OneWin, new[] { Lose(4) }, Me));
        Assert.False(ManagerContracts.Reached(ContractTarget.Best16, new[] { Lose(4) }, Me));
        Assert.False(ManagerContracts.Reached(ContractTarget.OneWin, Array.Empty<BracketMatch>(), Me));
        // 準決勝で負けて3位決定戦に勝っても、優勝ではない
        var third = new[] { Win(4), Win(3), Lose(2), Win(1, BracketMatch.ThirdPlaceRoundName) };
        Assert.True(ManagerContracts.Reached(ContractTarget.Best4, third, Me));
        Assert.False(ManagerContracts.Reached(ContractTarget.Champion, third, Me));
    }

    // ===== 目標と部費の決め方 =====

    /// <summary>強い学校ほど目標も部費も高い（下がる所が無い）。同じ強さなら、学校の多い県ほど目標は低い。</summary>
    [Fact]
    public void TargetAndFunds_RiseWithStrength_AndBigPrefecturesAskLess()
    {
        foreach (PrefectureSize field in Enum.GetValues(typeof(PrefectureSize)))
            for (var s = 20.0; s < 99; s += 0.5)
            {
                Assert.True(ManagerContracts.TargetFor(s, field, C) <= ManagerContracts.TargetFor(s + 0.5, field, C));
                Assert.True(ManagerContracts.FundsFor(s, C) <= ManagerContracts.FundsFor(s + 0.5, C));
                Assert.InRange(ManagerContracts.FundsFor(s, C), C.ContractFundsMin, C.ContractFundsMax);
            }
        for (var s = 20.0; s < 99; s += 0.5)
        {
            Assert.True(ManagerContracts.TargetFor(s, PrefectureSize.Large, C) <= ManagerContracts.TargetFor(s, PrefectureSize.Medium, C));
            Assert.True(ManagerContracts.TargetFor(s, PrefectureSize.Medium, C) <= ManagerContracts.TargetFor(s, PrefectureSize.Small, C));
        }
    }

    /// <summary>続けるたびに部費は上がって上限で止まり、目標は下がらない（学校が弱くなっていても）。年は数え直し。</summary>
    [Fact]
    public void Renew_RaisesFundsToTheCap_AndNeverLowersTheTarget()
    {
        var done = new ManagerContract { YearsDone = 3, HitMask = 0b111, Target = ContractTarget.Best8, AnnualFunds = C.ContractFundsMax - 1.5 * C.ContractRenewFundsStep };
        var weakNow = ManagerContracts.Renew(done, 30, PrefectureSize.Medium, C);
        Assert.Equal(ContractTarget.Best8, weakNow.Target);
        Assert.Equal(done.AnnualFunds + C.ContractRenewFundsStep, weakNow.AnnualFunds, 9);
        Assert.Equal((0, 0, false), (weakNow.YearsDone, weakNow.HitMask, weakNow.SummerCounted));
        Assert.Equal(C.ContractFundsMax, ManagerContracts.Renew(weakNow, 30, PrefectureSize.Medium, C).AnnualFunds, 9);
        Assert.Equal(ContractTarget.Champion, ManagerContracts.Renew(done, 99, PrefectureSize.Medium, C).Target);
        Assert.Equal(ContractTarget.Champion, ManagerContracts.Renew(done with { Target = ContractTarget.Champion }, 99, PrefectureSize.Medium, C with { ContractRenewTargetStep = 1 }).Target);
    }

    // ===== 部費 =====

    /// <summary>契約の上乗せは年度末にそのまま入る（合宿の費用は変わらない＝丸ごと使える）。教員の部費は1円も変わらない。</summary>
    [Fact]
    public void AnnualFunds_ArriveInTheSettlement_ForFreeManagersOnly()
    {
        (double Funds, YearSettlement S) Year(ManagerContract? contract)
        {
            var m = new Manager { Funds = 500, Trust = 50, Fame = 50, Contract = contract, Status = contract is null ? ManagerStatus.Teacher : ManagerStatus.Free };
            YearSettlement? s = null;
            ManagerSeasonUpdate.Apply(m, false, false, 4, new Xoshiro256Random(3), attendSeminar: false, settled: x => s = x);
            return (m.Funds, s!);
        }
        var teacher = Year(null);
        var free = Year(new ManagerContract { AnnualFunds = 630 });
        Assert.Equal(0, teacher.S.ManagerContract);
        Assert.Equal(630, free.S.ManagerContract);
        Assert.Equal(630, free.Funds - teacher.Funds, 6);
        Assert.Equal(teacher.S.Camps, free.S.Camps, 9);
        Assert.Equal(free.S.After, free.S.Before + free.S.Income - free.S.Expense, 6);
        // 見込みの額も同じだけ増える（年契約を結べるかの判定・年度末の見込み）
        Assert.Equal(630, CareerEngine.AnnualFundsNet(50, 50, 100, C, managerContractFunds: 630) - CareerEngine.AnnualFundsNet(50, 50, 100, C), 9);
        Assert.Equal(630, CareerEngine.ProjectedFunds(500, 50, 50, 100, C, managerContractFunds: 630) - CareerEngine.ProjectedFunds(500, 50, 50, 100, C), 9);
    }
}
