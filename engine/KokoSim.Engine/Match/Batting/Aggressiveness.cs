using System;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Batting;

/// <summary>
/// 積極性（打者の隠し能力・issue #2046・設計書25 §4.7・2026-12-07 オーナー決定）。値は定義表の行
/// <see cref="HiddenTraitCatalog.Aggressiveness"/>（表示Lv・平均50）。高い＝ストライクを早く振る。効きは2つで、どちらも
/// ゾーン内・2ストライク前の球だけ（ボール球を振る率は選球眼の担当・追い込まれたら誰でも当てに行く）。効きの入口（打撃）を通した
/// 実効Lvの差 d で掛ける:
/// <list type="bullet">
/// <item>A（ゾーン内のスイング）: 0〜1ストライクのゾーン内のスイング確率に <see cref="BattingCoefficients.AggressivenessZoneSwingPerLv"/>×d を足す。</item>
/// <item>B（初球の様子見）: 初球（0-0）のゾーン内の様子見の倍率 <see cref="BattingCoefficients.FirstPitchSwingFactor"/> に
/// <see cref="BattingCoefficients.AggressivenessFirstPitchFactorPerLv"/>×d を足す（0〜1で止める）。</item>
/// </list>
/// 特殊能力「初球から振る」を置き換えた（設計書10）。d＝0（平均・持っていない打者）はどちらも掛けない＝今と1ビットも変わらない。乱数は使わない。
/// </summary>
public static class Aggressiveness
{
    /// <summary>定義表の行（<see cref="HiddenTraitCatalog.Aggressiveness"/>）。</summary>
    public static HiddenTraitDefinition Definition => HiddenTraitCatalog.Aggressiveness;

    /// <summary>
    /// 平均からの実効Lvのずれ d＝<c>effect.Batting(Lv) − effect.Batting(平均)</c>（効きの入口・不変条件#1）。平均の打者（持っていない打者を含む）は0。
    /// </summary>
    public static double EffectLv(BatterAttributes batter, AbilityEffectCoefficients effect)
    {
        var lv = (int)Math.Round(batter.Hidden.Get(Definition), MidpointRounding.AwayFromZero);
        if (lv == AbilityScale.AverageDisplay) return 0.0;
        return effect.Batting(lv) - effect.Batting(AbilityScale.AverageDisplay);
    }

    /// <summary>効き先A: 0〜1ストライクのゾーン内のスイング確率への上乗せ（d＝0 は0ちょうど）。</summary>
    public static double ZoneSwingShift(double effectLv, BattingCoefficients c)
        => effectLv == 0.0 ? 0.0 : c.AggressivenessZoneSwingPerLv * effectLv;

    /// <summary>効き先B: 初球のゾーン内の様子見の倍率（d＝0 は <see cref="BattingCoefficients.FirstPitchSwingFactor"/> ちょうど）。</summary>
    public static double FirstPitchFactor(double effectLv, BattingCoefficients c)
        => effectLv == 0.0
            ? c.FirstPitchSwingFactor
            : Math.Clamp(c.FirstPitchSwingFactor + c.AggressivenessFirstPitchFactorPerLv * effectLv, 0.0, 1.0);
}
