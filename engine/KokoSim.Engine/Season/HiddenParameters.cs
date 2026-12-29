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
    /// 才能上限のランクを「うまく育てばどのくらいの選手か」の言葉にする（issue #3465）。転校はできないので、どこの学校で
    /// 通用するかでは言わない。他校の3年生の中で何番目くらいかを数えて決めた（<c>PotentialWordsTests</c> が、ずれたら落ちる）。
    /// 「地区」は県内の地区予選と複数県の地区大会の両方を指すので使わない。
    /// </summary>
    public static string PotentialName(Tier tier) => tier switch
    {
        Tier.S => "世代を代表する選手",
        Tier.A => "全国を代表する選手",
        Tier.B => "県を代表する選手",
        Tier.C => "県で名の知れた選手",
        Tier.D => "地元で評判の選手",
        Tier.E => "平均的な選手",
        _ => "控えの選手",
    };

    /// <summary>気づきの通知で言う文（名前の後に続ける・断定しない）。欄の言葉をそのまま含む。</summary>
    public static string PotentialSentence(Tier tier) => tier switch
    {
        >= Tier.D => "うまく育てば、" + PotentialName(tier) + "になれるかもしれない。",
        Tier.E => "うまく育てば、" + PotentialName(tier) + "にはなれるかもしれない。",
        _ => "うまく育っても、" + PotentialName(tier) + "どまりかもしれない。",
    };

    /// <summary>
    /// 投手センス（表示Lv）を5段の言葉にする（オーナー決定 2026-12-29）。全員が同じ分布（物理Lvで平均30・σ10）なので、
    /// 真ん中の約4割を「普通」にして1σごとに左右対称に切る。能力と同じランク（A〜G）では、上位1割の選手でも F に見えていた。
    /// </summary>
    public static string PitcherSenseName(int display) => Players.AbilityScale.Phys(display) switch
    {
        >= 45 => "すごく高い",
        >= 35 => "高い",
        >= 25 => "普通",
        >= 15 => "低い",
        _ => "すごく低い",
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
