using System;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>本塁への送球の横のずれと、捕ってタッチし終えるまでの秒（issue #3550）。</summary>
public sealed class HomeTagModelTests
{
    private static readonly BaserunningCoefficients C = new();
    private static readonly Vector3D Center = new(0, 0, 65);

    /// <summary>オーナーが決めた表（センターからの送球。横のずれは進行方向の左＝一塁側が正）。</summary>
    [Theory]
    [InlineData(0.0, 0.20)]
    [InlineData(1.0, 0.450)]
    [InlineData(2.0, 0.575)]
    [InlineData(3.0, 0.700)]
    [InlineData(-1.0, 0.325)]
    [InlineData(-2.0, 0.3875)]
    [InlineData(-3.0, 0.450)]
    public void TagSeconds_MatchTheDecidedTable(double lateralM, double seconds)
        => Assert.Equal(seconds, HomeTagModel.TagSeconds(Center, lateralM, 0.0, C), 6);

    /// <summary>ずれの向き: センターからの送球は、左へずれると一塁側（+X）。三塁線の側へずれた球だけ早い。</summary>
    [Fact]
    public void OnlyTheThirdBaseSideIsQuicker()
    {
        Assert.True(HomeTagModel.CatchOffset(Center, 1.0).X > 0.99);
        // ライトからは、三塁線の先へ流れる側が早い。レフトからは三塁線に沿って飛んで来る＝左右どちらも戻る距離は同じ。
        var right = new Vector3D(45, 0, 45);
        var left = new Vector3D(-45, 0, 45);
        Assert.True(HomeTagModel.TagSeconds(right, -2.0, 0, C) < HomeTagModel.TagSeconds(right, 2.0, 0, C) - 0.1);
        Assert.Equal(HomeTagModel.TagSeconds(left, -2.0, 0, C), HomeTagModel.TagSeconds(left, 2.0, 0, C), 9);
    }

    [Fact]
    public void LongerThrowsAndWeakerAccuracy_MissMore()
    {
        Assert.Equal(1.57, HomeTagModel.LateralSigmaM(50, 60.0, C), 2);   // 60m×tan(1.5°)
        Assert.True(HomeTagModel.LateralSigmaM(50, 80.0, C) > HomeTagModel.LateralSigmaM(50, 40.0, C));
        Assert.True(HomeTagModel.LateralSigmaM(20, 60.0, C) > HomeTagModel.LateralSigmaM(80, 60.0, C));
        // 高い球・低い球も遅い。低い球（ショートバウンド）のほうが重い。
        Assert.True(HomeTagModel.TagSeconds(Center, 0, -40, C) > HomeTagModel.TagSeconds(Center, 0, 40, C));
        Assert.True(HomeTagModel.TagSeconds(Center, 0, 40, C) > HomeTagModel.TagSeconds(Center, 0, 0, C));
    }

    /// <summary>送り判断が読む期待値と、実際に引いた秒の平均が一致する。</summary>
    [Theory]
    [InlineData(0.0, 65.0, 50)]
    [InlineData(45.0, 45.0, 50)]
    [InlineData(-45.0, 45.0, 80)]
    [InlineData(-9.0, 34.0, 20)]
    public void ExpectedTag_IsTheAverageOfTheDraws(double x, double z, int accuracy)
    {
        var from = new Vector3D(x, 0, z);
        var dist = Math.Sqrt(x * x + z * z);
        var rng = new Xoshiro256Random(3550);
        const int n = 200_000;
        double lateralSigma = HomeTagModel.LateralSigmaM(accuracy, dist, C), verticalSigma = ThrowScatterModel.SigmaCmForAccuracy(accuracy);
        var mean = Enumerable.Range(0, n).Average(_ => HomeTagModel.TagSeconds(from, rng.NextGaussian(0, lateralSigma), rng.NextGaussian(0, verticalSigma), C));
        Assert.Equal(mean, HomeTagModel.ExpectedTagSeconds(from, dist, accuracy, C), 2);
    }

    /// <summary>勝負が使う横のずれは距離で伸びるが、悪送球になる割合は距離で変わらない（伸ばす前の値で見る）。スクイズは従来のまま。</summary>
    [Fact]
    public void WildThrowRate_DoesNotGrowWithDistance()
    {
        (double MeanLateralM, double Wild) Draw(double z, HomePlayResolver.BasePlayParams p)
        {
            var s = new HomePlaySituation(new Vector3D(0, 0, z), 2.0, 38.0, 50, ThrowerThrowAccuracy: 50);
            var rng = new Xoshiro256Random(9);
            double sum = 0; var wild = 0;
            for (var i = 0; i < 20_000; i++)
            {
                var race = HomePlayResolver.ResolveRace(new Player(), 3, s, new FieldGeometry(), C, p, rng);
                sum += Math.Abs(race.Scatter!.Value.LateralCm) / 100.0;
                if (HomePlayResolver.IsWildThrow(50, C, race.ForWildTest!.Value)) wild++;
            }
            return (sum / 20_000, wild / 20_000.0);
        }
        var near = Draw(30, HomePlayResolver.HomeParams(C));
        var far = Draw(60, HomePlayResolver.HomeParams(C));
        Assert.True(far.MeanLateralM > near.MeanLateralM * 1.9);
        Assert.Equal(near.Wild, far.Wild, 6);
        Assert.InRange(Draw(12, HomePlayResolver.SqueezeHomeParams(C)).MeanLateralM, 0.10, 0.25);
    }
}
