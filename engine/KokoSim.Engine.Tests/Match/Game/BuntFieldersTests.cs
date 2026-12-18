using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Tactics;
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
    public void BuntsDoNotCollapseOntoThePitcherAndCatcher()
    {
        var rolls = Rolls(6000).ToList();
        double Share(FieldPosition p) => rolls.Count(r => r.Fielder == p) / (double)rolls.Count;

        // issue #2368: 一塁手・三塁手の前詰めを「当たる瞬間までに走れる距離（6m）」で頭打ちにしたので、定位置（約25〜31m）から
        // 始まるこの配置では角の野手の処理が減り、投手と捕手に寄る（2000試合の実測は 投手71/捕手24/一塁3/三塁2%・定位置のままのこの配置では一塁手は0%）。
        // 値の決め直し（上限を上げる・バントのときの配置を前へ寄せる）はオーナー判断（OPEN-QUESTIONS Q77）。ここは投手・捕手への寄りすぎの見張りだけ。
        Assert.True(Share(FieldPosition.Pitcher) < 0.80, $"投手が処理しすぎ: {Share(FieldPosition.Pitcher):P0}");
        Assert.True(Share(FieldPosition.Catcher) <= 0.35, $"捕手が処理しすぎ: {Share(FieldPosition.Catcher):P0}");
    }

    [Fact]
    public void PitcherStartsJustAFollowThroughAheadOfTheMound()
    {
        var pitcher = Fielders.Single(f => f.Position == FieldPosition.Pitcher);
        var start = BuntResolver.ChargedStart(pitcher, C);
        var forward = pitcher.Location.Length - start.Length;
        Assert.InRange(forward, 1.0, 2.5);   // フォロースルーの前進（1〜2m程度）＝本塁の目の前から走り出さない
    }

    private static IReadOnlyList<Fielder> RunnerOnFirst()
        => RunnerAlignment.Adjust(Fielders, onFirst: true, onSecond: false, outs: 0, DefensiveTactics.Default, new TacticsCoefficients());

    [Fact]
    public void RunnerOnFirst_FirstBasemanOnTheBagStartsNoNearerHomeThanHeCanRun()
    {
        // ベース付きの一塁手は、接触までに走れる距離（上限）だけしか前へ出ない（issue #2368 指摘1）。
        var aligned = RunnerOnFirst();
        var first = aligned.Single(f => f.Position == FieldPosition.FirstBase);
        var start = BuntResolver.ChargedStart(first, C);
        Assert.True(first.Location.Length - start.Length <= C.BuntCornerChargeMaxRunM + 1e-6,
            $"一塁手が上限より前へ出ている: {first.Location.Length:F1}m → {start.Length:F1}m");
        Assert.True((first.Location - start).Length <= C.BuntCornerChargeMaxRunM + 1e-6);
    }

    [Fact]
    public void RunnerOnFirst_CornersStartFromTheSameDistanceTargetUnlessTheRunLimitStopsThem()
    {
        var aligned = RunnerOnFirst();
        var first = aligned.Single(f => f.Position == FieldPosition.FirstBase);
        var third = aligned.Single(f => f.Position == FieldPosition.ThirdBase);
        foreach (var f in new[] { first, third })
        {
            var start = BuntResolver.ChargedStart(f, C);
            var expected = Math.Max(C.BuntCornerChargeTargetM, f.Location.Length - C.BuntCornerChargeMaxRunM);
            Assert.Equal(expected, start.Length, 3);
        }
    }

    [Fact]
    public void CornersNeverMoveBackwardNorSideways()
    {
        foreach (var f in Fielders.Where(f => f.Position is FieldPosition.FirstBase or FieldPosition.ThirdBase))
        {
            var start = BuntResolver.ChargedStart(f, C);
            Assert.True(start.Length <= f.Location.Length + 1e-9);
            // 本塁へ向かってまっすぐ詰める（方位は変わらない）
            Assert.Equal(Math.Atan2(f.Location.X, f.Location.Z), Math.Atan2(start.X, start.Z), 6);
        }
    }

    [Fact]
    public void Picture_StartsFromTheAlignmentAndChargesBeforeContact()
    {
        // 対決ビューの配置から始まり、接触までに前へ詰める（守備ビューへ入るときに位置が飛ばない・issue #2368 指摘1）。
        var aligned = RunnerOnFirst();
        var batter = new Player { Bunt = 50 };
        var tl = TimelineBuilder.BuildBunt(batter, aligned, BuntResult.SacrificeSuccess,
            null, null, null, null, null, null, C, Field, fielding: Rolls(1).First());
        foreach (var f in aligned)
            Assert.Equal(new TimelinePoint(f.Location.X, f.Location.Z), tl.FielderStarts![f.Position]);
        var first = aligned.Single(f => f.Position == FieldPosition.FirstBase);
        var charge = tl.Moves.Single(m => m.Role == FieldPosition.FirstBase && m.Task == FielderTask.Charge);
        var to = BuntResolver.ChargedStart(first, C);
        Assert.Equal(to.X, charge.To.X, 6);
        Assert.Equal(to.Z, charge.To.Z, 6);
        Assert.True(charge.T1 <= TimelineBuilder.ContactAt + 1e-9);
    }

    [Fact]
    public void Picture_ChargeBeforeContactNeverRunsFasterThanTheFielder()
    {
        // 前詰めの脚も人の脚力以内（上限の値を上げすぎると、接触までの秒で走りきれず赤くなる）。
        var batter = new Player { Bunt = 50 };
        var aligned = RunnerOnFirst();
        foreach (var alignment in new[] { Fielders, aligned })
        {
            var tl = TimelineBuilder.BuildBunt(batter, alignment, BuntResult.SacrificeSuccess,
                null, null, null, null, null, null, C, Field, fielding: Rolls(1).First());
            foreach (var move in tl.Moves.Where(m => m.Task == FielderTask.Charge))
            {
                var f = alignment.Single(x => x.Position == move.Role);
                var start = tl.FielderStarts![move.Role];
                var dist = Math.Sqrt(Math.Pow(move.To.X - start.X, 2) + Math.Pow(move.To.Z - start.Z, 2));
                var speed = dist / Math.Max(1e-6, move.T1 - move.T0);
                Assert.True(speed <= f.Attributes.SprintSpeedMps, $"{move.Role} が前詰めで {speed:F1} m/s（走力 {f.Attributes.SprintSpeedMps:F1}）");
            }
        }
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
            // 走り出す位置は、接触までの前詰めを終えた位置（前詰めの脚が無ければ開始位置）
            var start = tl.Moves.Where(m => m.Role == f.Fielder && m.Task == FielderTask.Charge)
                .Select(m => (TimelinePoint?)m.To).FirstOrDefault() ?? tl.FielderStarts![f.Fielder];
            var dist = Math.Sqrt(Math.Pow(move.To.X - start.X, 2) + Math.Pow(move.To.Z - start.Z, 2));
            var sprint = Fielders.Single(x => x.Position == f.Fielder).Attributes.SprintSpeedMps;
            var speed = dist / Math.Max(1e-6, move.T1 - move.T0);
            Assert.True(speed <= sprint * 1.001, $"{f.Fielder} が絵の上で {speed:F1} m/s（走力 {sprint:F1}）");
        }
    }
}
