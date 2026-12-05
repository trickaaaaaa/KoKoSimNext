using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Pitching;

/// <summary>
/// 腕の振り（隠し能力・issue #2062・設計書25 §4.7）。高いほど打者が変化球に気づくのが遅い＝変化球のときだけ、
/// ボール球を振る（<see cref="Batting.BatterDecision.SwingProbability"/>）・空振り（<see cref="Batting.ContactModel.WhiffProbability"/>）が増える。
/// 変化量（弾道）は変えない。値は定義表の行 <see cref="HiddenTraitCatalog.PitcherArmDeception"/>（表示Lv）。
/// </summary>
public static class ArmDeception
{
    /// <summary>定義表の行（<see cref="HiddenTraitCatalog.PitcherArmDeception"/>）。</summary>
    public static HiddenTraitDefinition Definition => HiddenTraitCatalog.PitcherArmDeception;

    /// <summary>
    /// 効く球種か。分析の切り口 G16（対変化球）と同じ定義 <see cref="PitchSlot.IsBreaking"/> を読む＝ストレート以外の8球種
    /// （ツーシームを含む）。主指標（PC7@G16・PC3@G16）と効きの対象がずれない。
    /// </summary>
    public static bool AppliesTo(PitchType type) => PitchSlot.IsBreaking(type);

    /// <summary>
    /// この球の腕の振りの、平均からの実効Lvのずれ（<see cref="PitchPlan.ArmDeceptionLv"/>）。効きの入口
    /// <see cref="AbilityEffectCoefficients.Pitching(int)"/> を通す（不変条件#1）＝<c>effect(Lv) − effect(平均)</c>。
    /// 平均の投手（持っていない投手を含む）とストレートは0。
    /// </summary>
    public static double EffectLv(PitcherAttributes pitcher, PitchType type, AbilityEffectCoefficients effect)
    {
        if (!AppliesTo(type)) return 0.0;
        var lv = (int)System.Math.Round(pitcher.Hidden.Get(Definition));
        if (lv == AbilityScale.AverageDisplay) return 0.0;
        return effect.Pitching(lv) - effect.Pitching(AbilityScale.AverageDisplay);
    }
}
