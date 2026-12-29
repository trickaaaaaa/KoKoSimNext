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

    /// <summary>故障耐性（0〜100）を3段の言葉にする。</summary>
    public static string InjuryResistanceName(double value) => value >= 65 ? "強い" : value >= 40 ? "普通" : "弱い";
}
