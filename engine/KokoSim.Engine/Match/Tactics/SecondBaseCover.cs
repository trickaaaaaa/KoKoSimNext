using System;
using System.Collections.Generic;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;

namespace KokoSim.Engine.Match.Tactics;

/// <summary>
/// 一塁走者がスタートした球で、二塁のカバーに入る二遊間の1人（issue #3628・設計書09 §2.1）。エンドランと二盗で同じ決め方をする。
/// 打った瞬間にはもう二塁へ動いているので、逆を突いたゴロは抜けやすく、二塁寄りのゴロは捕られやすい。得も損も、位置と勢いから出る
/// （確率の上乗せはしない・不変条件#1）。
/// </summary>
public static class SecondBaseCover
{
    /// <summary>カバーに入る野手（オーナー決定 2027-01-01）: 右打者なら二塁手、左打者なら遊撃手＝打球の飛びにくい側。</summary>
    public static FieldPosition CovererFor(bool batterLeft) => batterLeft ? FieldPosition.Shortstop : FieldPosition.SecondBase;

    /// <summary>
    /// 打った瞬間の守備位置。カバーの野手を、打つ <see cref="TacticsCoefficients.SecondBaseCoverLeadSeconds"/> 秒前から二塁へ走らせた所に置き、
    /// その時の勢い（<see cref="Fielder.Drift"/>）を持たせる。ほかの8人は変えない。
    /// </summary>
    public static IReadOnlyList<Fielder> AtContact(
        IReadOnlyList<Fielder> fielders, bool batterLeft, TacticsCoefficients c, FieldingCoefficients fielding)
    {
        if (c.SecondBaseCoverLeadSeconds <= 0.0) return fielders;
        var coverer = CovererFor(batterLeft);
        var list = new List<Fielder>(fielders.Count);
        foreach (var f in fielders) list.Add(f.Position == coverer ? Moved(f, c.SecondBaseCoverLeadSeconds, fielding.InfielderAccelMps2) : f);
        return list;
    }

    private static Fielder Moved(Fielder f, double seconds, double accel)
    {
        var left = SecondBaseCoverDrift.DistanceToSpotM(f.Location);
        if (left <= 1e-6) return f;
        var vmax = f.Attributes.SprintSpeedMps;
        var ramp = accel > 0.0 ? vmax / accel : 0.0;
        var speed = accel > 0.0 ? Math.Min(vmax, accel * seconds) : vmax;
        var run = seconds <= ramp ? 0.5 * accel * seconds * seconds : 0.5 * vmax * ramp + vmax * (seconds - ramp);
        double dx = SecondBaseCoverDrift.SecondBase.X - f.Location.X, dz = SecondBaseCoverDrift.SecondBase.Z - f.Location.Z;
        var dist = Math.Sqrt(dx * dx + dz * dz);
        var arrived = run >= left;
        var moved = Math.Min(run, left);
        return f with
        {
            Location = new Vector3D(f.Location.X + dx / dist * moved, f.Location.Y, f.Location.Z + dz / dist * moved),
            Drift = arrived ? default : new Vector3D(dx / dist * speed, 0, dz / dist * speed),
        };
    }
}
