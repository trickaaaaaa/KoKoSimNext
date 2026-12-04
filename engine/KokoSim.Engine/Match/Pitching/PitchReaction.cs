using KokoSim.Engine.Players;

namespace KokoSim.Engine.Match.Pitching;

/// <summary>
/// 打者の反応に使う球速（設計書21・issue #1975）の<b>唯一の入口</b>。配球（<see cref="PitchSelection"/>）とバント
/// （<see cref="Game.BuntResolver"/>）が通る。
///
/// <para><c>(実球速 + 反応オフセット) × d0/(d0 − e)</c>。反応オフセットは効きが焼いた値
/// （<see cref="PitcherAttributes.ReactionVelocityOffsetKmh"/>）、e はエクステンションのずれ
/// （<see cref="PitcherAttributes.ExtensionOffsetM"/>・＋＝本塁へ近い）、d0 はリリース〜本塁の距離（既定 16.74m）。
/// 同じ球速でもリリースが e だけ近いと、打者が見る時間が d0/(d0−e) 倍だけ短い＝その倍だけ速く見える。</para>
///
/// <para>e＝0 のときは掛け算をしない（従来の <c>実球速 + 反応オフセット</c> と1ビットも変わらない＝指紋を守る）。
/// リリースの出所の見えにくさ（#2059・#2078）もここに足す（二重の入口を作らない）。</para>
/// </summary>
public static class PitchReaction
{
    /// <summary>既定のリリース〜本塁の距離[m]（<see cref="MoundGeometry.ReleaseToPlateDistanceM"/> の既定と同じ）。</summary>
    public static readonly double DefaultReleaseToPlateM = new MoundGeometry().ReleaseToPlateDistanceM;

    /// <summary>反応球速[km/h]。<paramref name="rawVelocityKmh"/> は球種の球速比を掛ける前の実球速。</summary>
    public static double Kmh(double rawVelocityKmh, PitcherAttributes pitcher, double releaseToPlateM)
    {
        var kmh = rawVelocityKmh + pitcher.ReactionVelocityOffsetKmh;
        var e = pitcher.ExtensionOffsetM;
        return e == 0.0 ? kmh : kmh * (releaseToPlateM / (releaseToPlateM - e));
    }

    /// <summary>既定のマウンド（16.74m）での反応球速。</summary>
    public static double Kmh(double rawVelocityKmh, PitcherAttributes pitcher)
        => Kmh(rawVelocityKmh, pitcher, DefaultReleaseToPlateM);

    /// <summary>この投手のリリース〜本塁の距離[m]（<paramref name="releaseToPlateM"/> − エクステンションのずれ）。観測用の弾道が使う。</summary>
    public static double ReleaseToPlateM(PitcherAttributes pitcher, double releaseToPlateM)
        => pitcher.ExtensionOffsetM == 0.0 ? releaseToPlateM : releaseToPlateM - pitcher.ExtensionOffsetM;
}
