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

    private static IEnumerable<BuntResolver.BuntFielding> Rolls(int n, IReadOnlyList<Fielder>? fielders = null, int seed = 7)
    {
        var rng = new Xoshiro256Random((ulong)seed);
        var batter = new Player { Bunt = 50 };
        for (var i = 0; i < n; i++)
            yield return BuntResolver.RollFielding(batter, i % 3 == 0 ? Handedness.Left : Handedness.Right, fielders ?? Fielders, FieldingCoeff, C, rng);
    }

    [Fact]
    public void UnreadBunts_AreFieldedByThePitcherAndCatcher()
    {
        var rolls = Rolls(6000).ToList();
        double Share(FieldPosition p) => rolls.Count(r => r.Fielder == p) / (double)rolls.Count;

        // 定位置のまま（読まれていないバント）は、一塁手・三塁手が走れる距離では届かず投手と捕手が処理する（issue #2388 のオーナー決定）。
        Assert.True(Share(FieldPosition.Pitcher) < 0.80, $"投手が処理しすぎ: {Share(FieldPosition.Pitcher):P0}");
        Assert.True(Share(FieldPosition.Catcher) <= 0.35, $"捕手が処理しすぎ: {Share(FieldPosition.Catcher):P0}");
        // 投手と捕手の合計が大半を占める（一塁手・三塁手が半分処理しても通る、という緩さを塞ぐ）。
        var battery = Share(FieldPosition.Pitcher) + Share(FieldPosition.Catcher);
        Assert.True(battery >= 0.85, $"投手＋捕手の処理が少ない: {battery:P0}");
    }

    [Fact]
    public void PitcherStartsJustAFollowThroughAheadOfTheMound()
    {
        var pitcher = Fielders.Single(f => f.Position == FieldPosition.Pitcher);
        var start = BuntResolver.ChargedStart(pitcher, C);
        var forward = pitcher.Location.Length - start.Length;
        Assert.InRange(forward, 1.0, 2.5);   // フォロースルーの前進（1〜2m程度）＝本塁の目の前から走り出さない
    }

    /// <summary>送りバントが見込める場面の配置（走者一塁・無死・バントシフト）。</summary>
    private static IReadOnlyList<Fielder> Shifted()
    {
        var t = new TacticsCoefficients();
        var shift = new DefensiveTactics { BuntShift = true };
        return RunnerAlignment.Adjust(AlignmentTactics.Adjust(Fielders, shift, t), onFirst: true, onSecond: false, outs: 0, shift, t);
    }

    [Fact]
    public void WithTheShift_CornersReachTheChargeTargetWithinHumanRange_AndFieldTheirShare()
    {
        // issue #2388: 投球の前から約24mに立てば、走れる距離だけで目標（約18m）に届き、内訳が4人に散る。
        var aligned = Shifted();
        foreach (var f in aligned.Where(f => f.Position is FieldPosition.FirstBase or FieldPosition.ThirdBase))
        {
            Assert.InRange(f.Location.Length, 22.0, 26.0);
            var start = BuntResolver.ChargedStart(f, C);
            Assert.InRange(start.Length, C.BuntCornerChargeTargetM - 1e-6, C.BuntCornerChargeTargetM + 1.0);
            Assert.True((f.Location - start).Length <= f.Attributes.SprintSpeedMps * TimelineBuilder.ContactAt + 1e-6);
        }
        var rolls = Rolls(6000, aligned).ToList();
        double Share(FieldPosition p) => rolls.Count(r => r.Fielder == p) / (double)rolls.Count;
        Assert.True(Share(FieldPosition.Pitcher) < 0.60, $"投手が処理しすぎ: {Share(FieldPosition.Pitcher):P0}");
        Assert.True(Share(FieldPosition.FirstBase) >= 0.10, $"一塁手がほとんど処理しない: {Share(FieldPosition.FirstBase):P0}");
        Assert.True(Share(FieldPosition.ThirdBase) >= 0.10, $"三塁手がほとんど処理しない: {Share(FieldPosition.ThirdBase):P0}");
        Assert.True(Share(FieldPosition.Catcher) <= 0.30, $"捕手が処理しすぎ: {Share(FieldPosition.Catcher):P0}");
    }

    [Fact]
    public void SlowCorner_ChargesNoFartherThanHisLegsAllow()
    {
        var first = Shifted().Single(f => f.Position == FieldPosition.FirstBase);
        var slow = first with { Location = first.Location * 1.2, Attributes = first.Attributes with { Speed = 1 } };
        var start = BuntResolver.ChargedStart(slow, C);
        Assert.True(slow.Attributes.SprintSpeedMps * TimelineBuilder.ContactAt < C.BuntCornerChargeMaxRunM);
        Assert.Equal(slow.Attributes.SprintSpeedMps * TimelineBuilder.ContactAt, (slow.Location - start).Length, 6);
    }

    private static IReadOnlyList<Fielder> RunnerOnFirst()
        => RunnerAlignment.Adjust(Fielders, onFirst: true, onSecond: false, outs: 0, DefensiveTactics.Default, new TacticsCoefficients());

    [Fact]
    public void RunnerOnFirst_FirstBasemanOnTheBagStartsNoNearerHomeThanHeCanRun()
    {
        // ベース付きの一塁手は、接触までに走れる距離（上限）だけしか前へ出ない（issue #2388）。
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
        // 対決ビューの配置から始まり、接触までに前へ詰める（守備ビューへ入るときに位置が飛ばない・issue #2388）。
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
