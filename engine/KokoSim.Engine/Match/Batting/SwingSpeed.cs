using System;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Batting;

/// <summary>
/// スイングスピード（打者の隠し能力・issue #2044・設計書25 §4.7・2026-12-07 オーナー決定）。値は定義表の行
/// <see cref="HiddenTraitCatalog.SwingSpeed"/>（表示Lv・平均50）。効きは2つで、どちらも効きの入口（打撃）を通した実効Lvの差 d で掛ける:
/// <list type="bullet">
/// <item>A（打球初速）: 満初速のパワーの項に倍率 m＝1＋<see cref="BattingCoefficients.SwingSpeedExitPerLv"/>×d（<see cref="ContactModel.MaxExitVelocityKmh(double, BattingCoefficients, double)"/>）。</item>
/// <item>B（速い球に差し込まれない）: 反応球速が <see cref="BattingCoefficients.SwingSpeedFastRefKmh"/> を超える球だけ、コンタクトの質に
/// <see cref="BattingCoefficients.SwingSpeedFastQualityPerLvKmh"/>×d×(反応球速−基準) を足す（<see cref="ContactModel.Resolve"/>）。
/// パワーは球速によらず初速を上げるので、球速帯で切った打球初速の差（B13@G17.Fast と G17.Slow）で見分けられる。
/// 当初案の「振り遅れ（タイミングのズレ）の傾きを緩める」は、ズレが打球方向にしか効かず速い球の Pull% が 20→80 で +0.1 ポイントしか動かなかったので、
/// オーナー決定（2026-12-07）でこの形にした。</item>
/// </list>
/// d＝0（平均・持っていない打者）はどちらも掛けない＝今と1ビットも変わらない。乱数は使わない。
/// </summary>
public static class SwingSpeed
{
    /// <summary>定義表の行（<see cref="HiddenTraitCatalog.SwingSpeed"/>）。</summary>
    public static HiddenTraitDefinition Definition => HiddenTraitCatalog.SwingSpeed;

    /// <summary>
    /// 平均からの実効Lvのずれ d＝<c>effect.Batting(Lv) − effect.Batting(平均)</c>（効きの入口・不変条件#1）。平均の打者（持っていない打者を含む）は0。
    /// </summary>
    public static double EffectLv(BatterAttributes batter, AbilityEffectCoefficients effect)
    {
        var lv = (int)Math.Round(batter.Hidden.Get(Definition), MidpointRounding.AwayFromZero);
        if (lv == AbilityScale.AverageDisplay) return 0.0;
        return effect.Batting(lv) - effect.Batting(AbilityScale.AverageDisplay);
    }

    /// <summary>効き先A: 満初速のパワーの項に掛ける倍率（d＝0 は 1.0 ちょうど）。</summary>
    public static double ExitMultiplier(double effectLv, BattingCoefficients c)
        => effectLv == 0.0 ? 1.0 : 1.0 + c.SwingSpeedExitPerLv * effectLv;

    /// <summary>効き先B: 速い球のコンタクトの質の上乗せ（d＝0・基準以下の球は0ちょうど）。</summary>
    public static double FastBallQualityShift(double effectLv, double reactionKmh, BattingCoefficients c)
    {
        if (effectLv == 0.0) return 0.0;
        var over = reactionKmh - c.SwingSpeedFastRefKmh;
        return over <= 0.0 ? 0.0 : c.SwingSpeedFastQualityPerLvKmh * effectLv * over;
    }
}
