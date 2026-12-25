using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 止まるまで誰も届かないバント（issue #2565）。以前は止まる時刻から走り出した計算で、止まる直前に届く野手と
/// 直後に届く野手で処理時刻が約1.3秒飛び、置きバントの内野安打の大半がこの段差から出ていた。
/// </summary>
public sealed class BuntSettledBallFieldingTests
{
    private static readonly FieldGeometry Field = new();
    private static readonly IReadOnlyList<Fielder> Fielders = Field.StandardAlignment();
    private static readonly BaserunningCoefficients C = new();
    private static readonly FieldingCoefficients FieldingCoeff = new();

    /// <summary>品質ロール→方位の左右（0＝一塁側）の順に返す。</summary>
    private sealed class FixedRandom(double quality) : IRandomSource
    {
        private int _n;
        public double NextDouble() => _n++ == 0 ? quality : 0.0;
        public ulong NextUInt64() => 0;
        public int NextInt(int minInclusive, int maxExclusive) => minInclusive;
        public double NextGaussian(double mean = 0, double stdDev = 1) => mean;
        public IRandomSource Fork(ulong streamId) => this;
    }

    private static BuntResolver.BuntFielding Roll(double quality)
        => BuntResolver.RollFielding(new Player { Bunt = 50 }, Handedness.Right, Fielders, FieldingCoeff, C, new FixedRandom(quality));

    [Fact]
    public void FieldedTime_IsContinuousAcrossTheBallStopping()
    {
        // 品質0.90〜1.00を細かく振る。どこかで「止まる前に届く」から「止まった後に届く」へ切り替わるが、処理時刻は飛ばない。
        var prev = double.NaN;
        var maxJump = 0.0;
        for (var i = 0; i <= 200; i++)
        {
            var at = Roll(0.90 + 0.10 * i / 200).Situation.BallFieldedAtSeconds;
            if (!double.IsNaN(prev)) maxJump = Math.Max(maxJump, Math.Abs(at - prev));
            prev = at;
        }
        Assert.True(maxJump < 0.1, $"処理時刻が {maxJump:F2} 秒飛ぶ");
    }

    [Fact]
    public void WeakestSacrifice_AverageCatcherFieldsFromContact_NotFromTheStop()
    {
        var r = Roll(1.0);
        Assert.Equal(FieldPosition.Catcher, r.Fielder);
        var catcher = Fielders.Single(f => f.Position == FieldPosition.Catcher);
        var start = BuntResolver.ChargedStart(catcher, C);
        var run = catcher.Attributes.ReactionDelaySeconds
            + (r.Situation.BallFieldedPoint - start).Length / catcher.Attributes.SprintSpeedMps
            + C.BuntCatcherFieldingReactionPenaltySeconds;
        Assert.Equal(run + C.BuntBarehandPenaltySeconds, r.Situation.BallFieldedAtSeconds, 6);
    }
}
