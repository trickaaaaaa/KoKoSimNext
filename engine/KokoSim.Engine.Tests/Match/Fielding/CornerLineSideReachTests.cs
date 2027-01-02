using System;
using System.Collections.Generic;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Fielding;

/// <summary>三塁手・一塁手の守備範囲は、線の側だけ狭い（issue #3665・2027-01-02 オーナー決定）。</summary>
public sealed class CornerLineSideReachTests
{
    private static readonly FieldingCoefficients C = new();
    private static readonly FieldingCoefficients NoCut = C with { ThirdBaseLineSideReachCutM = 0.0, FirstBaseLineSideReachCutM = 0.0 };

    private static readonly FieldPosition[] Infield =
    {
        FieldPosition.Pitcher, FieldPosition.FirstBase, FieldPosition.SecondBase, FieldPosition.ThirdBase, FieldPosition.Shortstop,
    };

    private static Fielder At(FieldPosition pos, int fielding = 50)
    {
        var (x, z) = FieldGeometry.StandardPosition(pos);
        return new Fielder(pos, new Vector3D(x, 0, z), new FielderAttributes { Fielding = fielding });
    }

    private static List<Fielder> Standard()
    {
        var list = new List<Fielder>();
        foreach (var pos in Infield) list.Add(At(pos));
        return list;
    }

    // 本塁から見て、野手より degrees だけ外（線の側・＋）か内（−）の点。距離は野手と同じ。
    private static Vector3D Beside(Fielder f, double degrees)
    {
        var r = Math.Sqrt(f.Location.X * f.Location.X + f.Location.Z * f.Location.Z);
        var a = Math.Atan2(f.Location.X, f.Location.Z) + Math.Sign(f.Location.X) * degrees * Math.PI / 180.0;
        return new Vector3D(r * Math.Sin(a), 0, r * Math.Cos(a));
    }

    // 強いゴロ（最初の弾みの速さ speedMps）を、線から fromLineDeg 度内側へ。
    private static BouncePath Grounder(double fromLineDeg, double speedMps, bool thirdSide)
    {
        var bearing = (45.0 - fromLineDeg) * (thirdSide ? -1 : 1) * Math.PI / 180.0;
        var dir = new Vector3D(Math.Sin(bearing), 0, Math.Cos(bearing));
        return BouncePath.Compute(dir * 5.0, dir * speedMps + new Vector3D(0, -3.0, 0), 0.15, C, IrregularBounce.None);
    }

    [Theory]
    [InlineData(FieldPosition.ThirdBase, 1.6)]
    [InlineData(FieldPosition.FirstBase, 1.2)]
    public void OnlyTheLineSide_IsNarrower(FieldPosition pos, double cut)
    {
        var f = At(pos);
        var full = FieldingResolver.InfielderRadius(f, C);
        Assert.Equal(full - cut, FieldingResolver.InfielderRadiusToward(f, Beside(f, +3.0), C), 9);
        Assert.Equal(full, FieldingResolver.InfielderRadiusToward(f, Beside(f, -3.0), C), 9);
        Assert.Equal(full, FieldingResolver.InfielderRadiusToward(f, new Vector3D(-f.Location.X, 0, f.Location.Z * 0.9), C), 9);   // 反対の側の線
    }

    [Theory]
    [InlineData(FieldPosition.Shortstop)]
    [InlineData(FieldPosition.SecondBase)]
    [InlineData(FieldPosition.Pitcher)]
    public void OtherInfielders_AreUnchanged_OnBothSides(FieldPosition pos)
    {
        var f = At(pos);
        foreach (var x in new[] { -10.0, -3.0, 3.0, 10.0 })
            Assert.Equal(FieldingResolver.InfielderRadius(f, C),
                FieldingResolver.InfielderRadiusToward(f, new Vector3D(f.Location.X + x, 0, f.Location.Z), C), 9);
    }

    // 線ぎわの強いゴロは抜ける。縮めなければ捕れていた打球。三遊間・一二塁間の側は、縮めても同じ結果。
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void HardGrounderDownTheLine_GetsThrough_WhileTheHoleSideStaysTheSame(bool thirdSide)
    {
        var fielders = Standard();
        var onTheLine = Grounder(0.5, 42.0, thirdSide);
        Assert.True(FieldingResolver.InfielderCanCutOff(fielders, onTheLine, NoCut), "前提: 縮めなければ捕れる");
        Assert.False(FieldingResolver.InfielderCanCutOff(fielders, onTheLine, C));

        for (var deg = 8.0; deg <= 30.0; deg += 0.5)
            for (var v = 20.0; v <= 45.0; v += 5.0)
            {
                var path = Grounder(deg, v, thirdSide);
                Assert.Equal(FieldingResolver.InfielderCanCutOff(fielders, path, NoCut), FieldingResolver.InfielderCanCutOff(fielders, path, C));
            }
    }

    // ゆるい線ぎわのゴロは、今までどおり捕る（簡単に抜かれる形へは戻さない・#1640）。
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SoftGrounderDownTheLine_IsStillFielded(bool thirdSide)
    {
        foreach (var v in new[] { 15.0, 20.0, 25.0 })
            Assert.True(FieldingResolver.InfielderCanCutOff(Standard(), Grounder(1.0, v, thirdSide), C), $"{v}m/s");
    }

    // 「あと何m」の表示と、抜けたかの判定が食い違わない。
    [Fact]
    public void ReachLeft_AgreesWithTheJudgement_NearBothLines()
    {
        var (through, fielded) = (0, 0);
        foreach (var third in new[] { true, false })
            for (var deg = 0.5; deg <= 6.0; deg += 0.5)
                for (var v = 24.0; v <= 46.0; v += 2.0)
                {
                    var corner = At(third ? FieldPosition.ThirdBase : FieldPosition.FirstBase);
                    var path = Grounder(deg, v, third);
                    var cut = FieldingResolver.InfielderCanCutOff(new List<Fielder> { corner }, path, C);
                    var left = FieldingResolver.InfielderReachLeftM(corner, path, C);
                    Assert.True(cut == left >= -1e-6, $"線から{deg}度・{v}m/s: 捕れる={cut} 余り={left:F3}m");
                    if (cut) fielded++; else through++;
                }
        Assert.True(through > 10 && fielded > 10, $"前提: 両方の打球がある（抜け{through}・捕る{fielded}）");
    }
}
