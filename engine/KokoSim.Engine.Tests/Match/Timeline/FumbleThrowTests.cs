using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Fielding;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Match.Timeline;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Timeline;

/// <summary>
/// 弾いた球を拾ってから投げるまで（issue #3641・表示専用）。以前は拾い終わりと投げ始めが同じ時刻で、投げる動きより先に球が飛び出した。
/// </summary>
public sealed class FumbleThrowTests
{
    /// <summary>守備ビューの送球の収録が、球を離すまでに要る秒（45mまで 0.76秒・速回しの上限 1.6倍。<c>DuelStageRig.FieldThrowAnchors</c>）。</summary>
    private const double NeededSeconds = 0.76 / 1.6;

    private sealed record Pick(PlayLogEntry Entry, BallSegment Drop, BallSegment Throw);

    /// <summary>実際の試合で、内野手が弾いた（または落とした）球を自分で拾って投げたプレー。</summary>
    private static List<Pick> Picks()
    {
        var list = new List<Pick>();
        foreach (var e in AllFiftyTimelineGames.Plays(400))
        {
            if (e.Timeline is not { InfieldFumbleAt: { } at } tl) continue;
            var k = tl.Ball.ToList().FindIndex(b => b.Kind == BallSegmentKind.Roll && Math.Abs(b.T0 - at) < 1e-6);
            if (k < 0) continue;
            var thrown = tl.Ball.Skip(k + 1).FirstOrDefault(b => b.Kind == BallSegmentKind.Throw);
            if (thrown is not null && thrown.FromRole == tl.Ball[k].FromRole) list.Add(new Pick(e, tl.Ball[k], thrown));
        }
        return list;
    }

    [Fact]
    public void AfterPickingItUp_ThereIsTimeToThrow()
    {
        var picks = Picks();
        Assert.True(picks.Count(p => p.Entry.ErrorKind is null) >= 40, "弾いて一塁アウトが少ない");
        Assert.True(picks.Count(p => p.Entry.ErrorKind == FieldingErrorKind.Receive) >= 20, "一塁手の捕り損ねが少ない");
        foreach (var p in picks)
            Assert.True(p.Throw.T0 - p.Drop.T1 >= NeededSeconds, $"{p.Entry.Timeline!.Result} 拾ってから {p.Throw.T0 - p.Drop.T1:F2} 秒で投げる");
    }

    [Fact]
    public void ABobbledOut_DropsAtHisFeet_AndStillTakesAMomentToPickUp()
    {
        foreach (var p in Picks().Where(p => p.Entry.ErrorKind is null))
        {
            var d = Math.Sqrt(Math.Pow(p.Drop.To.X - p.Drop.From.X, 2) + Math.Pow(p.Drop.To.Z - p.Drop.From.Z, 2));
            Assert.True(d <= 0.8 + 1e-6, $"足元から {d:F1}m こぼれた");
            Assert.InRange(p.Drop.T1 - p.Drop.T0, 0.55, 0.80);   // 弾いた瞬間に手の中へ戻らない
            // 体の前（打球の来た側）へ落とす＝振り返って拾わない
            Assert.True(Math.Sqrt(p.Drop.To.X * p.Drop.To.X + p.Drop.To.Z * p.Drop.To.Z) <= Math.Sqrt(p.Drop.From.X * p.Drop.From.X + p.Drop.From.Z * p.Drop.From.Z) + 1e-6);
        }
    }

    /// <summary>絵を変えても、投げ始め・届く時刻・アウトの時刻は判定のまま。</summary>
    [Fact]
    public void ABobbledOut_KeepsTheVerdictClock()
    {
        foreach (var p in Picks().Where(p => p.Entry.ErrorKind is null))
        {
            var tl = p.Entry.Timeline!;
            Assert.Equal(tl.Judgements.First(j => j.Label == "打" && j.Kind == JudgementKind.Out).T, p.Throw.T1, 6);
        }
    }
}
