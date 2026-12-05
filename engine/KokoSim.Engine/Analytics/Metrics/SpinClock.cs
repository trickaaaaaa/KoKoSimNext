using System;
using System.Globalization;
using KokoSim.Engine.Core;

namespace KokoSim.Engine.Analytics.Metrics;

/// <summary>
/// 回転の向き（E3 Spin Direction・issue #1975）の時計表記。<b>換算はここだけ</b>。
///
/// <para>向きは Statcast の spin axis と同じく<b>投手の後ろから見た</b>もの（純粋なバックスピン＝12:00、
/// 1時間＝30°、時計回り）。右投手のストレートは投げ腕の側（三塁側＝投手から見て右）へ伸びるので 12:00 より時計回り（1:00 前後）、
/// 左投手は鏡像で 12:00 より反時計回り（11:00 前後）になる。中身は「回転が球を押す向き」（マグヌス力の向き）。</para>
///
/// <para>角度は 12:00 から時計回りの度数を −180〜180 に収めた値で持つ（12:00 をまたいで平均しても壊れない）。</para>
/// </summary>
public static class SpinClock
{
    /// <summary>
    /// 物理層の回転ベクトル[rad/s]（投げ手の反転 <see cref="Match.Pitching.PitchSpinModel.ForThrower"/> を通した後）→
    /// 投手の後ろから見た向き[deg]（12:00 から時計回り・−180〜180）。回転0は 0（12:00）。
    /// <para>球は +Z（本塁）へ進む＝回転が押す向きは ω×ẑ＝(ωy, −ωx)。投手は +Z を向いて立つので右手は −X（三塁側）。</para>
    /// </summary>
    public static double FromSpin(Vector3D spin)
    {
        double right = -spin.Y, up = -spin.X;
        if (Math.Abs(right) < 1e-12 && Math.Abs(up) < 1e-12) return 0.0;
        return Math.Atan2(right, up) * 180.0 / Math.PI;
    }

    /// <summary>12:00 から時計回りの角度[deg] → 「h:mm」（1分＝0.5°・分で四捨五入。0時は 12 と書く）。</summary>
    public static string Text(double clockDeg)
    {
        var minutes = (long)Math.Round(clockDeg * 2.0, MidpointRounding.AwayFromZero);
        minutes = ((minutes % 720) + 720) % 720;
        var h = minutes / 60;
        return (h == 0 ? 12 : h).ToString(CultureInfo.InvariantCulture) + ":" + (minutes % 60).ToString("00", CultureInfo.InvariantCulture);
    }
}
