namespace KokoSim.Engine.Players;

/// <summary>
/// 怪我の起きやすさの倍率（怪我耐性＋体質スキル。設計書03 §3.5）の単一ソース。
/// 週次（Season.InjuryModel）と試合中（Match.Game.MatchInjuryModel）が同じ式を呼ぶ。
/// 係数の型が違う（InjuryCoefficients／MatchInjuryCoefficients）ので、傾きは数値で受け取る。
/// </summary>
public static class InjuryOccurrence
{
    public static double Multiplier(
        double injuryResistance, SkillSet skills, double resistanceSlope, SkillCoefficients? skillCoeff)
    {
        var m = Math.Max(0.1, 1.0 - (injuryResistance - 50) * resistanceSlope);
        if (skillCoeff is not null)
        {
            if (skills.Has(Skill.Durable)) m *= skillCoeff.DurableInjuryFactor;
            if (skills.Has(Skill.InjuryProne)) m *= skillCoeff.InjuryProneInjuryFactor;
        }
        return m;
    }
}
