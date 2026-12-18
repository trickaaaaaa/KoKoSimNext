using System;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;

namespace KokoSim.Engine.Match.Game;

/// <summary>
/// バント処理1件の観測（計測専用・issue #2304）。処理した野手・絵の走り出し（実際の守備位置）から処理点までの距離・
/// その距離を走るのに使える秒（到達時刻−反応−役割の遅れ）・野手の走力。
/// </summary>
internal readonly record struct BuntFieldingSample(FieldPosition Position, double DrawnDistanceM, double RunSeconds, double SprintSpeedMps)
{
    /// <summary>絵の上で走る速さ[m/s]（使える秒が0以下なら無限大）。</summary>
    public double DrawnSpeedMps => RunSeconds > 1e-6 ? DrawnDistanceM / RunSeconds : double.PositiveInfinity;
}

/// <summary>
/// バントの到達レースの観測口（issue #2304・Balance CLI の <c>bunt-fielders</c> 専用）。既定は null＝何もしない。
/// 乱数を引かず結果も変えない。並列の試合から呼ばれるので受け側はスレッド安全に。
/// </summary>
internal static class BuntFieldingProbe
{
    // AsyncLocal＝設定した呼び出しの流れにだけ届く（HomeThrowProbe と同じ・issue #2368）。
    private static readonly System.Threading.AsyncLocal<Action<BuntFieldingSample>?> _sink = new();

    internal static Action<BuntFieldingSample>? Sink
    {
        get => _sink.Value;
        set => _sink.Value = value;
    }

    internal static void Observe(FieldPosition position, Vector3D drawnStart, Vector3D fieldedPoint, double runSeconds, double sprintSpeedMps)
    {
        if (Sink is not { } sink) return;
        sink(new BuntFieldingSample(position, (fieldedPoint - drawnStart).Length, runSeconds, sprintSpeedMps));
    }
}
