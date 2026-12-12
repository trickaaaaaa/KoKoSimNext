using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// バント処理の野手（issue #2304）。以前は投手の走り出しを本塁から約4.6m（マウンドの25%）まで前へ出していて、投手が8割を処理し、
/// 絵では人の脚の10倍の速さで走っていた。打球がほとんど転がらず、一塁手・三塁手は定位置のまま届かなかった。
/// </summary>
public sealed class BuntFieldersTests
{
    private static readonly FieldGeometry Field = new();
    private static readonly IReadOnlyList<Fielder> Fielders = Field.StandardAlignment();
    private static readonly BaserunningCoefficients C = new();
    private static readonly FieldingCoefficients FieldingCoeff = new();

    private static IEnumerable<BuntResolver.BuntFielding> Rolls(int n, int seed = 7)
    {
        var rng = new Xoshiro256Random((ulong)seed);
        var batter = new Player { Bunt = 50 };
        for (var i = 0; i < n; i++)
            yield return BuntResolver.RollFielding(batter, i % 3 == 0 ? Handedness.Left : Handedness.Right, Fielders, FieldingCoeff, C, rng);
    }

    [Fact]
    public void BuntsAreSpreadOverThePitcherCornersAndCatcher()
    {
        var rolls = Rolls(6000).ToList();
        double Share(FieldPosition p) => rolls.Count(r => r.Fielder == p) / (double)rolls.Count;

        Assert.True(Share(FieldPosition.Pitcher) < 0.60, $"投手が処理しすぎ: {Share(FieldPosition.Pitcher):P0}");
        Assert.True(Share(FieldPosition.FirstBase) >= 0.10, $"一塁手がほとんど処理しない: {Share(FieldPosition.FirstBase):P0}");
        Assert.True(Share(FieldPosition.ThirdBase) >= 0.10, $"三塁手がほとんど処理しない: {Share(FieldPosition.ThirdBase):P0}");
        Assert.True(Share(FieldPosition.Catcher) <= 0.30, $"捕手が処理しすぎ: {Share(FieldPosition.Catcher):P0}");
    }

    [Fact]
    public void PitcherStartsJustAFollowThroughAheadOfTheMound()
    {
        var pitcher = Fielders.Single(f => f.Position == FieldPosition.Pitcher);
        var start = BuntResolver.ChargedStart(pitcher, C);
        var forward = pitcher.Location.Length - start.Length;
        Assert.InRange(forward, 1.0, 2.5);   // フォロースルーの前進（1〜2m程度）＝本塁の目の前から走り出さない
    }

    [Fact]
    public void Picture_NeverRunsFasterThanTheFielder()
    {
        var batter = new Player { Bunt = 50 };
        foreach (var f in Rolls(800, seed: 11))
        {
            var tl = TimelineBuilder.BuildBunt(batter, Fielders, BuntResult.SacrificeSuccess,
                null, null, null, null, null, null, C, Field, fielding: f);
            var move = tl.Moves.First(m => m.Role == f.Fielder && m.Task == FielderTask.FieldBall);
            var start = tl.FielderStarts![f.Fielder];
            var dist = Math.Sqrt(Math.Pow(move.To.X - start.X, 2) + Math.Pow(move.To.Z - start.Z, 2));
            var sprint = Fielders.Single(x => x.Position == f.Fielder).Attributes.SprintSpeedMps;
            var speed = dist / Math.Max(1e-6, move.T1 - move.T0);
            Assert.True(speed <= sprint * 1.001, $"{f.Fielder} が絵の上で {speed:F1} m/s（走力 {sprint:F1}）");
        }
    }
}
