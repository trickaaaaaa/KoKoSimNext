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

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>二塁・三塁で送球と競った走者は、セーフでもアウトでも滑り込む（issue #3612）。封殺・余裕のセーフ・送球の無い進塁は今のまま。</summary>
public sealed class ContestedSlidesTests
{
    private static readonly TimelinePoint First = new(19.4, 19.4), Second = new(0, 38.8), Third = new(-19.4, 19.4), Right = new(30, 70), Away = new(-15, 25);

    /// <summary>一塁走者が三塁まで進み、外野から三塁へ送球が来るプレー。</summary>
    private static PlayTimeline ToThird(double throwBehind, bool outAtThird = false, bool withThrow = true) => new()
    {
        Duration = 10, Result = "ライト前ヒット", ResolvedAt = 4,
        Ball = withThrow
            ? new[] { Throw(7.5 + throwBehind, "third", Third, FieldPosition.RightField, FieldPosition.ThirdBase),
                      new BallSegment { Kind = BallSegmentKind.Throw, T0 = 9.0, T1 = 9.5, From = Third, To = Away, FromRole = FieldPosition.ThirdBase, ToRole = FieldPosition.Pitcher } }
            : Array.Empty<BallSegment>(),
        Moves = new[] { Cover(FieldPosition.ThirdBase, Third) },
        Runners = new[]
        {
            Leg("打", 1.0, 5.0, new(0, 0), First),
            Leg("走1", 0.5, 4.0, First, Second),
            Leg("走1", 4.0, 7.5, Second, Third) with { OutAtEnd = outAtThird },
        },
    };

    private static BallSegment Throw(double at, string bag, TimelinePoint to, FieldPosition from, FieldPosition by) =>
        new() { Kind = BallSegmentKind.Throw, T0 = at - 2, T1 = at, From = Right, To = to, FromRole = from, ToRole = by, ToBase = bag };

    private static FielderMove Cover(FieldPosition role, TimelinePoint to) => new() { Role = role, T0 = 1, T1 = 3, To = to, Task = FielderTask.CoverBase };

    private static RunnerLeg Leg(string label, double t0, double t1, TimelinePoint from, TimelinePoint to) => new() { Label = label, T0 = t0, T1 = t1, From = from, To = to };

