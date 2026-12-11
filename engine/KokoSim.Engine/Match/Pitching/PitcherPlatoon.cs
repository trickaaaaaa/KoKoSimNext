using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Pitching;

/// <summary>
/// 左右の得意・苦手（投手・隠し能力・issue #2073・設計書25 §4.7・2026-12-09 オーナー決定）。打者の打席側（スイッチは解決済みの側）が
/// 投手の投げ手と同じ球だけ、<see cref="HiddenTraitCatalog.PitcherPlatoon"/> の値を空振りの対数オッズに足す
/// （<see cref="ContactModel.WhiffProbability"/>・係数 <see cref="BattingCoefficients.PitcherPlatoonWhiffPerLevel"/>）。
/// 高いほど同じ側の打者から空振りを取る。反対側の打者・平均の投手は0（今と1ビットも同じ）。乱数は引かない。
///
/// <para>「同じ側か」は打者側の左右対応（#2050）と同じ <see cref="SameSidePitcher.IsSameSide"/> を読む。横手の見慣れなさ
/// （<see cref="BattingCoefficients.SidearmSameSideWhiffBonus"/>・投法で決まる平均の上乗せ）もこの判定で開く。こちらは平均0の個人差なので、
/// 平均の横手投手はこれまでどおり横手の分だけ＝平均を二重に数えない（足し算）。</para>
/// </summary>
public static class PitcherPlatoon
{
    /// <summary>定義表の行（<see cref="HiddenTraitCatalog.PitcherPlatoon"/>）。</summary>
    public static HiddenTraitDefinition Definition => HiddenTraitCatalog.PitcherPlatoon;

    /// <summary>
    /// この打席の左右の得意・苦手の、平均からの実効Lvのずれ。効きの入口 <see cref="AbilityEffectCoefficients.Pitching(int)"/> を通す
    /// （不変条件#1）＝<c>effect(Lv) − effect(平均)</c>。打者の打席側が投げ手と同じときだけ。反対側の打者・平均の投手
    /// （持っていない投手を含む）は0。
    /// </summary>
    public static double EffectLv(PitcherAttributes pitcher, Handedness batterBats, Handedness pitcherThrows, AbilityEffectCoefficients effect)
    {
        if (!SameSidePitcher.IsSameSide(batterBats, pitcherThrows)) return 0.0;
        var lv = (int)System.Math.Round(pitcher.Hidden.Get(Definition));
        if (lv == AbilityScale.AverageDisplay) return 0.0;
        return effect.Pitching(lv) - effect.Pitching(AbilityScale.AverageDisplay);
    }
}
