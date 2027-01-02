using System;

namespace KokoSim.Engine.Match.Fielding;

/// <summary>
/// 地面を転がる球の減速（issue #3680）。芝・土の抵抗（一定の減速 <paramref name="DecelMps2"/>）と、空気抵抗（速さの2乗に比例・
/// <paramref name="DragPerM"/> = ½ρCdA/m）を合わせた dv/dt = −(a + k·v²) の解析解。
/// 外野の転がり（<see cref="ExtraBaseResolver.RollPath"/>）の位置・速さ・止まる所・フェンスに当たる時刻が、すべてこの式を使う。
/// k=0 なら従来の等減速と完全に同じ。純関数・乱数不使用。
/// </summary>
public readonly record struct GroundRoll(double StartSpeedMps, double DecelMps2, double DragPerM)
{
    private bool NoDrag => DragPerM <= 1e-9;
    private double Omega => Math.Sqrt(DecelMps2 * DragPerM);
    private double PhaseOf(double speed) => Math.Atan(speed * Math.Sqrt(DragPerM / DecelMps2));

    /// <summary>止まるまでの秒。</summary>
    public double StopSeconds => DecelMps2 <= 0 ? 0.0 : NoDrag ? StartSpeedMps / DecelMps2 : PhaseOf(StartSpeedMps) / Omega;

    /// <summary>止まるまでに進む距離[m]。</summary>
    public double StopDistanceM => DecelMps2 <= 0 ? 0.0
        : NoDrag ? StartSpeedMps * StartSpeedMps / (2.0 * DecelMps2)
        : Math.Log(1.0 + DragPerM * StartSpeedMps * StartSpeedMps / DecelMps2) / (2.0 * DragPerM);

    /// <summary>転がり始めて <paramref name="seconds"/> 秒後までに進んだ距離[m]（止まった後は止まった所）。</summary>
    public double DistanceAt(double seconds)
    {
        var t = Math.Min(Math.Max(0.0, seconds), StopSeconds);
        if (NoDrag) return StartSpeedMps * t - 0.5 * DecelMps2 * t * t;
        var phase = PhaseOf(StartSpeedMps);
        return Math.Log(Math.Cos(phase - Omega * t) / Math.Cos(phase)) / DragPerM;
    }

    /// <summary>転がり始めて <paramref name="seconds"/> 秒後の速さ[m/s]。</summary>
    public double SpeedAt(double seconds)
    {
        var t = Math.Max(0.0, seconds);
        if (NoDrag) return Math.Max(0.0, StartSpeedMps - DecelMps2 * t);
        if (t >= StopSeconds) return 0.0;
        return Math.Sqrt(DecelMps2 / DragPerM) * Math.Tan(PhaseOf(StartSpeedMps) - Omega * t);
    }

    /// <summary><paramref name="distanceM"/> 進んだ所での速さ[m/s]（届かなければ0）。</summary>
    public double SpeedAfter(double distanceM)
    {
        if (NoDrag) return Math.Sqrt(Math.Max(0.0, StartSpeedMps * StartSpeedMps - 2.0 * DecelMps2 * distanceM));
        var floor = DecelMps2 / DragPerM;
        return Math.Sqrt(Math.Max(0.0, (StartSpeedMps * StartSpeedMps + floor) * Math.Exp(-2.0 * DragPerM * distanceM) - floor));
    }

    /// <summary><paramref name="distanceM"/> 進むのにかかる秒（届かなければ止まるまでの秒）。</summary>
    public double SecondsTo(double distanceM)
    {
        var speed = SpeedAfter(distanceM);
        return NoDrag ? (StartSpeedMps - speed) / DecelMps2 : (PhaseOf(StartSpeedMps) - PhaseOf(speed)) / Omega;
    }
}
