using KokoSim.Engine.Match.Batting;

namespace KokoSim.Engine.Match.AtBat;

/// <summary>
/// スキルによる1打席の挙動補正（設計書10）。能力値やコントロールσで表せない「行動特性・球質」だけをここに載せる。
/// 数値の補正（目慣れのミート増・荒れ球のコントロール減など）は実効能力側で適用済みで、ここには含めない。
/// 既定 <see cref="None"/> は完全無効果＝スキルなしの打席と1ビットも変わらない。
/// <para>変化球に対するミート・選球眼の補正（旧「変化球打ち」）は issue #2048 で隠し能力「変化球対応」に置き換え、
/// ここからは外した（<see cref="Batting.BatterCurveballAdjustment"/>・効きの入口を通した連続した値）。</para>
/// </summary>
public readonly record struct SkillPlayMods(
    double BearingPullFactor,   // 流し打ち（旧 広角打法）: 引っ張りバイアスの縮小倍率（<1＝どこへでも打ち返す）
    double FoulShareFactor,     // 粘り打ち: ファウル率の拡大倍率
    double StuffBonus)          // 荒れ球/火消し/立ち上がり難: 球速に依らない球威の上乗せ（負もあり）
{
    /// <summary>流し打ち・つなぎの打撃（issue #907）: 打った打球の方向・質の補正。既定＝恒等。</summary>
    public BattedBallSkillMods BattedBall { get; init; }

    public static SkillPlayMods None => new(1.0, 1.0, 0.0);

    public bool IsIdentity
        => BearingPullFactor == 1.0 && FoulShareFactor == 1.0 && StuffBonus == 0.0 && BattedBall.IsIdentity;
}
