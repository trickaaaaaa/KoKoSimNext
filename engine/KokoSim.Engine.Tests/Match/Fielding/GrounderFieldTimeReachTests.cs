using System;
using System.Collections.Generic;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Fielding;

/// <summary>
/// 内野ゴロの処理時刻が、加速込みの到達の式（<see cref="FieldingResolver.FielderReachSeconds"/>）より早くならないこと（issue #2576）。
///
/// <para>修正前は「触れたか」だけが新しい式（加速込み）で、飛びついて止めた球を拾う時刻・待てるかの判定・追いかけの反復が
/// 加速なしの古い式（<see cref="FieldingResolver.ReachTime"/>＝距離÷脚力）のままだった。止まった状態から 7.8m 先へ
/// 1.1秒で着いたことになり、体を寄せて捕った野手より、寄れずに飛びついた野手のほうが早く処理する逆転が起きていた。</para>
/// </summary>
public sealed class GrounderFieldTimeReachTests
{
    private const double Tolerance = 1e-9;

    private static Fielder Shortstop() => new(
        FieldPosition.Shortstop, new Vector3D(-9.0, 0, 40.0), new FielderAttributes { Fielding = 50, Speed = 50 });

    /// <summary>本塁付近から角度 <paramref name="bearingDeg"/>（0=中堅・負=三塁側）へ、水平速度 <paramref name="speed"/> で転がるゴロ。</summary>
    private static BouncePath Grounder(double bearingDeg, double speed, FieldingCoefficients coeff)
    {
        var rad = bearingDeg * Math.PI / 180.0;
        var landing = new Vector3D(Math.Sin(rad) * 4.0, 0, Math.Cos(rad) * 4.0);
        var v = new Vector3D(Math.Sin(rad) * speed, -3.0, Math.Cos(rad) * speed);
        return BouncePath.Compute(landing, v, 0.15, coeff, IrregularBounce.None);
    }

    private static IEnumerable<BouncePath> Sweep(FieldingCoefficients coeff)
    {
        for (var bearing = -44.0; bearing <= 44.0; bearing += 1.0)
        {
            for (var speed = 8.0; speed <= 44.0; speed += 2.0)
                yield return Grounder(bearing, speed, coeff);
        }
    }

    /// <summary>
    /// 飛びついて止めた球（処理点が処理時刻の打球位置と違う＝球はその先へ転がっていない扱い）は、
    /// 野手の体がその点へ着く時刻（半径0の到達）より前には拾えない。遊撃手1人の内野で、遊撃の守備範囲の縁を通る
    /// ゴロを角度・速さで振る。修正前は古い式で拾う時刻を出していたので、この下限を最大 0.6秒割っていた。
    /// </summary>
    [Fact]
    public void KnockedDownBall_IsNotPickedUpBeforeBodyArrives()
    {
        var coeff = new FieldingCoefficients();
        var fielders = new[] { Shortstop() };
        var checkedCount = 0;
        foreach (var path in Sweep(coeff))
        {
            if (path.TimeCrossingRange(coeff.InfieldDepthM, coeff.InfieldInterceptStepSeconds) is not null
                && !FieldingResolver.InfielderCanCutOff(fielders, path, coeff))
                continue; // 内野を抜ける＝処理なし
            var (f, time, point, _) = FieldingResolver.FieldInfieldGrounder(fielders, path, coeff);
            if ((path.PositionAt(time) - point).Length < 0.05) continue; // 球の位置で捕った（飛びついて止めた経路ではない）
            checkedCount++;
            var read = FieldingResolver.SoftGrounderReadSeconds(path, coeff);
            var bodyArrives = FieldingResolver.FielderReachSeconds(f, point, 0.0, 0.0, coeff, read);
            Assert.True(time >= bodyArrives - Tolerance,
                $"飛びついて止めた球を体が着く前に拾っている: 処理 {time:F3}s < 体の到達 {bodyArrives:F3}s" +
                $"（点 x={point.X:F1} z={point.Z:F1}・守備位置から {(point - f.Location).Length:F1}m）");
        }
        Assert.True(checkedCount >= 20, $"飛びついて止めた経路が少なすぎる（{checkedCount}件）");
    }

    /// <summary>
    /// 標準守備位置の内野（投手を含む）で、どの処理野手の処理時刻も、処理点へ飛びつきのリーチぶん手前まで
    /// 加速込みで着く時刻より早くならない（体を寄せて捕る経路の下限＝飛びついた野手がそれより早く処理しない）。
    /// </summary>
    [Fact]
    public void FieldTime_NeverBeatsReachSeconds_AllInfieldersIncludingPitcher()
    {
        var coeff = new FieldingCoefficients();
        var fielders = new FieldGeometry().StandardAlignment(new FielderAttributes { Fielding = 50, Speed = 50 });
        var seen = new HashSet<FieldPosition>();
        var checkedCount = 0;
        foreach (var path in Sweep(coeff))
        {
            if (path.TimeCrossingRange(coeff.InfieldDepthM, coeff.InfieldInterceptStepSeconds) is not null
                && !FieldingResolver.InfielderCanCutOff(fielders, path, coeff))
                continue;
            var (f, time, point, _) = FieldingResolver.FieldInfieldGrounder(fielders, path, coeff);
            checkedCount++;
            seen.Add(f.Position);
            var read = FieldingResolver.SoftGrounderReadSeconds(path, coeff);
            var lower = FieldingResolver.FielderReachSeconds(f, point, coeff.InfielderDiveReachM, 0.0, coeff, read);
            Assert.True(time >= lower - Tolerance,
                $"{f.Position} の処理 {time:F3}s が到達の式 {lower:F3}s より早い（点 x={point.X:F1} z={point.Z:F1}）");
        }
        Assert.True(checkedCount >= 500, $"処理した打球が少なすぎる（{checkedCount}件）");
        foreach (var p in new[] { FieldPosition.Pitcher, FieldPosition.FirstBase, FieldPosition.SecondBase,
                     FieldPosition.ThirdBase, FieldPosition.Shortstop })
            Assert.Contains(p, seen);
    }
}
