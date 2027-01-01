using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;

namespace KokoSim.Engine.Match.Timeline;

// 一塁走者がスタートした球の二塁カバーの絵（issue #3628・表示専用）。打った瞬間の位置は判定と同じ（FielderStarts）。
// そこから反応するまでは二塁へ流れ、逆へ行くなら踏ん張って止まってから追う＝判定（FieldingResolver.DriftedStart）と同じ順番。
public static partial class TimelineBuilder
{
    /// <summary>止まる・立ち上がるときの加速度[m/s²]（判定の <see cref="Fielding.FieldingCoefficients.InfielderAccelMps2"/> の既定と同じ）。</summary>
    private static readonly double CoverBrakeMps2 = new Fielding.FieldingCoefficients().InfielderAccelMps2;

    /// <summary>これより短い時間しか残らない追いかけは描かない（一歩も出ないうちに次の役割へ移る）。</summary>
    private const double CoverMinChaseSeconds = 0.25;

    /// <summary>二塁へ動いていた野手の最初の移動の前に、流れる区間と（逆へ行くなら）踏ん張る区間を足す。動いていた野手が居なければそのまま返す。</summary>
    private static PlayTimeline CarryCoverDrift(PlayTimeline t, IReadOnlyList<Fielder> fielders, FieldPosition? ballFielder)
    {
        var f = fielders.FirstOrDefault(x => x.Drift.X != 0.0 || x.Drift.Z != 0.0);
        if (f is null) return t;

        var role = f.Position;
        var react = f.Attributes.ReactionDelaySeconds;
        var (p1, v1) = SecondBaseCoverDrift.After(f, react);
        var from = new TimelinePoint(p1.X, p1.Z);
        var at = ContactAt + react;
        var mine = t.Moves.Where(m => m.Role == role).OrderBy(m => m.T0).ToList();
        var legs = new List<FielderMove>
        {
            new() { Role = role, T0 = ContactAt, T1 = at, To = from, Task = FielderTask.CoverBase, Profile = MoveProfile.Linear },
        };
        var speed = v1.Length;
        var next = mine.FirstOrDefault();
        var away = next is null || (next.To.X - from.X) * v1.X + (next.To.Z - from.Z) * v1.Z <= 0.0;
        if (speed > 0.0 && away && role != ballFielder)
        {
            // 踏ん張る: 同じ加速度で止まる（二塁のカバーの位置は越えない）
            var stop = Math.Min(speed * speed / (2.0 * CoverBrakeMps2), SecondBaseCoverDrift.DistanceToSpotM(p1));
            from = new TimelinePoint(from.X + v1.X / speed * stop, from.Z + v1.Z / speed * stop);
            at += speed / CoverBrakeMps2;
            legs.Add(new FielderMove { Role = role, T0 = ContactAt + react, T1 = at, To = from, Task = FielderTask.CoverBase, Profile = MoveProfile.RunOut });
        }

        foreach (var m in mine)
        {
            var chase = role != ballFielder && m.Task is FielderTask.Chase;
            if (m.T1 <= at + (chase ? CoverMinChaseSeconds : 0.0) && m.Task is FielderTask.Chase or FielderTask.Hold) continue;   // 流れている間に終わる動きは描かない
            var t0 = Math.Max(m.T0, at);
            var to = m.To;
            var t1 = m.T1;
            var d = Distance(from, to);
            if (chase || role == ballFielder && m.Task == FielderTask.FieldBall)
            {
                // 脚で届く所までにする。捕る野手は、流れたぶん残る距離を腕で補う（守備範囲の内＝判定も半径ぶんは飛びついて届くとしている）。
                // 捕れない打球を追うだけの野手は、止まった所からの立ち上がりも見込む
                var can = chase ? ReachableM(t1 - t0, f.Attributes.SprintSpeedMps) : (t1 - t0) * f.Attributes.SprintSpeedMps;
                if (d > can && d > 1e-6) to = new TimelinePoint(from.X + (to.X - from.X) * can / d, from.Z + (to.Z - from.Z) * can / d);
            }
            else t1 = Math.Max(t1, t0 + d / f.Attributes.SprintSpeedMps);   // 塁のカバーなどは、着くのが遅れる
            legs.Add(m with { T0 = t0, T1 = t1, To = to });
            from = to; at = t1;
        }
        return t with { Moves = t.Moves.Where(m => m.Role != role).Concat(legs).ToList() };
    }

    /// <summary>止まった状態から <paramref name="seconds"/> 秒で走れる距離[m]（止まるための減速も見込んで、少し控えめにする）。</summary>
    private static double ReachableM(double seconds, double vmax)
    {
        var ramp = vmax / CoverBrakeMps2;
        return 0.8 * (seconds <= ramp ? 0.5 * CoverBrakeMps2 * seconds * seconds : 0.5 * vmax * ramp + vmax * (seconds - ramp));
    }
}
