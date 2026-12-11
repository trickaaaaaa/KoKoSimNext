using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Batting;

/// <summary>
/// 左右対応（隠し能力・issue #2050・設計書25 §4.7・2026-12-10 オーナー決定）。投手の投げ手が打者の打席側と同じ球（右打者に右投手・
/// 左打者に左投手）だけ、<see cref="HiddenTraitCatalog.BatterSameSidePitcher"/> の値をそのままコンタクトの質（品質）に足す
/// （<see cref="ContactModel.Resolve"/>）。<b>打球の強さだけ</b>に効き、空振り・スイング判断には効かせない（#2049 と同じ方針）。
/// スイッチヒッターは解決済みの打席側（投手の逆）で判定する＝常に反対側で0。反対側の投手と平均（0）の打者は0。乱数は引かない。
/// </summary>
public static class SameSidePitcher
{
    /// <summary>打者の打席側（スイッチは <see cref="HandednessExtensions.EffectiveBats"/> で解決）が投手の投げ手と同じか。</summary>
    public static bool IsSameSide(Handedness bats, Handedness pitcherThrows)
        => bats.EffectiveBats(pitcherThrows) == pitcherThrows;

    /// <summary>この球で品質に足す量。同じ側の投手なら値そのもの・反対側なら0（今と1ビットも同じ）。</summary>
    public static double QualityShift(BatterAttributes batter, Handedness pitcherThrows)
        => IsSameSide(batter.Bats, pitcherThrows) ? batter.Hidden.Get(HiddenTraitCatalog.BatterSameSidePitcher) : 0.0;
}
