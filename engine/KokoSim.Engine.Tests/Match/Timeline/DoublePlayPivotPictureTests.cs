using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Tests.Match.Fielding;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// 併殺で二塁に入る野手は、判定と絵で同じ人（issue #2624）。捕った野手から1つの関数（DoublePlayPivots）で決め、
/// 打球の左右には依らない。投げ手と受け手は別人で、受け手は実際に二塁カバーへ走る。
/// </summary>
public sealed class DoublePlayPivotPictureTests
{
    private static readonly FieldGeometry Field = new();

    [Theory]
    [InlineData(FieldPosition.Pitcher, -3.0, 15.0)]
    [InlineData(FieldPosition.Pitcher, 3.0, 15.0)]
    [InlineData(FieldPosition.Shortstop, -9.0, 30.0)]
    [InlineData(FieldPosition.Shortstop, 0.5, 26.0)]
    [InlineData(FieldPosition.SecondBase, -4.0, 30.0)]
    [InlineData(FieldPosition.SecondBase, 6.0, 28.0)]
    [InlineData(FieldPosition.ThirdBase, -20.0, 22.0)]
    [InlineData(FieldPosition.ThirdBase, -8.0, 28.0)]
    [InlineData(FieldPosition.FirstBase, 18.0, 23.0)]
    [InlineData(FieldPosition.FirstBase, 8.0, 30.0)]
    public void SecondBaseReceiver_MatchesTheVerdictPivot_AndIsNotTheThrower(FieldPosition fielder, double x, double z)
    {
        var play = FieldingPlayFixtures.InfieldGrounder(
            fielder, fieldedX: x, fieldedZ: z, fieldedAtSeconds: 1.4, throwArriveSeconds: 2.3);
        var baseTl = TimelineBuilder.BuildBattedBall(
            play, Field.StandardAlignment(), Field, null, runnersOn: true, TimelineBuilder.DescribeResult(play));
        var batterArrive = baseTl.Runners.First(r => r.Label == "打").T1;

        var tl = TimelineBuilder.AppendDoublePlayThrows(baseTl, play, Field, batterArrive);

        var expected = DoublePlayPivots.For(fielder);
        var toSecond = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Throw && b.ToBase == "second");
        Assert.Equal(fielder, toSecond.FromRole);
        Assert.Equal(expected, toSecond.ToRole);
        Assert.NotEqual(toSecond.FromRole, toSecond.ToRole);
        // 2本目（二塁→一塁）は二塁で受けた野手が投げる
        var toFirst = Assert.Single(tl.Ball, b => b.Kind == BallSegmentKind.Throw && b.ToBase == "first");
        Assert.Equal(expected, toFirst.FromRole);
        // 受け手は実際に二塁カバーへ走る（球だけ飛ばない）。ほかの野手は二塁カバーに入らない
        var second = new TimelinePoint(Field.SecondBase.X, Field.SecondBase.Z);
        var covers = tl.Moves.Where(m => m.Task == FielderTask.CoverBase
            && System.Math.Sqrt(System.Math.Pow(m.To.X - second.X, 2) + System.Math.Pow(m.To.Z - second.Z, 2)) < 1.0).ToList();
        Assert.Contains(covers, m => m.Role == expected);
        Assert.All(covers, m => Assert.Equal(expected, m.Role));
    }

    [Theory]
    [InlineData(FieldPosition.Pitcher, FieldPosition.Shortstop)]
    [InlineData(FieldPosition.Catcher, FieldPosition.Shortstop)]
    [InlineData(FieldPosition.FirstBase, FieldPosition.Shortstop)]
    [InlineData(FieldPosition.SecondBase, FieldPosition.Shortstop)]
    [InlineData(FieldPosition.ThirdBase, FieldPosition.SecondBase)]
    [InlineData(FieldPosition.Shortstop, FieldPosition.SecondBase)]
    public void Pivot_IsTheOppositeSideOfTheFielder(FieldPosition fielder, FieldPosition pivot)
        => Assert.Equal(pivot, DoublePlayPivots.For(fielder));
}
