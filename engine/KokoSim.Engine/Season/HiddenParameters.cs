using KokoSim.Engine.Nation;

namespace KokoSim.Engine.Season;

/// <summary>
/// 隠しパラメータの見せ方の単一ソース（issue #3455）。スカウトの下見と選手画面が同じ言葉で出す。
/// 数値は見せない（ランク1文字と3段の言葉だけ）。成長タイプの言葉は <see cref="GrowthTypeNames"/>、性格は
/// <see cref="Players.Personalities"/> が持つ。
/// </summary>
public static class HiddenParameters
{
    /// <summary>才能上限。能力ごとに違うので、全能力の平均を1つのランクに畳む。</summary>
    public static Tier Potential(DevelopingPlayer p)
    {
        var sum = 0.0;
        foreach (var k in AbilityKinds.All) sum += p.Cap(k);
        return Tiers.FromStrength(sum / AbilityKinds.All.Length);
    }

    /// <summary>故障耐性（0〜100）を3段に分ける。</summary>
    public static InjuryResistanceLevel InjuryResistanceOf(double value)
        => value >= 65 ? InjuryResistanceLevel.Strong : value >= 40 ? InjuryResistanceLevel.Normal : InjuryResistanceLevel.Weak;

    /// <summary>故障耐性の段の言葉。</summary>
    public static string InjuryResistanceName(InjuryResistanceLevel level) => level switch
    {
        InjuryResistanceLevel.Strong => "強い",
        InjuryResistanceLevel.Weak => "弱い",
        _ => "普通",
    };

    /// <summary>故障耐性（0〜100）を3段の言葉にする。</summary>
    public static string InjuryResistanceName(double value) => InjuryResistanceName(InjuryResistanceOf(value));
}

/// <summary>故障耐性の見せ方の段（値そのものは見せない）。</summary>
public enum InjuryResistanceLevel { Weak, Normal, Strong }
