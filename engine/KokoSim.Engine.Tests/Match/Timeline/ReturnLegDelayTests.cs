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
            Judgements = new List<JudgementEvent> { new() { Label = "打", Kind = JudgementKind.Error, T = 4.45 } },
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

    [Fact]
    public void ThrowToTheHomeSpot_DoesNotHoldTheReturn()
    {
        // 投手がマウンド（定位置）へ返球を受けるだけなら、戻りは遅らせない
        var src = Make(throwArrive: 6.4, returnT0: 4.75) with
        {
            Ball = new List<BallSegment>
            {
                new() { Kind = BallSegmentKind.Throw, T0 = 4.8, T1 = 6.4, From = new TimelinePoint(0, 90), To = SsHome,
                        FromRole = FieldPosition.CenterField, ToRole = FieldPosition.Shortstop },
            },
        };
        Assert.Same(src, TimelineBuilder.DelayReturnLegsPastThrows(src));
    }

    /// <summary>打球の後ろへ回り込んでいた受け手は、途中でやめて、送球が着く前に塁へ入る（issue #3677 の検査で見つかった）。</summary>
    [Fact]
    public void ReceiverStillChasing_TurnsBack_AndBeatsTheThrow()
    {
        var src = Make(throwArrive: 6.4, returnT0: 9.0) with
        {
            Moves = new List<FielderMove> { new() { Role = FieldPosition.Shortstop, T0 = 1.5, T1 = 6.0, To = new TimelinePoint(-10.0, 55.0), Task = FielderTask.Chase } },
        };
        var tl = TimelineBuilder.BringReceiversBackInTime(src); var p = PositionAt(tl, FieldPosition.Shortstop, 6.4);
        Assert.True(System.Math.Abs(p.X - SecondBag.X) + System.Math.Abs(p.Z - SecondBag.Z) < 0.5, $"塁に居ない ({p.X:F1},{p.Z:F1})");
        Assert.Equal(2, tl.Moves.Count); Assert.Equal(1.5, tl.Moves[0].T0, 6);
        // 失策の付かないプレーも、外野手からの送球なら同じ（issue #3707）。内野手からの送球は変えない
        var clean = src with { Judgements = new List<JudgementEvent>() }; var c = PositionAt(TimelineBuilder.BringReceiversBackInTime(clean), FieldPosition.Shortstop, 6.4);
        Assert.True(System.Math.Abs(c.X - SecondBag.X) + System.Math.Abs(c.Z - SecondBag.Z) < 0.5, $"失策なしで塁に居ない ({c.X:F1},{c.Z:F1})");
        var fromInfield = clean with { Ball = clean.Ball.Select(b => b.Kind == BallSegmentKind.Throw ? b with { FromRole = FieldPosition.ThirdBase } : b).ToList() };
        Assert.Same(fromInfield.Moves, TimelineBuilder.BringReceiversBackInTime(fromInfield).Moves);
        var onTime = Make(throwArrive: 6.4, returnT0: 9.0); Assert.Same(onTime, TimelineBuilder.BringReceiversBackInTime(onTime));
    }

    [Fact]
    public void PlayWithoutError_IsUntouched()
    {
        var src = Make(throwArrive: 6.4, returnT0: 4.75) with { Judgements = new List<JudgementEvent>() };
        Assert.Same(src, TimelineBuilder.DelayReturnLegsPastThrows(src));
    }

    private static TimelinePoint PositionAt(PlayTimeline tl, FieldPosition role, double t)
    {
        var pos = tl.FielderStarts is { } st && st.TryGetValue(role, out var s0) ? s0 : new TimelinePoint(0, 0);
        FielderMove? cur = null;
        foreach (var m in tl.Moves.Where(m => m.Role == role).OrderBy(m => m.T0))
        {
            if (m.T0 > t) break;
            if (cur is not null) pos = cur.To;
            cur = m;
        }
        if (cur is null) return pos;
        if (t >= cur.T1 || cur.T1 <= cur.T0) return cur.To;
        var u = (t - cur.T0) / (cur.T1 - cur.T0);
        return new TimelinePoint(pos.X + (cur.To.X - pos.X) * u, pos.Z + (cur.To.Z - pos.Z) * u);
    }

    // 実試合のエラーのプレー（内野手のトンネル・外野手のファンブル＋中継を含む）で、
    // 塁で受ける野手は送球の到達時刻に塁の近くに居る
    [Fact]
    public void RealErrorPlays_ReceiverIsNearTheBaseWhenTheThrowArrives()
    {
        var checkedThrows = 0;
        var bad = new List<string>();
        foreach (var e in AllFiftyTimelineGames.Plays(400))
        {
            var tl = e.Timeline;
            if (tl is null || !tl.Judgements.Any(j => j.Kind == JudgementKind.Error)) continue;
            foreach (var b in tl.Ball)
            {
                if (b.Kind != BallSegmentKind.Throw || b.ToRole is not { } role || b.ToBase is null) continue;
                var home = tl.FielderStarts is { } st && st.TryGetValue(role, out var h) ? h : b.To;
                var p = PositionAt(tl, role, b.T1);
                var d = System.Math.Sqrt((p.X - b.To.X) * (p.X - b.To.X) + (p.Z - b.To.Z) * (p.Z - b.To.Z));
                checkedThrows++;
                if (d > 3.0 && System.Math.Sqrt((home.X - b.To.X) * (home.X - b.To.X) + (home.Z - b.To.Z) * (home.Z - b.To.Z)) > 3.0)
                    bad.Add($"{role}->{b.ToBase} t={b.T1:F2} d={d:F1}");
            }
        }
        // 確かめた送球の数に下限を付ける（実測612・半分ほど）。三塁手も対象（#3002-1: 三塁へ入るカバーが無かった失策のプレー）。
        Assert.True(checkedThrows >= 300, $"確かめた送球が少なすぎる: {checkedThrows}");
        Assert.True(bad.Count == 0, string.Join("\n", bad.Take(10)) + $"\n(計{bad.Count}/{checkedThrows})");
    }
}
