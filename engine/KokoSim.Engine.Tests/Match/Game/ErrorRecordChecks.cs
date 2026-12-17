using System.Linq;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Match.Game;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

/// <summary>
/// 失策の記録が3か所で合うことの確かめ（issue #2360）: チーム計＝守備成績の個人の合計＝分析の記録（<see cref="FieldingEvent"/>）の
/// 野手ごとの数。悪送球が1件も起きない試合でも通ってしまうので、呼び出し側は返り値（走塁中の悪送球の打席数）が正であることも見る。
/// </summary>
internal static class ErrorRecordChecks
{
    /// <summary>1試合の失策の記録を確かめ、走塁中の悪送球（<see cref="PlayLogEntry.ThrowErrors"/>）が載った打席の数を返す。</summary>
    public static int AssertAgree(GameResult r)
    {
        Assert.Equal(r.AwayErrors, r.AwayFielding.Sum(l => l.Errors));
        Assert.Equal(r.HomeErrors, r.HomeFielding.Sum(l => l.Errors));
        var log = GameEventFactory.From(r, KokoSim.Engine.Tests.Saves.AnalyticsSavesTests.Header(0));
        // 表は先攻が打つ＝後攻の野手の失策
        foreach (var (lines, top) in new[] { (r.HomeFielding, true), (r.AwayFielding, false) })
            foreach (var line in lines.Where(l => l.SourceId is not null))
                Assert.Equal(line.Errors, log.Fielding.Count(f => f.IsTop == top && f.FielderId == line.SourceId));
        Assert.DoesNotContain(log.Fielding, f => f.FielderId is null);
        return r.Log.Count(e => e.ThrowErrors.Count > 0);
    }
}
