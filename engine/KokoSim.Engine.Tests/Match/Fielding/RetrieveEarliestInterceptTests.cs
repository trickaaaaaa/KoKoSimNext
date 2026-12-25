using System;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Fielding;

/// <summary>
/// 外野手が転がる球を回収する時刻は「最初に追いつける時刻」であること（issue #2297）。
/// 速い球が野手の正面を通り過ぎてフェンスで止まると、到達時刻−時刻 は 正→負→正→0 になる。区間をいきなり
/// 二分していたため、センター正面の強いゴロを中堅手がフェンス際で拾ったことになり、二塁打・大きな進塁になっていた。
/// </summary>
public sealed class RetrieveEarliestInterceptTests
{
    private static readonly FieldGeometry Field = new();
    private static readonly FieldingCoefficients Coeff = new();

    /// <summary>野手 f が転がる球に最初に追いつける時刻を、細かく刻んで総当たりで求める（比較の基準）。</summary>
    private static double BruteForceEarliest(Fielder f, ExtraBaseResolver.RollPath path)
    {
        for (var t = path.HangTimeSeconds; t < 30.0; t += 0.001)
            if (FieldingResolver.ReachTime(f, path.PositionAt(t), Coeff, airCatch: false) - t <= 0) return t;
        return double.PositiveInfinity;
    }

    [Theory]
    [InlineData(0.0, 32.0)]   // センター正面の強いゴロ（再現：118m のフェンス際で拾っていた）
    [InlineData(0.0, 36.0)]
    [InlineData(0.0, 26.0)]
    [InlineData(-20.0, 34.0)] // 左中間寄り
    [InlineData(20.0, 34.0)]  // 右中間寄り
    [InlineData(-38.0, 30.0)] // ライン寄り
    public void Retrieve_IsNotMuchLaterThanTheEarliestIntercept(double bearingDeg, double speedMps)
    {
        var rad = bearingDeg * Math.PI / 180.0;
        var dir = new Vector3D(Math.Sin(rad), 0, Math.Cos(rad));
        var start = dir * 30.0;   // 内野の外縁あたりから転がり出す
        var path = ExtraBaseResolver.RollFrom(start, dir, speedMps, 1.0, Field.FenceDistance(rad), Coeff, Field);
        var fielders = Field.StandardAlignment().Where(f => f.Position is FieldPosition.LeftField
            or FieldPosition.CenterField or FieldPosition.RightField).ToList();

        var (who, at) = ExtraBaseResolver.Retrieve(fielders, path, Coeff);

        var best = fielders.Min(f => BruteForceEarliest(f, path));
        // 検査するのは上限だけ: 回収はフェンスの跳ね返りの処理を足すことがあるので早くなる側は見ない。遅れは刻み幅ぶんまで。
        Assert.True(at <= best + 0.06,
            $"方位{bearingDeg}° 初速{speedMps}m/s: 回収 {at:F2}s（{who.Position}）が最初に追いつける {best:F2}s より遅い");
    }

    [Fact]
    public void CenterGrounder_IsPickedUpInFrontOfTheCenterFielder()
    {
        var dir = new Vector3D(0, 0, 1);
        var path = ExtraBaseResolver.RollFrom(dir * 30.0, dir, 34.0, 1.0, Field.FenceDistance(0.0), Coeff, Field);
        var fielders = Field.StandardAlignment();
        var cf = fielders.First(f => f.Position == FieldPosition.CenterField);

        var (who, at) = ExtraBaseResolver.Retrieve(fielders, path, Coeff);

        Assert.Equal(FieldPosition.CenterField, who.Position);
        Assert.True(path.PositionAt(at).Z < cf.Location.Z,
            $"回収点 {path.PositionAt(at).Z:F1}m が中堅手の守備位置 {cf.Location.Z:F1}m より後ろ（下がって待って捕る）");
    }
}
