using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using KokoSim.Engine.Match.Timeline.Playback;
using KokoSim.Engine.Nation;
using Xunit;
using Xunit.Abstractions;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// 守備ビューに出る形（<see cref="ReturnWalks.Strip"/> の後）で、塁のカバーを実試合から見張る。
/// 外野からの送球が着くとき受け手がその塁に居る（issue #3707）・同じ塁で2人の体が重ならない（issue #3706）。
/// </summary>
public sealed class SecondBaseReceiverTests
{
    private readonly ITestOutputHelper _out;
    public SecondBaseReceiverTests(ITestOutputHelper output) => _out = output;

    private static readonly FieldPosition[] Infield =
        { FieldPosition.FirstBase, FieldPosition.SecondBase, FieldPosition.ThirdBase, FieldPosition.Shortstop, FieldPosition.Pitcher };

    private static IEnumerable<(string Id, PlayTimeline Tl, PlaybackPlay Play)> Plays(int games)
    {
        for (ulong g = 1; g <= (ulong)games; g++)
        {
            var rng = new Xoshiro256Random(g); var prog = new MatchProgression(StrengthTeamFactory.Create(50, "A", rng), StrengthTeamFactory.Create(50, "H", rng), new GameContext { CaptureTimelines = true }, g);
            while (prog.Advance())
                if (prog.PlayLog[^1].Timeline is { } tl && prog.Current?.Play is { } play) yield return ($"g{g}p{prog.PlayLog.Count}", tl, ReturnWalks.Strip(play));
        }
    }

    private static double Gap(PlaybackPlay p, FieldPosition who, double t, double x, double z)
    {
        var at = PlaybackEvaluator.FielderAt(p, who, t).Pos; return Math.Sqrt((at.X - x) * (at.X - x) + (at.Y - z) * (at.Y - z));
    }

    /// <summary>直す前は、センターのゴロのヒットの約6割で、球が着いたとき二塁の3m以内に誰もいなかった。</summary>
    [Fact]
    public void InGames_SomeoneIsAtTheBag_WhenAnOutfieldThrowArrives()
    {
        var second = 27.431 * Math.Sqrt(2.0); int throws = 0; var empty = new List<string>();
        foreach (var (id, tl, play) in Plays(120))
            foreach (var th in tl.Ball)
            {
                if (th.Kind != BallSegmentKind.Throw || th.FromRole is not (FieldPosition.LeftField or FieldPosition.CenterField or FieldPosition.RightField)) continue;
                if (Math.Abs(th.To.X) > 3.0 || Math.Abs(th.To.Z - second) > 3.0) continue;
                throws++; var gap = Infield.Min(f => Gap(play, f, th.T1, th.To.X, th.To.Z)); if (gap > 3.0) empty.Add($"{id} {th.FromRole} {gap:F1}m");
            }
        _out.WriteLine($"外野から二塁への送球 {throws}・誰もいない {empty.Count}");
        Assert.True(throws >= 800, "標本不足"); Assert.True(empty.Count == 0, $"誰もいない二塁へ投げている: {string.Join(" / ", empty.Take(8))}");
    }

    /// <summary>直す前は、二塁のすぐ上で打球を処理した野手と、カバーに来た野手が同じ所に立っていた（約90試合に1回）。</summary>
    [Fact]
    public void InGames_TwoInfielders_DoNotStandInTheSamePlace()
    {
        var overlaps = new List<string>(); var plays = 0;
        foreach (var (id, _, play) in Plays(260))
        {
            plays++; var end = Math.Min(play.Dur, Math.Max(play.ResAt + 1.5, play.Ball.Max(b => b.T1) + 0.6));
            for (var i = 0; i < Infield.Length; i++)
                for (var k = i + 1; k < Infield.Length; k++)
                {
                    var run = 0;
                    for (var t = 1.2; t < end && run < 5; t += 0.1) { var a = PlaybackEvaluator.FielderAt(play, Infield[i], t).Pos; run = Gap(play, Infield[k], t, a.X, a.Y) < 0.5 ? run + 1 : 0; }
                    if (run >= 5) overlaps.Add($"{id} {Infield[i]}と{Infield[k]}");
                }
        }
        _out.WriteLine($"{plays}プレー・重なり {overlaps.Count}"); Assert.True(overlaps.Count == 0, $"2人の体が重なる: {string.Join(" / ", overlaps)}");
    }

