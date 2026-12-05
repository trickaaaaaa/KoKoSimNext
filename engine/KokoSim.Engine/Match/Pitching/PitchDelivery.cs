using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Pitching;

/// <summary>
/// 回転を決める投げ方（issue #1975）: 投法（<see cref="Style"/>）と、投法の中心からの回転軸の癖（<see cref="SpinTiltQuirkDeg"/>）。
/// <see cref="PitchSpinModel"/> の回転の入口が受け取る。回転効率（#2054）など、投げ方で回転が変わる量はここに足す
/// （入口の引数を増やさない）。<c>default</c>＝上手投げ・癖0＝従来どおり。
/// </summary>
public readonly record struct PitchDelivery(ThrowingStyle Style, double SpinTiltQuirkDeg = 0.0)
{
    /// <summary>投手の投げ方（投法＋回転軸の癖）。</summary>
    public static PitchDelivery Of(PitcherAttributes pitcher) => new(pitcher.Style, pitcher.SpinTiltQuirkDeg);

    /// <summary>投法だけ（癖0）。</summary>
    public static implicit operator PitchDelivery(ThrowingStyle style) => new(style);
}
