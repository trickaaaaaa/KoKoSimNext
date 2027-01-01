namespace KokoSim.Engine.Career;

/// <summary>
/// 年度末の部費の決算の内訳[万円]（設計書04 §1.4・issue #3571）。<see cref="CareerEngine"/> の年度更新が、実際に足し引きした額をそのまま渡す。表示専用。
/// </summary>
public sealed record YearSettlement
{
    /// <summary>決算の前と後の部費。</summary>
    public double Before { get; init; }
    public double After { get; init; }

    // 入るお金
    public double SchoolBudget { get; init; }
    public double Investment { get; init; }
    public double Boosters { get; init; }
    public double KoshienBonus { get; init; }
    public double TitleBonus { get; init; }
    public double Prize { get; init; }
    /// <summary>フリー監督の3年契約の上乗せ（issue #3638）。教員は0。</summary>
    public double ManagerContract { get; init; }

    // 出るお金
    public double Camps { get; init; }
    public double Contracts { get; init; }

    public double Income => SchoolBudget + Investment + Boosters + KoshienBonus + TitleBonus + Prize + ManagerContract;
    public double Expense => Camps + Contracts;
}
