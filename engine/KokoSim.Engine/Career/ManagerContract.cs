using System;
using System.Collections.Generic;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;

namespace KokoSim.Engine.Career;

/// <summary>監督契約の夏の目標（夏の県大会で、ここまで勝ち上がれば「達成」）。下ほど高い。</summary>
public enum ContractTarget { OneWin, Best16, Best8, Best4, Champion }

/// <summary>
/// フリー監督の3年契約（issue #3638・設計書04 §1.3）。部費の上乗せと引き換えに、3年のうち
/// <see cref="CareerCoefficients.ContractHitsNeeded"/> 回は夏の目標を達成しなければならない。値だけを持つ。
/// </summary>
public sealed record ManagerContract
{
    public const int Years = 3;

    /// <summary>夏を終えた年の数（0〜3）。</summary>
    public int YearsDone { get; init; }
    /// <summary>目標を達成した年の印（下の桁から1年目・2年目・3年目）。</summary>
    public int HitMask { get; init; }
    public ContractTarget Target { get; init; }
    /// <summary>毎年の部費の上乗せ[万円]。年度末の総括で入る。</summary>
    public double AnnualFunds { get; init; }
    /// <summary>この年度の夏を数え終えたか（同じ年に2回数えない・数えそこねた年を年度末に拾う）。</summary>
    public bool SummerCounted { get; init; }
    /// <summary>3年目に甲子園に出たか。達成の数が足りなくても、契約は続く（2027-01-01 オーナー決定＝2年続けて未達成でも、逆転の目を残す）。</summary>
    public bool LastYearKoshien { get; init; }

    public bool Hit(int year) => (HitMask & (1 << year)) != 0;

    /// <summary>達成した年の数。</summary>
    public int Hits
    {
        get
        {
            var n = 0;
            for (var i = 0; i < Years; i++) if (Hit(i)) n++;
            return n;
        }
    }

    /// <summary>3年とも夏を終えたか＝次の3月に続けるか終わりかが決まる。</summary>
    public bool Finished => YearsDone >= Years;

    /// <summary>夏の県大会が終わったとき。<paramref name="koshien"/>＝県で優勝して甲子園に出る。</summary>
    public ManagerContract CountSummer(bool reached, bool koshien = false)
        => SummerCounted || Finished ? this : this with
        {
            YearsDone = YearsDone + 1,
            HitMask = reached || koshien ? HitMask | (1 << YearsDone) : HitMask,
            LastYearKoshien = koshien && YearsDone == Years - 1,
            SummerCounted = true,
        };

    /// <summary>年度末。夏を数えそこねた年も、ここで必ず1年進む（甲子園に出ていれば達成）。</summary>
    public ManagerContract CloseYear(bool reachedKoshien) => CountSummer(reachedKoshien, reachedKoshien) with { SummerCounted = false };
}

/// <summary>監督契約の目標・額・達成の判定（純関数・乱数なし）。</summary>
public static class ManagerContracts
{
    /// <summary>
    /// 契約で示す夏の目標。その強さの学校が、6〜7割の年で届く高さに置く（測定の表は設計書04 §1.3）。学校の強さ（総合）と、
    /// 夏の出場校数の段（<see cref="StartStrengths.SizeFor"/>。小さい県ほど同じ強さで上まで行ける）から決める。
    /// </summary>
    public static ContractTarget TargetFor(double strength, PrefectureSize size, CareerCoefficients c)
    {
        var table = size switch
        {
            PrefectureSize.Small => c.ContractTargetStrengthSmall,
            PrefectureSize.Large => c.ContractTargetStrengthLarge,
            _ => c.ContractTargetStrengthMedium,
        };
        var target = ContractTarget.OneWin;
        for (var i = 0; i < table.Count; i++) if (strength >= table[i]) target = (ContractTarget)(i + 1);
        return target;
    }

    /// <summary>毎年の部費の上乗せ[万円]。強い学校ほど多い（下限と上限のあいだを総合で比例・10万円きざみ）。</summary>
    public static double FundsFor(double strength, CareerCoefficients c)
    {
        var t = Math.Clamp((strength - c.ContractFundsStrengthMin) / (c.ContractFundsStrengthMax - c.ContractFundsStrengthMin), 0.0, 1.0);
        return Math.Round((c.ContractFundsMin + (c.ContractFundsMax - c.ContractFundsMin) * t) / 10.0) * 10.0;
    }

    /// <summary>はじめて監督になる学校と結ぶ契約。</summary>
    public static ManagerContract Offer(double strength, PrefectureSize size, CareerCoefficients c)
        => new() { Target = TargetFor(strength, size, c), AnnualFunds = FundsFor(strength, c) };

    /// <summary>
    /// 同じ学校で次の3年を結ぶ契約。目標も部費も前より下がらない。目標は今の強さで決め直し（＋<see cref="CareerCoefficients.ContractRenewTargetStep"/> 段）、
    /// 部費は <see cref="CareerCoefficients.ContractRenewFundsStep"/> ずつ上がって <see cref="CareerCoefficients.ContractFundsMax"/> で止まる。
    /// </summary>
    public static ManagerContract Renew(ManagerContract previous, double strength, PrefectureSize size, CareerCoefficients c)
    {
        var target = Math.Max((int)previous.Target + c.ContractRenewTargetStep, (int)TargetFor(strength, size, c));
        return new ManagerContract
        {
            Target = (ContractTarget)Math.Min((int)ContractTarget.Champion, target),
            AnnualFunds = Math.Min(c.ContractFundsMax, Math.Max(previous.AnnualFunds + c.ContractRenewFundsStep, FundsFor(strength, c))),
        };
    }

    /// <summary>3年を終えた契約が続くか。</summary>
    public static bool Kept(ManagerContract contract, CareerCoefficients c) => contract.Hits >= c.ContractHitsNeeded || contract.LastYearKoshien;

    /// <summary>夏の県大会の結果を契約に記録する。</summary>
    public static ManagerContract CountSummer(ManagerContract contract, IReadOnlyCollection<BracketMatch> matches, int schoolId)
        => contract.CountSummer(Reached(contract.Target, matches, schoolId), Reached(ContractTarget.Champion, matches, schoolId));

    /// <summary>
    /// 夏の県大会の試合から、目標を達成したか。順位の数え方は <see cref="TournamentPlacingFame"/> と同じで、
    /// 1勝もしていなければ（不戦勝だけで残っていても）達成にしない。優勝＝甲子園出場は、どの目標でも達成。
    /// </summary>
    public static bool Reached(ContractTarget target, IEnumerable<BracketMatch> matches, int schoolId)
    {
        var wins = 0;
        var champion = false;
        var lostWith = int.MaxValue;   // 負けた試合から数えた残りの回戦（1＝決勝）
        foreach (var m in matches)
        {
            if (m.WinnerId == schoolId)
            {
                wins++;
                if (m.RoundsRemaining == 1 && !m.IsThirdPlace) champion = true;
            }
            else if (m.LoserId == schoolId && !m.IsThirdPlace) lostWith = m.RoundsRemaining;
        }
        if (champion) return true;
        if (wins == 0) return false;
        return target switch
        {
            ContractTarget.OneWin => true,
            ContractTarget.Best16 => lostWith <= 4,
            ContractTarget.Best8 => lostWith <= 3,
            ContractTarget.Best4 => lostWith <= 2,
            _ => false,
        };
    }
}
