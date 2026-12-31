using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 内野ゴロの送球エラーは、守備が選んだ送球に起きる（issue #3568）。以前は「一塁へ投げてエラー」を走者を見る前に決めていたので、
/// 併殺を狙う場面でも、エラーになる送球だけは必ず一塁へ向かっていた。
/// </summary>
public sealed class InfieldErrorThrowTests
{
    private sealed record Play(PlayLogEntry Entry, bool Error)
    {
        public PlayTimeline Timeline => Entry.Timeline!;
        /// <summary>最初の送球（自分で塁を踏む併殺は送球が無いので、踏んだ後の一塁への送球）。</summary>
        public BallSegment? FirstThrow => Timeline.Ball.FirstOrDefault(b => b.Kind == BallSegmentKind.Throw);
    }

    private static readonly Lazy<IReadOnlyList<Play>> Grounders = new(() =>
    {
        const int games = 700;
        var all = new List<Play>[games];
        Parallel.For(0, games, g =>
        {
            var rng = new Xoshiro256Random(51000UL + (ulong)g);
            var away = StrengthTeamFactory.Create(40 + g % 30, "先", rng);
            var home = StrengthTeamFactory.Create(40 + g * 7 % 30, "後", rng);
            all[g] = GameEngine.Play(away, home, new GameContext { CaptureTimelines = true }, rng).Log
                .Where(e => e.Timeline is not null && !e.IsSacBunt && e.BattedClass is BattedBallClass.Grounder or BattedBallClass.Bouncer)
                .Select(e => new Play(e, e.ErrorThrowBase is not null)).ToList();
        });
        return all.SelectMany(x => x).ToList();
    });

    private static IEnumerable<Play> DoublePlaySituations => Grounders.Value.Where(p => p.Entry is { OutsBefore: < 2, BaseFirstBefore: true });

    /// <summary>送球の行き先の塁（悪送球は塁の先へ抜けるので、一番近い塁で見る）。</summary>
    private static int BaseOf(BallSegment b)
    {
        var field = new FieldGeometry();
        double D(Vector3D p) => Math.Sqrt(Math.Pow(b.To.X - p.X, 2) + Math.Pow(b.To.Z - p.Z, 2));
        return new[] { (4, D(new Vector3D(0, 0, 0))), (1, D(field.FirstBase)), (2, D(field.SecondBase)), (3, D(field.ThirdBase)) }.MinBy(x => x.Item2).Item1;
    }

    [Fact]
    public void ErrorsHappenOnTheThrowTheDefenseWouldHaveMade()
    {
        var infield = DoublePlaySituations.Where(p => p.FirstThrow is { FromRole: FieldPosition.Shortstop or FieldPosition.ThirdBase or FieldPosition.SecondBase or FieldPosition.Pitcher }).ToList();
        var outs = infield.Where(p => !p.Error && p.Entry.OutsThisPa > 0).ToList();
        var errors = infield.Where(p => p.Error).ToList();
        Assert.True(errors.Count > 60, $"送球エラーが少なすぎる {errors.Count}");
        double Second(List<Play> l) => (double)l.Count(p => BaseOf(p.FirstThrow!) == 2) / l.Count;
        // 送球先の割合は、エラーになった打席とならなかった打席でほぼ同じ（一塁なら拾い直してアウトにできる逸れが、二塁では間に合わないぶん少し高い）
        Assert.True(Math.Abs(Second(errors) - Second(outs)) < 0.20, $"二塁へ投げた割合: アウト {Second(outs):P0}（{outs.Count}本）・エラー {Second(errors):P0}（{errors.Count}本）");
        Assert.All(errors, p => Assert.Equal(p.Entry.ErrorThrowBase, BaseOf(p.FirstThrow!)));
    }

    [Fact]
    public void WithNobodyOn_ErrorsStayAtFirst()
    {
        var alone = Grounders.Value.Where(p => p.Error && p.Entry is { BaseFirstBefore: false, BaseSecondBefore: false, BaseThirdBefore: false }).ToList();
        Assert.True(alone.Count > 60);
        Assert.All(alone, p => Assert.Equal(1, p.Entry.ErrorThrowBase));
    }