    /// <summary>定位置へ歩いて戻るだけの動きは出さず、塁へ入る動きは残す。エラーのプレーは何も消さない。</summary>
    [Fact]
    public void Strip_DropsOnlyTheWalkHome()
    {
        PlaybackMove chase = new(1.2, 3.0, new PlaybackVec(-2, 46)), cover = new(4.0, 5.0, new PlaybackVec(0, 38.8)), home = new(5.3, 6.6, new PlaybackVec(-10, 40));
        var play = new PlaybackPlay
        {
            Name = "", Dur = 8, Result = "", ResAt = 3.5, Ball = Array.Empty<PlaybackBallSegment>(),
            Moves = new Dictionary<FieldPosition, IReadOnlyList<PlaybackMove>> { [FieldPosition.Shortstop] = new[] { chase, cover, home } },
            Starts = new Dictionary<FieldPosition, PlaybackVec> { [FieldPosition.Shortstop] = new PlaybackVec(-10, 40) },
        };
        Assert.Equal(new[] { chase, cover }, ReturnWalks.Strip(play).Moves[FieldPosition.Shortstop]);
        var error = play with { Judgements = new[] { new PlaybackJudgement(3.5, JudgementKind.Error, false, "") } }; Assert.Same(error, ReturnWalks.Strip(error));
    }

    private static readonly TimelinePoint Bag = new(0, 27.431 * 1.41421356);

    /// <summary>ショートが二塁のすぐ横（1m）で拾い、セカンドがカバーに来る。送球は引数のとおり。</summary>
    private static PlayTimeline AtTheBag(TimelinePoint throwTo, FieldPosition receiver, string toBase)
        => new()
        {
            Duration = 8.0, Result = "", ResolvedAt = 3.0, Judgements = new List<JudgementEvent>(),
            FielderStarts = new Dictionary<FieldPosition, TimelinePoint> { [FieldPosition.Shortstop] = new(-9, 40), [FieldPosition.SecondBase] = new(10, 42) },
            Ball = new List<BallSegment>
            {
                new() { Kind = BallSegmentKind.Throw, T0 = 3.0, T1 = 3.8, From = new TimelinePoint(-1, Bag.Z), To = throwTo, FromRole = FieldPosition.Shortstop, ToRole = receiver, ToBase = toBase },
            },
            Moves = new List<FielderMove>
            {
                new() { Role = FieldPosition.Shortstop, T0 = 1.2, T1 = 2.4, To = new TimelinePoint(-1, Bag.Z), Task = FielderTask.FieldBall },
                new() { Role = FieldPosition.SecondBase, T0 = 1.2, T1 = 2.8, To = Bag, Task = FielderTask.CoverBase },
            },
        };

    private static double FromBag(FielderMove m) => Math.Sqrt((m.To.X - Bag.X) * (m.To.X - Bag.X) + (m.To.Z - Bag.Z) * (m.To.Z - Bag.Z));

    [Fact]
    public void Cover_StopsShort_WhenAMateIsAlreadyAtTheBag_AndKeepsHisPace()
    {
        var src = AtTheBag(new TimelinePoint(19.4, 19.4), FieldPosition.FirstBase, "first"); var cover = TimelineBuilder.KeepCoverOffTakenBag(src, new FieldGeometry()).Moves.Single(m => m.Role == FieldPosition.SecondBase);
        Assert.Equal(2.0, FromBag(cover), 1);
        var full = Math.Sqrt(100 + (42 - Bag.Z) * (42 - Bag.Z)); Assert.Equal(full / 1.6, (full - 2.0) / (cover.T1 - cover.T0), 1);   // 走る速さは同じ
    }

    /// <summary>二塁へ送球が来るとき（封殺・併殺）は、すぐ横に味方が居ても、受ける野手はベースに入る。</summary>
    [Fact]
    public void Cover_StaysOnTheBag_WhenHeReceivesTheThrow()
    {
        var src = AtTheBag(Bag, FieldPosition.SecondBase, "second"); Assert.Same(src, TimelineBuilder.KeepCoverOffTakenBag(src, new FieldGeometry()));
    }

    /// <summary>同じ塁に2人がカバーに入るなら、止まるのは片方だけ（球が来るなら受けないほう、来ないなら後から着くほう）。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TwoCovers_OnlyOneStopsShort(bool ballComes)
    {
        var src = ballComes ? AtTheBag(Bag, FieldPosition.SecondBase, "second") : AtTheBag(new TimelinePoint(19.4, 19.4), FieldPosition.FirstBase, "first");
        src = src with { Moves = new List<FielderMove> { new() { Role = FieldPosition.Shortstop, T0 = 1.2, T1 = 2.4, To = Bag, Task = FielderTask.CoverBase }, src.Moves[1] } };
        var tl = TimelineBuilder.KeepCoverOffTakenBag(src, new FieldGeometry()); var onBag = tl.Moves.Where(m => FromBag(m) < 0.5).Select(m => m.Role).ToList();
        Assert.Equal(new[] { ballComes ? FieldPosition.SecondBase : FieldPosition.Shortstop }, onBag);
    }
}
