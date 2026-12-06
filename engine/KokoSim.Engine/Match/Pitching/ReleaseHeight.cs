using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Pitching;

/// <summary>
/// リリースの高さ（投げ方の癖・issue #1975 の値・issue #2078 で結果への経路・2026-12-05 オーナー決定）。
/// 同じ所へ投げても、高いリリースの球は上から急な角度で入り、低いリリースの球は平らに入る。
/// 打者は平らに入る高めの球を振り遅れて空振りしやすく、急に入る低めの球の下を振りやすい＝
/// 高いリリースは高めの球の空振り↓・低めの球の空振り↑（低いリリースは逆）。
/// <para>読むのは癖のずれ <see cref="PitcherAttributes.ReleaseHeightOffsetM"/> だけ（投法の中心＝横手の低いリリースは読まない。
/// #1974 の校正を崩さない）。全球種。打球角度・反応球速には効かせない。乱数は引かない。ずれ0の投手は常に0＝1ビットも変わらない。</para>
/// </summary>
public static class ReleaseHeight
{
    /// <summary>
    /// リリースの高さのずれによる、本塁での入射角の変化[deg]（＋＝より上から急に入る）。同じ着弾点・同じ飛翔時間なら、
    /// 始点の高さが h 違う放物線は全行程で鉛直速度が −h/T ずれる＝入射角のずれは atan(h／リリース〜本塁の距離)。
    /// 抗力・回転があっても 1.5〜4% の差で一致することを <c>ReleaseHeightTests</c> が弾道の積分（<see cref="BallisticIntegrator"/>）と突き合わせる。
    /// 距離は球場の既定（<see cref="MoundGeometry.ReleaseToPlateDistanceM"/>）を使い、エクステンションのずれは読まない。
    /// </summary>
    public static double ApproachAngleShiftDeg(double heightOffsetM, double releaseToPlateM)
    {
        if (heightOffsetM == 0.0 || releaseToPlateM <= 0.0) return 0.0;
        return System.Math.Atan(heightOffsetM / releaseToPlateM) * 180.0 / System.Math.PI;
    }

    /// <summary>
    /// 着弾の高さ（ゾーン中心で0・上端で+1・下端で−1・ゾーンの外は ±1 で打ち切り）。投球の高さ→打球角度（#2091
    /// <see cref="ContactModel.PitchHeightLaunchShiftDeg"/>）と同じ物差し。
    /// </summary>
    public static double HeightInZone(double locationY, StrikeZone zone)
        => MathUtil.Clamp((locationY - zone.CenterY) / zone.HalfHeightM, -1.0, 1.0);

    /// <summary>
    /// 空振りの対数オッズに足す項（<see cref="ContactModel.WhiffProbability"/> の <c>releaseHeightWhiffLogit</c>）。
    /// 項＝<see cref="BattingCoefficients.ReleaseHeightWhiffPerApproachDeg"/>×(−Δ入射角)×着弾の高さ。
    /// ずれ0の投手・係数0は常に0。
    /// </summary>
    public static double WhiffLogit(double heightOffsetM, double locationY, StrikeZone zone, double releaseToPlateM,
        BattingCoefficients coeff)
    {
        if (heightOffsetM == 0.0 || coeff.ReleaseHeightWhiffPerApproachDeg == 0.0) return 0.0;
        var approach = ApproachAngleShiftDeg(heightOffsetM, releaseToPlateM);
        return coeff.ReleaseHeightWhiffPerApproachDeg * -approach * HeightInZone(locationY, zone);
    }
}
