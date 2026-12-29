using KokoSim.Engine.Nation;

namespace KokoSim.Engine.Season;

/// <summary>
/// 隠しパラメータの見せ方の単一ソース（issue #3455）。スカウトの下見と選手画面が同じ言葉で出す。
/// 数値もランク1文字も見せず、どのくらいの選手かが分かる言葉にする（issue #3465）。成長タイプの言葉は <see cref="GrowthTypeNames"/>、性格は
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

    /// <summary>画面での才能上限の呼び名（「才能上限」は聞き慣れない言葉なので画面に出さない・issue #3465）。</summary>
    public const string PotentialLabel = "将来性";

    /// <summary>
    /// 才能上限のランクを「うまく育てば、どんな学校でどのくらいの選手か」の言葉にする（issue #3465）。
    /// 他校の3年生の全能力の平均と突き合わせて決めた（<c>PotentialWordsTests</c> が、ずれたら落ちる）。
    /// </summary>
    public static string PotentialName(Tier tier) => tier switch
    {
        Tier.S => "全国屈指の選手",
        Tier.A => "全国の強豪で主力",
        Tier.B => DisplayNames.Current.Koshien + "出場校で主力",
        Tier.C => "県の強豪で主力",
        Tier.D => "中堅校で中心選手",
        Tier.E => "中堅校でレギュラー",
        _ => "中堅校で控え",
    };

    /// <summary>気づきの通知で言う文（名前の後に続ける・断定しない）。欄の言葉をそのまま含む。</summary>
    public static string PotentialSentence(Tier tier) => tier switch
    {
        >= Tier.E => "うまく育てば、" + PotentialName(tier) + "になれるかもしれない。",
        _ => "うまく育っても、" + PotentialName(tier) + "くらいかもしれない。",
    };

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
