using System;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Pitching;

/// <summary>
/// 緩急の幅（投手の隠し能力・issue #2063・設計書25 §4.7・2026-12-07 オーナー決定）。カーブとチェンジアップの球速比
/// （<see cref="PitchAxisCoefficients.SpeedRatio"/>）を、効きの入口（投球）を通した実効Lvのずれ d で
/// <see cref="PitchingCoefficients.SpeedSpreadRatioPerLv"/>×d だけ下げる（高い＝遅い球をより遅く投げられる）。
/// 直球比は [<see cref="PitchingCoefficients.SpeedSpreadMinRatio"/>, <see cref="PitchingCoefficients.SpeedSpreadMaxRatio"/>] で止める。
/// 実球速（表示）と反応球速の両方に同じ比を掛ける。ストレート・ほかの球種・平均の投手は今の比のまま（1ビットも変わらない）。
/// </summary>
public static class SpeedSpread
{
    /// <summary>定義表の行（<see cref="HiddenTraitCatalog.SpeedSpread"/>）。</summary>
    public static HiddenTraitDefinition Definition => HiddenTraitCatalog.SpeedSpread;

    /// <summary>効く球種（カーブ・チェンジアップ。フォークは入れない＝オーナー決定）。</summary>
    public static bool AppliesTo(PitchType type) => type is PitchType.Curve or PitchType.Changeup;

    /// <summary>この投手・この球種の球速比を動かす量が0でなければ、その比。0なら null（球種の既定の比を使う）。</summary>
    public static double? RatioOverride(PitcherAttributes pitcher, PitchType type, PitchingCoefficients pitching, AbilityEffectCoefficients effect)
    {
        if (!AppliesTo(type) || pitching.SpeedSpreadRatioPerLv == 0.0) return null;
        var lv = (int)Math.Round(pitcher.Hidden.Get(Definition), MidpointRounding.AwayFromZero);
        if (lv == AbilityScale.AverageDisplay) return null;
        var d = effect.Pitching(lv) - effect.Pitching(AbilityScale.AverageDisplay);
        if (d == 0) return null;
        return Math.Clamp(pitching.AxisFor(type).SpeedRatio - pitching.SpeedSpreadRatioPerLv * d,
            pitching.SpeedSpreadMinRatio, pitching.SpeedSpreadMaxRatio);
    }
}
