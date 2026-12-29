using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Stats;

namespace KokoSim.Engine.Practice;

/// <summary>自校が戦った1試合の勝敗（練習試合の相手選びで見せる「前回の対戦」「今年度の勝敗」）。</summary>
/// <param name="Sequence">試合の通し番号（大きいほど最近）。</param>
/// <param name="Year">年度（YearIndex・1始まり）。</param>
public readonly record struct OpponentMeeting(
    int OpponentId, int Sequence, int Year, bool IsOfficial, int OwnRuns, int OpponentRuns)
{
    public bool Won => OwnRuns > OpponentRuns;
    public bool Lost => OwnRuns < OpponentRuns;
}

/// <summary>
/// いまの自校が戦った全試合の勝敗。源は選手分析の台帳（<see cref="AnalyticsEventStore"/>）＝公式戦も練習試合も全部残り、
/// 試合エンジンの版が上がっても消えない（再生データの台帳は版が変わると捨てるので使わない）。転任前の学校の試合は入らない。
/// </summary>
public static class OpponentMeetings
{
    /// <summary>古い順。</summary>
    public static IReadOnlyList<OpponentMeeting> Of(AnalyticsEventStore store)
    {
        var list = new List<OpponentMeeting>();
        foreach (var g in store.Games)
        {
            var h = g.Header;
            if (h.SchoolId != MatchRecordBook.ManagerKey) continue;
            int away = 0, home = 0;
            foreach (var line in g.Runs)
            {
                if (line.IsAway) away += line.Scored;
                else home += line.Scored;
            }
            list.Add(new OpponentMeeting(h.OpponentId, h.Sequence, h.Year, h.IsOfficial,
                h.ManagerIsAway ? away : home, h.ManagerIsAway ? home : away));
        }
        return list;
    }

    /// <summary>相手校ごとの、いちばん新しい対戦。</summary>
    public static IReadOnlyDictionary<int, OpponentMeeting> LatestByOpponent(IEnumerable<OpponentMeeting> meetings)
    {
        var latest = new Dictionary<int, OpponentMeeting>();
        foreach (var m in meetings)
            if (!latest.TryGetValue(m.OpponentId, out var known) || m.Sequence > known.Sequence)
                latest[m.OpponentId] = m;
        return latest;
    }

    /// <summary>その年度の練習試合（古い順）。</summary>
    public static IReadOnlyList<OpponentMeeting> PracticeOf(IEnumerable<OpponentMeeting> meetings, int year)
        => meetings.Where(m => !m.IsOfficial && m.Year == year).ToList();
}
