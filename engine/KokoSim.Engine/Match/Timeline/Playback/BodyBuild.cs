namespace KokoSim.Engine.Match.Timeline.Playback;

/// <summary>
/// 選手の体つき（対決ビューの表示専用・オーナー決定 2026-12-30）。0＝細身、1＝がっしり。試合の解決は読まない＝結果に影響しない。
/// パワーのいまの値で決まるので、細身で入部した選手も、パワーが伸びるとがっしりしてくる。
/// 割合は見た目だけの値なので、足の上げ方（<see cref="Players.BatterLegLifts"/>）と同じくここに置く（YAML の係数にしない）。
/// </summary>
public static class BodyBuild
{
    /// <summary>細身とがっしりの境目のパワー[Lv]。全国の先発の野手で、がっしりが3割になる所（<c>BodyBuildTests</c> が見張る）。</summary>
    public const double Threshold = 41.0;

    /// <summary>境目の前後で少しずつ変わる幅[Lv]。1つ伸びただけで別人の体にならないように。</summary>
    public const double Ramp = 8.0;

    /// <summary>体つき（0〜1）。</summary>
    public static double Of(int power)
    {
        var t = System.Math.Clamp((power - (Threshold - Ramp)) / (2.0 * Ramp), 0.0, 1.0);
        return t * t * (3.0 - 2.0 * t);
    }
}
