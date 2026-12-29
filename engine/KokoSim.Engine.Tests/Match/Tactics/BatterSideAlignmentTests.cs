using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Tactics;

/// <summary>
/// 打者の左右で変わる内野の守備位置（設計書09 §2.1b）。数値はオーナーが図の上で動かして決めた高校野球の位置（2026-12-29）。
/// </summary>
public sealed class BatterSideAlignmentTests
{
    private static readonly TacticsCoefficients C = new();
    private static IReadOnlyList<Fielder> Standard() => new FieldGeometry().StandardAlignment();

    private static (double X, double Z) At(IReadOnlyList<Fielder> f, FieldPosition p)
    {
        var l = f.First(x => x.Position == p).Location;
        return (System.Math.Round(l.X, 1), System.Math.Round(l.Z, 1));
    }

    /// <summary>試合と同じ順（打者の左右→守備指示→走者状況）で重ねる。</summary>
    private static IReadOnlyList<Fielder> Align(bool left, bool onFirst = false, bool onSecond = false, int outs = 0, DefensiveTactics? tactics = null)
    {
        var t = tactics ?? DefensiveTactics.Default;
        return RunnerAlignment.Adjust(
            AlignmentTactics.Adjust(BatterSideAlignment.Adjust(Standard(), left, onFirst, outs, t, C), t, C), onFirst, onSecond, outs, t, C);
    }

    [Fact]
    public void NoRunners_MatchesThePositionsTheOwnerChose()
    {
        var right = Align(left: false);
        Assert.Equal((11.6, 39.2), At(right, FieldPosition.SecondBase));
        Assert.Equal((-11.7, 38.7), At(right, FieldPosition.Shortstop));
        Assert.Equal((19.1, 24.7), At(right, FieldPosition.FirstBase));
        Assert.Equal((-19.1, 24.7), At(right, FieldPosition.ThirdBase));

        var left = Align(left: true);
        Assert.Equal((14.8, 35.9), At(left, FieldPosition.SecondBase));
        Assert.Equal((-9.5, 39.8), At(left, FieldPosition.Shortstop));
        Assert.Equal((19.1, 24.7), At(left, FieldPosition.FirstBase));
        Assert.Equal((-17.4, 28.8), At(left, FieldPosition.ThirdBase));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RunnerOnFirst_LessThanTwoOuts_IsTheSameForBothSides(bool left)
    {
        var f = Align(left, onFirst: true, outs: 1);
        Assert.Equal((8.3, 38.6), At(f, FieldPosition.SecondBase));
        Assert.Equal((-8.2, 39.1), At(f, FieldPosition.Shortstop));
        Assert.Equal((20.4, 19.1), At(f, FieldPosition.FirstBase));
        Assert.Equal((-19.1, 24.7), At(f, FieldPosition.ThirdBase));   // バントに備えて下げない
    }

    [Fact]
    public void RunnerOnSecond_ShortstopLeansOneMeterFromHisOwnPosition()
    {
        Assert.Equal((-10.7, 38.7), At(Align(left: false, onSecond: true), FieldPosition.Shortstop));
        Assert.Equal((-8.5, 39.8), At(Align(left: true, onSecond: true), FieldPosition.Shortstop));
    }

    [Fact]
    public void RunnerOnFirst_TwoOuts_UsesTheNoRunnerPositions_WithTheFirstBasemanHolding()
    {
        var f = Align(left: true, onFirst: true, outs: 2);
        Assert.Equal((14.8, 35.9), At(f, FieldPosition.SecondBase));
        Assert.Equal((-9.5, 39.8), At(f, FieldPosition.Shortstop));
        Assert.Equal((-17.4, 28.8), At(f, FieldPosition.ThirdBase));
        Assert.Equal((20.4, 19.1), At(f, FieldPosition.FirstBase));
    }

    [Fact]
    public void BuntShift_KeepsTheThirdBasemanIn_ForLeftHandedBatters()
        => Assert.Equal(At(Align(left: false, tactics: new DefensiveTactics { BuntShift = true }), FieldPosition.ThirdBase),
            At(Align(left: true, tactics: new DefensiveTactics { BuntShift = true }), FieldPosition.ThirdBase));

    /// <summary>試合の中で、打席の左右（両打ちは投手の利き腕で解決）に合った位置から守っていること。</summary>
    [Fact]
    public void InGame_FieldersStartFromTheBattersSide()
    {
        int right = 0, left = 0;
        for (var seed = 1UL; seed <= 6UL; seed++)
        {
            var rng = new Xoshiro256Random(seed);
            var prog = new MatchProgression(StrengthTeamFactory.Create(50, "A", rng), StrengthTeamFactory.Create(50, "H", rng),
                new GameContext { CaptureTimelines = true }, seed);
            while (prog.Advance())
            {
                var pa = prog.Current!;
                if (pa.Play?.Starts is not { } starts || pa.BaseFirstBefore || pa.BaseSecondBefore || pa.BaseThirdBefore) continue;
                if (!starts.TryGetValue(FieldPosition.SecondBase, out var second) || System.Math.Abs(second.Y - 38.6) < 0.05) continue;
                var side = pa.BatterBats.EffectiveBats(pa.PitcherThrows);
                Assert.Equal(side == Handedness.Left ? 14.8 : 11.6, second.X, 3);
                if (side == Handedness.Left) left++; else right++;
            }
        }
        Assert.True(right > 20 && left > 10, $"標本が足りない（右{right} 左{left}）");
    }
}
