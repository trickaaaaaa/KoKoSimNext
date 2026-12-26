using KokoSim.Config;
using KokoSim.Engine.Season;

namespace KokoSim.Balance;

/// <summary>
/// 係数の束（<see cref="CoefficientsBundle"/>）から <see cref="SeasonContext"/> を作る入口（issue #3092）。
/// コマンドごとに写す項目を手で並べると足りなくなる（Growth・Injury・Form・Skills・SkillAcquisition が落ちていた）ので、
/// 同じ型の係数はここで全部写す。<c>BalanceContextsCarryCoefficientsTests</c> が写し漏れを見張る。
/// </summary>
public static class SeasonContexts
{
    public static SeasonContext FromBundle(CoefficientsBundle b) => new()
    {
        Training = b.Training,
        Roster = b.Roster,
        Form = b.Form,
        Skills = b.Skills,
        Personalities = b.Personalities,
        Injury = b.Injury,
        Growth = b.Growth,
        SkillAcquisition = b.SkillAcquisition,
        FacilityCatalog = b.Facilities,
    };

    public static SeasonContext Build(string? coefficientsPath)
        => coefficientsPath is null ? new SeasonContext() : FromBundle(CoefficientsLoader.LoadFromFile(coefficientsPath));
}
