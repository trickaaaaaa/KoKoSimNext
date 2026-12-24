using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Timeline;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>失策のプレーで、返球の受け手が球の届く前に定位置へ戻らない（issue #2572・表示専用）。</summary>
public sealed class ReturnLegDelayTests
{
    private static readonly TimelinePoint SsHome = new(-9, 40);
    private static readonly TimelinePoint SecondBag = new(0, 38.8);

    private static PlayTimeline Make(double throwArrive, double returnT0)
        => new()
        {
            Duration = 8.0, Result = "エラー", ResolvedAt = 4.45,
            FielderStarts = new Dictionary<FieldPosition, TimelinePoint> { [FieldPosition.Shortstop] = SsHome },
            Ball = new List<BallSegment>
            {
                new()
                {
                    Kind = BallSegmentKind.Throw, T0 = 4.8, T1 = throwArrive, From = new TimelinePoint(0, 90), To = SecondBag,
                    FromRole = FieldPosition.CenterField, ToRole = FieldPosition.Shortstop, ToBase = "second",
                },
            },
            Moves = new List<FielderMove>
            {
                new() { Role = FieldPosition.Shortstop, T0 = 1.0, T1 = 3.0, To = SecondBag, Task = FielderTask.CoverBase },
                new() { Role = FieldPosition.Shortstop, T0 = returnT0, T1 = returnT0 + 1.25, To = SsHome, Task = FielderTask.Backup },
            },
        };

    [Fact]
    public void ReceiverStaysUntilTheThrowArrives()
    {
        var tl = TimelineBuilder.DelayReturnLegsPastThrows(Make(throwArrive: 6.4, returnT0: 4.75));
        var ret = tl.Moves.Single(m => m.Task == FielderTask.Backup);
        Assert.True(ret.T0 >= 6.4, $"戻りは送球の到達({6.4})より後に始まる: {ret.T0}");
        Assert.Equal(1.25, ret.T1 - ret.T0, 6);
        Assert.True(tl.Duration >= ret.T1);
    }

    [Fact]
    public void ReturnAfterTheThrowIsUntouched()
    {
        var src = Make(throwArrive: 5.0, returnT0: 6.0);
        Assert.Same(src, TimelineBuilder.DelayReturnLegsPastThrows(src));
    }
}
