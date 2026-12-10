using System;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Batting;

/// <summary>
/// 変化球対応（隠し能力・issue #2048・設計書25 §4.7・2026-12-09 オーナー決定「案A」）。高いほど変化球の変化量に
/// 付いていける＝変化球のときだけ、ボール球を振る（<see cref="BatterDecision.SwingProbability"/>）・空振り
/// （<see cref="ContactModel.WhiffProbability"/>）が減る。変化量（弾道）は変えない。投手の「腕の振り」
/// （<see cref="Pitching.ArmDeception"/>・#2062）と対＝効き先は同じ2経路で符号だけ逆。特殊能力「変化球打ち」を置き換えた。
/// 値は定義表の行 <see cref="HiddenTraitCatalog.BatterCurveballAdjustment"/>（表示Lv）。実戦の出場とシート打撃で少しだけ伸びる。
/// </summary>
public static class BatterCurveballAdjustment
{
    /// <summary>定義表の行（<see cref="HiddenTraitCatalog.BatterCurveballAdjustment"/>）。</summary>
    public static HiddenTraitDefinition Definition => HiddenTraitCatalog.BatterCurveballAdjustment;

    /// <summary>
    /// 効く球種か。分析の切り口 G16（対変化球）・腕の振り（#2062）と同じ定義 <see cref="PitchSlot.IsBreaking"/> を読む＝
    /// ストレート以外の8球種（ツーシームを含む）。主指標（PC7@G16・PC3@G16・C7@G16・C3@G16）と効きの対象がずれない。
    /// </summary>
    public static bool AppliesTo(PitchType type) => PitchSlot.IsBreaking(type);

    /// <summary>
    /// この球の変化球対応の、平均からの実効Lvのずれ。効きの入口 <see cref="AbilityEffectCoefficients.Batting(int)"/> を
    /// 通す（不変条件#1）＝<c>effect(Lv) − effect(平均)</c>。平均の打者（持っていない打者を含む）とストレートは0。
    /// 縦横の得手（<see cref="HiddenTraitCatalog.BatterVerticalBreaking"/>・#2051）は縦の球に＋値・横の球に−値で Lv に足してから通す（1〜99で打ち切り）。
    /// </summary>
    public static double EffectLv(BatterAttributes batter, PitchType type, AbilityEffectCoefficients effect)
    {
        if (!AppliesTo(type)) return 0.0;
        var lv = (int)Math.Round(batter.Hidden.Get(Definition) + VerticalBreakingShiftLv(batter, type), MidpointRounding.AwayFromZero);
        lv = Math.Clamp(lv, 1, 99);
        if (lv == AbilityScale.AverageDisplay) return 0.0;
        return effect.Batting(lv) - effect.Batting(AbilityScale.AverageDisplay);
    }

    /// <summary>
    /// 縦横の得手（#2051）がこの球の Lv に足す量。縦の球は＋値・横の球は−値・ストレートと値0の打者は0（今と1ビットも同じ）。
    /// </summary>
    public static double VerticalBreakingShiftLv(BatterAttributes batter, PitchType type)
    {
        var v = batter.Hidden.Get(HiddenTraitCatalog.BatterVerticalBreaking);
        if (v == 0.0) return 0.0;
        return PitchSlot.GroupOf(type) switch { PitchGroup.Vertical => v, PitchGroup.Horizontal => -v, _ => 0.0 };
    }
}
