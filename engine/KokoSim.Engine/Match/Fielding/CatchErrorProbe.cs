using System;
using KokoSim.Engine.Match.Field;

namespace KokoSim.Engine.Match.Fielding;

/// <summary>内野ゴロの捕球1件の観測（計測専用・issue #2286）。</summary>
internal readonly record struct CatchErrorSample(FieldPosition Position, double LateralM, double MoveM, double BallSpeedMps, bool CatchError);

/// <summary>
/// 内野ゴロの捕球の観測口（issue #2286・Balance CLI の <c>catch-error-range</c> 専用）。既定は null＝何もしない。
/// 送球が間に合う内野ゴロの捕球ロールの直後に呼ばれ、乱数を引かず結果も変えない。並列の試合から呼ばれるので受け側はスレッド安全に。
/// </summary>
internal static class CatchErrorProbe
{
    // AsyncLocal＝設定した呼び出しの流れにだけ届く（HomeThrowProbe と同じ。同じ時間に別のテストが回す試合の観測は混ざらない・issue #2368）。
    private static readonly System.Threading.AsyncLocal<Action<CatchErrorSample>?> _sink = new();

    internal static Action<CatchErrorSample>? Sink
    {
        get => _sink.Value;
        set => _sink.Value = value;
    }

    internal static void Observe(FieldPosition position, double lateralM, double moveM, double ballSpeedMps, bool catchError)
        => Sink?.Invoke(new CatchErrorSample(position, lateralM, moveM, ballSpeedMps, catchError));
}