    private static double Dist(TimelinePoint a, TimelinePoint b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    [Theory]
    [InlineData(0.2, false, true)]
    [InlineData(0.55, false, true)]
    [InlineData(0.65, false, false)]   // 余裕のセーフは立って入る
    [InlineData(2.0, false, false)]
    [InlineData(-0.3, true, true)]
    public void RunnerSlides_WhenTheThrowIsClose(double throwBehind, bool caught, bool slides)
    {
        var after = ContestedSlides.Apply(ToThird(throwBehind, caught));
        Assert.Equal(slides, after.Runners[2].Slide);
        Assert.False(after.Runners[0].Slide);
        Assert.False(after.Runners[1].Slide);   // 二塁は回っただけ
    }

    /// <summary>セーフは、着いた瞬間に「セーフ」と塁審の動作を出す。アウトと、もう判定があるセーフには足さない。</summary>
    [Fact]
    public void SafeSlide_GetsTheCall()
    {
        var call = Assert.Single(ContestedSlides.Apply(ToThird(0.2)).Judgements);
        Assert.Equal((JudgementKind.Safe, "走1", 7.5, true), (call.Kind, call.Label, call.T, call.BaseCall));
        Assert.Empty(ContestedSlides.Apply(ToThird(-0.3, outAtThird: true)).Judgements);
        Assert.Empty(ContestedSlides.Apply(ToThird(2.0)).Judgements);
        var close = ToThird(0.1) with { Judgements = new[] { new JudgementEvent { Label = "走1", T = 7.5, Kind = JudgementKind.Safe, CloseCall = true } } };
        Assert.Single(ContestedSlides.Apply(close).Judgements);
    }

    [Fact]
    public void NoThrow_NoSlide() => Assert.DoesNotContain(ContestedSlides.Apply(ToThird(0, withThrow: false)).Runners, r => r.Slide);

    /// <summary>受け手はベースの向こうで捕り、次の送球もそこから始まる。時刻と走者の行き先は変えない。</summary>
    [Fact]
    public void ReceiverStandsPastTheBag_AndTheBallStaysConnected()
    {
        var before = ToThird(0.2);
        var after = ContestedSlides.Apply(before);
        var stand = after.Moves.Single().To;
        Assert.Equal(TimelineBuilder.StealReceiverPastBagM, Dist(stand, Third), 6);
        Assert.True(Dist(stand, Second) > Dist(Third, Second), "走者の来る側に立っている");
        Assert.Equal(stand, after.Ball[0].To);
        Assert.Equal(stand, after.Ball[1].From);
        Assert.Equal(before.Ball[1].To, after.Ball[1].To);
        Assert.Equal(before.Ball.Select(b => (b.T0, b.T1)), after.Ball.Select(b => (b.T0, b.T1)));
        Assert.Equal(before.Runners.Select(r => (r.T0, r.T1, r.To, r.OutAtEnd)), after.Runners.Select(r => (r.T0, r.T1, r.To, r.OutAtEnd)));
    }

    /// <summary>封殺になる場面（一塁走者が二塁へ・打者も走っている）では、アウトでもセーフでも変えない。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ForcePlay_IsLeftAlone(bool caught)
    {
        var t = new PlayTimeline
        {
            Duration = 8, Result = "ショートゴロ", ResolvedAt = 4,
            Ball = new[] { Throw(4.1, "second", Second, FieldPosition.Shortstop, FieldPosition.SecondBase) },
            Moves = new[] { Cover(FieldPosition.SecondBase, Second) },
            Runners = new[] { Leg("打", 1.0, 5.0, new(0, 0), First), Leg("走1", 0.0, 0.8, First, new(17, 21.8)), Leg("走1", 0.8, 4.0, new(17, 21.8), Second) with { OutAtEnd = caught, Force = caught } },
        };
        Assert.Same(t, ContestedSlides.Apply(t));
    }

    /// <summary>同じ一塁走者でも、フライを捕られたあとのタッチアップは封殺でない＝競れば滑り込む。</summary>
    [Fact]
    public void TagUpToSecond_Slides()
    {
        var t = new PlayTimeline
        {
            Duration = 9, Result = "センターフライ", ResolvedAt = 4, CatchMarginSeconds = 0.5,
            Ball = new[] { Throw(8.0, "second", Second, FieldPosition.CenterField, FieldPosition.Shortstop) },
            Moves = new[] { Cover(FieldPosition.Shortstop, Second) },
            Runners = new[] { Leg("打", 1.0, 5.0, new(0, 0), First), Leg("走1", 4.0, 7.8, First, Second) },
        };
        Assert.True(ContestedSlides.Apply(t).Runners[1].Slide);
    }

    [Fact]
    public void WildThrow_DoesNotCount()
    {
        var t = ToThird(0.2);
        t = t with { Ball = new[] { t.Ball[0] with { MissedBy = FieldPosition.ThirdBase, WildThrow = WildThrowStyle.Sail } } };
        Assert.Same(t, ContestedSlides.Apply(t));
    }

    /// <summary>実際の試合でも、二塁・三塁で競ったタッチプレーは必ず滑り込み、走者が着くまでのカメラはアウトでもセーフでも同じ。</summary>
    [Fact]
    public void RealGames_EveryContestedTagPlaySlides()
    {
        int safe = 0, caught = 0;
        for (var g = 0; g < 60; g++)
        {
            var rng = new Xoshiro256Random(0x3612UL + (ulong)g * 7919UL);
            var p = new MatchProgression(StrengthTeamFactory.Create(45, "A", rng.Fork(1)), StrengthTeamFactory.Create(55, "B", rng.Fork(2)),
                new GameContext { CaptureTimelines = true }, rng.Fork(3));
            while (p.Advance())
            {
                if (p.Current?.Play is not { } play) continue;
                foreach (var r in play.Runners)
                {
                    var s = r.Segs.Where(x => !x.WalkBack).LastOrDefault();
                    if (s is null || !s.Slide) { Assert.False(s is { OutAtEnd: true, Force: false, Returning: false } && IsThird(s.To) && ThrownTo(play, "third", s.T1), $"{play.Result}: 三塁のタッチアウトで滑っていない"); continue; }
                    if (s.OutAtEnd) caught++; else safe++;
                    var flip = play with { Runners = play.Runners.Select(q => q with { Segs = q.Segs.Select(x => x.Slide ? x with { OutAtEnd = !x.OutAtEnd } : x).ToArray() }).ToArray() };
                    var a = CameraPlanBuilder.Build(play);
                    var b = CameraPlanBuilder.Build(flip);
                    for (var t = 0.5; t < s.T1; t += 0.5) Assert.Equal(CameraEvaluator.ViewportAt(a, t), CameraEvaluator.ViewportAt(b, t));
                }
            }
        }
        Assert.True(safe >= 20 && caught >= 8, $"前提: 競ったプレーが足りない（セーフ{safe}・アウト{caught}）");
    }

    /// <summary>
    /// 受け手は、外して立つぶん遠くまで走っても、脚を速くしない（着く時刻を延ばす。球が先に届くならベースへ寄せる）。
    /// 実測（2027-01-01）: 時刻を延ばさずに外していたため、三塁手が秒速9.14m（上限8.53m）で走るプレーがあった。
    /// </summary>
    [Theory]
    [InlineData(3.0, 7.7, 0.5)]   // 球が来るまで余裕がある＝遅れて着いて、いつもの所に立つ
    [InlineData(7.7, 7.7, 0.0)]   // 球とほぼ同時に着く＝外すとまに合わないので、ベースに立つ
    public void Receiver_TakesLongerInsteadOfRunningFaster(double arrives, double ballAt, double past)
    {
        var before = ToThird(ballAt - 7.5) with { Moves = new[] { Cover(FieldPosition.ThirdBase, Third) with { T1 = arrives } }, FielderStarts = new Dictionary<FieldPosition, TimelinePoint> { [FieldPosition.ThirdBase] = new(-14.5, 24.0) } };
        var after = ContestedSlides.Apply(before);
        TimelinePoint from = new(-14.5, 24.0);
        Assert.Equal(past, Dist(after.Moves[0].To, Third), 6);
        Assert.Equal(after.Moves[0].To, after.Ball[0].To);
        Assert.True(after.Moves[0].T1 <= ballAt + 1e-9, "球より遅れて着いている");
        Assert.True(Speed(after.Moves[0], from) <= Speed(before.Moves[0], from) + 1e-9, "脚が速くなっている");
    }

    /// <summary>それた球を追い直す受け手は外さない（外すと、追う距離だけが伸びて脚が速くなる）。</summary>
    [Fact]
    public void ReceiverWhoChasesTheBall_StaysOnTheBag()
    {
        var t = ToThird(0.2);
        t = t with { Moves = new[] { t.Moves[0], new FielderMove { Role = FieldPosition.ThirdBase, T0 = 7.4, T1 = 8.1, To = new(-19.1, 24.7), Task = FielderTask.Chase } } };
        var after = ContestedSlides.Apply(t);
        Assert.Equal(t.Moves, after.Moves);
        Assert.True(after.Runners[2].Slide);
    }

    /// <summary>実際の試合でも、滑り込みのために受け手の脚が速くなるプレーは無く、ほとんどはいつもの所に立てる。</summary>
    [Fact]
    public void RealGames_ReceiverNeverRunsFaster()
    {
        int moved = 0, full = 0;
        for (var g = 0; g < 80; g++)
        {
            var rng = new Xoshiro256Random(0x3622UL + (ulong)g * 7919UL);
            var log = GameEngine.Play(StrengthTeamFactory.Create(45, "A", rng.Fork(1)), StrengthTeamFactory.Create(55, "B", rng.Fork(2)), new GameContext { CaptureTimelines = true }, rng.Fork(3)).Log;
            foreach (var t in log.Select(e => e.Timeline).OfType<PlayTimeline>())
            {
                var after = ContestedSlides.Apply(t);
                if (ReferenceEquals(t, after)) continue;
                for (var i = 0; i < t.Moves.Count; i++)
                {
                    var (m, n) = (t.Moves[i], after.Moves[i]);
                    if (Dist(m.To, n.To) < 1e-9) continue;
                    var from = Before(t, m); var run = Dist(from, m.To);
                    if (run < 0.05) continue;
                    moved++; if (Dist(m.To, n.To) > TimelineBuilder.StealReceiverPastBagM - 1e-6) full++;
                    Assert.True(Speed(n, from) <= Speed(m, from) + 1e-6, $"{t.Result}: {m.Role} の脚が {Speed(m, from):F2} → {Speed(n, from):F2} m/s");
                    Assert.DoesNotContain(after.Moves, x => x.Role == n.Role && x.T0 > n.T0 && x.T0 < n.T1 - 1e-9);
                }
            }
        }
        Assert.True(moved >= 40 && full >= moved * 0.9, $"いつもの所に立てたのは {moved} 件中 {full} 件");
    }

    private static double Speed(FielderMove m, TimelinePoint from) => Dist(from, m.To) / (m.T1 - m.T0);

    private static TimelinePoint Before(PlayTimeline t, FielderMove m) => t.Moves.Where(x => x.Role == m.Role && x.T0 < m.T0).OrderBy(x => x.T0).LastOrDefault()?.To ?? t.FielderStarts![m.Role];

    private static bool IsThird(PlaybackVec p) => p.X < -15 && Math.Abs(p.X + p.Y) < 1;

    private static bool ThrownTo(PlaybackPlay play, string bag, double at) => play.Ball.OfType<EndpointBallSegment>()
        .Any(b => b.Kind == BallSegmentKind.Throw && b.ToBase == bag && b.MissedBy is null && b.WildThrow is null && b.T1 > at - 2 && b.T1 < at + 0.6);
}
