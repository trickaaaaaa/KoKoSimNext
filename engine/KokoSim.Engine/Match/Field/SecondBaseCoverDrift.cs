using System;
using KokoSim.Engine.Core;

namespace KokoSim.Engine.Match.Field;

/// <summary>二塁カバーへ動いている野手の、時刻ごとの位置と勢い（issue #3628）。判定と絵が同じ式を読む。純関数。</summary>
public static class SecondBaseCoverDrift
{
    /// <summary>二塁のカバーで止まる所（ベースからの距離[m]）。ベースの上には立たない。</summary>
    public const double StandoffM = 0.6;

    /// <summary>二塁ベースの座標（塁間は全球場共通）。</summary>
    public static readonly Vector3D SecondBase = new(0, 0, FieldGeometry.StandardBaseDistanceM * Math.Sqrt(2.0));

    /// <summary>打ってから <paramref name="seconds"/> 秒、今の勢いのまま流れた後の位置と勢い。カバーの位置に着いたら、そこで止まる。</summary>
    public static (Vector3D Location, Vector3D Drift) After(Fielder f, double seconds)
    {
        var speed = Math.Sqrt(f.Drift.X * f.Drift.X + f.Drift.Z * f.Drift.Z);
        if (speed <= 0.0 || seconds <= 0.0) return (f.Location, f.Drift);
        var left = DistanceToSpotM(f.Location);
        var run = speed * seconds;
        if (run < left) return (new Vector3D(f.Location.X + f.Drift.X * seconds, f.Location.Y, f.Location.Z + f.Drift.Z * seconds), f.Drift);
        var k = left / speed;
        return (new Vector3D(f.Location.X + f.Drift.X * k, f.Location.Y, f.Location.Z + f.Drift.Z * k), default);
    }

    /// <summary>カバーの位置までの残り[m]。</summary>
    public static double DistanceToSpotM(Vector3D from)
    {
        var dx = SecondBase.X - from.X;
        var dz = SecondBase.Z - from.Z;
        return Math.Max(0.0, Math.Sqrt(dx * dx + dz * dz) - StandoffM);
    }
}
