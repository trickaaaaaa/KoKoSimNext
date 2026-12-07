using System;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Batting;

/// <summary>
/// 緩急（前の球との球速差）で崩れる効きと、打者の隠し能力「緩急への強さ」（issue #2047・設計書25 §4.7・2026-12-07 オーナー決定）。
/// Δ＝この球の反応球速 − 同じ打席の前の球の反応球速（打席の頭の1球は0＝前の球を打席の頭で忘れる）。効きは3つで、どれも
/// 「崩れやすさ」r＝max(0, 1 − <see cref="BattingCoefficients.SpeedChangeResiliencePerLv"/>×d) を掛ける（d＝効きの入口（打撃）を通した
/// 実効Lvの平均からのずれ・平均の打者は r＝1）:
/// <list type="bullet">
/// <item>空振り: logit に <see cref="BattingCoefficients.SpeedChangeWhiffPerKmh"/>×|Δ|×r を足す。</item>
/// <item>打球の強さ: コンタクトの質から <see cref="BattingCoefficients.SpeedChangeQualityPerKmh"/>×|Δ|×r を引く。</item>
/// <item>方向（符号付き）: タイミングのずれに <see cref="BattingCoefficients.SpeedChangeTimingPerKmh"/>×Δ×r を足す
/// （前より速い＝振り遅れ・遅い＝泳ぐ）。</item>
/// </list>
/// 平均の打者にも効く（緩急そのものの値打ち・オーナー決定）。空振りと打球の強さは基準の |Δ|（<see cref="BattingCoefficients.SpeedChangeWhiffRefKmh"/>・<see cref="BattingCoefficients.SpeedChangeQualityRefKmh"/>）
/// を引いた差で効かせる＝リーグ全体の空振り率・打球の強さは今と揃い、緩急の差だけが残る。方向は Δ＝0 で0ちょうど。乱数は使わない。
/// </summary>
public static class SpeedChange
{
    /// <summary>定義表の行（<see cref="HiddenTraitCatalog.SpeedChangeResilience"/>）。</summary>
    public static HiddenTraitDefinition Definition => HiddenTraitCatalog.SpeedChangeResilience;

    /// <summary>平均からの実効Lvのずれ d（効きの入口・不変条件#1）。平均の打者（持っていない打者を含む）は0。</summary>
    public static double EffectLv(BatterAttributes batter, AbilityEffectCoefficients effect)
    {
        var lv = (int)Math.Round(batter.Hidden.Get(Definition), MidpointRounding.AwayFromZero);
        if (lv == AbilityScale.AverageDisplay) return 0.0;
        return effect.Batting(lv) - effect.Batting(AbilityScale.AverageDisplay);
    }

    /// <summary>崩れやすさ r（平均の打者は1ちょうど・0未満にはしない）。</summary>
    public static double Susceptibility(double effectLv, BattingCoefficients c)
        => effectLv == 0.0 ? 1.0 : Math.Max(0.0, 1.0 - c.SpeedChangeResiliencePerLv * effectLv);

    /// <summary>
    /// 空振りの logit への上乗せ: 係数×(|Δ|×r − 基準)。基準（<see cref="BattingCoefficients.SpeedChangeWhiffRefKmh"/>）を
    /// 引くので、リーグ全体の空振り率は今と揃い、緩急の大きい球ほど空振りが増え・小さい球（打席の頭の1球を含む）は少し減る。
    /// </summary>
    public static double WhiffLogit(BatterAttributes batter, double speedChangeKmh, BattingCoefficients c)
        => c.SpeedChangeWhiffPerKmh == 0.0
            ? 0.0
            : c.SpeedChangeWhiffPerKmh * (Math.Abs(speedChangeKmh) * Susceptibility(EffectLv(batter, c.AbilityEffect), c) - c.SpeedChangeWhiffRefKmh);

    /// <summary>コンタクトの質への上乗せ（負＝弱くなる）: −係数×(|Δ|×r − 基準)。基準の意味は <see cref="WhiffLogit"/> と同じ。</summary>
    public static double QualityShift(BatterAttributes batter, double speedChangeKmh, BattingCoefficients c)
        => c.SpeedChangeQualityPerKmh == 0.0
            ? 0.0
            : -c.SpeedChangeQualityPerKmh * (Math.Abs(speedChangeKmh) * Susceptibility(EffectLv(batter, c.AbilityEffect), c) - c.SpeedChangeQualityRefKmh);

    /// <summary>タイミングのずれへの上乗せ（正＝振り遅れ・負＝泳ぐ）。</summary>
    public static double TimingShift(BatterAttributes batter, double speedChangeKmh, BattingCoefficients c)
        => speedChangeKmh == 0.0 || c.SpeedChangeTimingPerKmh == 0.0
            ? 0.0
            : c.SpeedChangeTimingPerKmh * speedChangeKmh * Susceptibility(EffectLv(batter, c.AbilityEffect), c);
}