    [Fact]
    public void ErrorAtSecond_LeavesEveryoneSafe_AndGoesPastTheFielderCoveringTheBag()
    {
        var plays = DoublePlaySituations.Where(p => p.Entry.ErrorThrowBase == 2).ToList();
        Assert.True(plays.Count(p => p.Entry.ErrorKind == FieldingErrorKind.Throw) > 25 && plays.Count(p => p.Entry.ErrorKind == FieldingErrorKind.Receive) > 10,
            "二塁への悪送球と、二塁で落とすエラーの両方が起きていない");
        Assert.All(plays, p =>
        {
            var e = p.Entry;
            var label = $"{e.Inning}回 {e.OutsBefore}死 {e.BatterName} {e.ErrorKind}";
            Assert.True(e.Result == PlateAppearanceResult.ReachedOnError && e.OutsThisPa == 0, label + " だれかがアウトになっている");
            var thrown = p.FirstThrow!;
            // 逸れた送球が抜けていく相手・届いた送球を落とす相手＝二塁に入った野手（投げた本人ではない）
            var receiver = e.ErrorKind == FieldingErrorKind.Receive ? thrown.ToRole : p.Timeline.Ball.First(b => b.MissedBy is not null).MissedBy;
            Assert.True(receiver is FieldPosition.SecondBase or FieldPosition.Shortstop && receiver != thrown.FromRole, $"{label} 受け手 {receiver}");
            Assert.Equal(DoublePlayPivots.For(thrown.FromRole), receiver);
            // 失策は、逸れたら投げた野手・落としたら受けた野手に付く
            Assert.Equal(e.ErrorKind == FieldingErrorKind.Receive ? receiver : thrown.FromRole, e.FieldedBy);
            // 受け手は、球が塁を通るときにはもう塁にいる
            var play = PlayTimelineAdapter.ToPlaybackPlay(p.Timeline);
            var second = new FieldGeometry().SecondBase;
            var passAt = e.ErrorKind == FieldingErrorKind.Receive ? thrown.T1 : p.Timeline.Judgements.First(j => j.Kind == JudgementKind.Error).T;
            var at = PlaybackEvaluator.FielderAt(play, receiver!.Value, passAt).Pos;
            Assert.True(Math.Sqrt(Math.Pow(at.X - second.X, 2) + Math.Pow(at.Y - second.Z, 2)) < 1.6, $"{label} 球が来たとき受け手が二塁にいない");
        });
    }

    /// <summary>自分で塁を踏む併殺の送球が逸れたときは、先の走者はアウトのまま打者だけが生きる。</summary>
    [Fact]
    public void ErrorAfterSteppingOnTheBag_KeepsTheForceOut()
    {
        var plays = DoublePlaySituations.Where(p => p.Entry.ThrowErrors.Any() && p.Entry.OutsThisPa == 1
            && p.Timeline.Ball.Any(b => b.Kind == BallSegmentKind.Carry && b.ToBase is "second" or "third")).ToList();
        Assert.True(plays.Count > 3, $"塁を踏んだ後の悪送球が起きていない {plays.Count}");
        Assert.All(plays, p => Assert.Equal(PlateAppearanceResult.InPlayOut, p.Entry.Result));
        // 逸れるからといって、踏んでから投げるまでを待たない（以前は打者より遅く着くまで中央1.5秒持っていた）
        var waits = plays.Select(p => p.FirstThrow!.T0 - p.Timeline.Ball.First(b => b.Kind == BallSegmentKind.Carry && b.ToBase is "second" or "third").T1).OrderBy(x => x).ToList();
        Assert.True(waits[^1] < 1.3, $"踏んでから投げるまで 中央 {waits[waits.Count / 2]:F2}秒・最大 {waits[^1]:F2}秒");
    }

    [Theory]
    [InlineData(true, 2, false)]
    [InlineData(false, 1, false)]
    public void Choice_ReadsTheFirstThrowFromTheRunnersMoves(bool forced, int toBase, bool steps)
    {
        var runner = new KokoSim.Engine.Players.Player();
        var moves = new List<RunnerMove> { new(runner, 1, 2, forced) { Force = forced } };
        Assert.Equal(new InfieldErrorThrow.Choice(toBase, steps), InfieldErrorThrow.ChoiceOf(moves, batterSafeOnFc: false));
    }

    [Fact]
    public void Choice_KnowsWhenTheFielderStepsOnTheBase_OrThrowsHome()
    {
        var runner = new KokoSim.Engine.Players.Player();
        Assert.Equal(new InfieldErrorThrow.Choice(3, StepsOnBase: true),
            InfieldErrorThrow.ChoiceOf(new List<RunnerMove> { new(runner, 2, 3, true) { Force = true, SelfForceDoublePlayLead = true } }, false));
        Assert.Equal(new InfieldErrorThrow.Choice(2, StepsOnBase: true, NoThrow: true),
            InfieldErrorThrow.ChoiceOf(new List<RunnerMove> { new(runner, 1, 2, true) { Force = true, SelfForceDoublePlayLead = true, ForceOnly = true } }, true));
        Assert.Equal(new InfieldErrorThrow.Choice(4), InfieldErrorThrow.ChoiceOf(new List<RunnerMove> { new(runner, 3, 4, false) }, batterSafeOnFc: true));
        // 一塁へ投げているあいだに三塁走者が還っただけなら、送球は一塁
        Assert.Equal(new InfieldErrorThrow.Choice(1), InfieldErrorThrow.ChoiceOf(new List<RunnerMove> { new(runner, 3, 4, false) }, batterSafeOnFc: false));
    }
}
