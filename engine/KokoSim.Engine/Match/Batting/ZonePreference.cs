using System;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Batting;

/// <summary>
/// コースの得意（隠し能力・issue #2049・設計書25 §4.7・2026-12-09 オーナー決定）。内外（<see cref="HiddenTraitCatalog.BatterZoneSide"/>）と
/// 高低（<see cref="HiddenTraitCatalog.BatterZoneHeight"/>）の2軸で、得意なコースの球ほど強く打ち返す＝コンタクトの質（品質）に足す
/// （<see cref="ContactModel.Resolve"/>）。<b>打球の強さだけ</b>に効き、空振り・スイング判断には効かせない（読めないため・オーナー決定）。
/// 値は品質への加算の大きさ（物理量・平均0）で、到達位置の比（−1〜＋1）を掛ける＝真ん中の球と平均の打者は0。乱数は引かない。
/// </summary>
public static class ZonePreference
{
    /// <summary>
    /// 横の比。打者の内角側（<see cref="HandednessExtensions.InsideSign"/>）の縁で＋1・外角側の縁で−1・ゾーンの外は±1で打ち切り。
    /// 分析の切り口 G19（内角／外角）と同じ向き。
    /// </summary>
    public static double SideRatio(double locationX, StrikeZone zone, Handedness bats)
        => MathUtil.Clamp(bats.InsideSign() * locationX / zone.HalfWidthM, -1.0, 1.0);

    /// <summary>縦の比。ゾーンの上端で＋1・下端で−1・外は±1で打ち切り（<see cref="ContactModel.PitchHeightLaunchShiftDeg"/> と同じ物差し）。</summary>
    public static double HeightRatio(double locationY, StrikeZone zone)
        => MathUtil.Clamp((locationY - zone.CenterY) / zone.HalfHeightM, -1.0, 1.0);

    /// <summary>この球のコースで品質に足す量。内外×横の比＋高低×縦の比。どちらも0の打者は0（今と1ビットも同じ）。</summary>
    public static double QualityShift(BatterAttributes batter, double locationX, double locationY, StrikeZone zone)
    {
        var side = batter.Hidden.Get(HiddenTraitCatalog.BatterZoneSide);
        var height = batter.Hidden.Get(HiddenTraitCatalog.BatterZoneHeight);
        if (side == 0.0 && height == 0.0) return 0.0;
        return side * SideRatio(locationX, zone, batter.Bats) + height * HeightRatio(locationY, zone);
    }
}
