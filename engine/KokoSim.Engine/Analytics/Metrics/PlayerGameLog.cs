using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Analytics.Events;
using KokoSim.Engine.Season;

namespace KokoSim.Engine.Analytics.Metrics;

/// <summary>1試合ぶんの投球の行（登板の記録・issue #1960）。</summary>
public sealed record PitchingGameLine
{
    /// <summary>先発（相手の最初の打席で投げた）か。</summary>
    public bool Started { get; init; }
    public int Outs { get; init; }
    /// <summary>投げた球の数（ピッチアウトも数える＝実際の球数）。</summary>
    public int Pitches { get; init; }
    public int Hits { get; init; }
    public int StrikeOuts { get; init; }
    /// <summary>与四球＋与死球。</summary>
    public int WalksAndHitBatters { get; init; }
    public int Runs { get; init; }
    public int EarnedRuns { get; init; }
}

/// <summary>1試合ぶんの行（直近の試合・登板の記録。issue #1969・#1960）。打者・投手として出ていなければその側は null。</summary>
public sealed record PlayerGameLogRow
{
    public int Year { get; init; }
    public int Month { get; init; }
    public int Day { get; init; }
    /// <summary>大会種別（練習試合は null）。</summary>
    public TournamentKind? Kind { get; init; }
    public string RoundName { get; init; } = "";
    public string OpponentName { get; init; } = "";
    /// <summary>本人のチームの得点・相手の得点（本人の側のボックススコアの得点の合計）。</summary>
    public int OwnRuns { get; init; }
    public int OpponentRuns { get; init; }
    public BattingCounts? Batting { get; init; }
    public PitchingGameLine? Pitching { get; init; }
}

/// <summary>選手の試合ごとの行を作る（範囲だけを見る。切り口は掛けない）。</summary>
public static class PlayerGameLog
{
    /// <summary>
    /// その試合に <paramref name="isMember"/> の選手が出たか（打席か投球が1つでもあれば出場とみなす。<see cref="Build"/> と同じ判定）。
    /// 在籍しているだけの試合は含めない（選手分析の大会別の選択肢に使う・#3016）。
    /// </summary>
    public static bool Participated(GameEventLog g, int school, System.Func<int, bool> isMember)
    {
        var away = (g.Header.SchoolId == school) == g.Header.ManagerIsAway;
        foreach (var p in g.PlateAppearances)
        {
            if (p.IsTop == away)
            {
                if (p.IsResolved && p.BatterId is { } b && isMember(b)) return true;
                continue;
            }
            if (p.IsResolved && p.PitcherId is { } pid && isMember(pid)) return true;
            foreach (var x in p.Pitches) if (x.PitcherId is { } xid && isMember(xid)) return true;
        }
        return false;
    }

    /// <summary>出場した試合を新しい順に。<paramref name="limit"/> を超える古い試合は落とす。</summary>
    public static IReadOnlyList<PlayerGameLogRow> Build(AnalyticsEventStore store, AnalyticsQuery q, int limit = int.MaxValue)
    {
        var (school, id) = (q.Player.SchoolId, q.Player.PlayerId);
        var rows = new List<(GameEventLog Game, int Index, PlayerGameLogRow Row)>();
        var index = 0;
        foreach (var g in store.Games)
        {
            index++;
            if (!q.Scope.Includes(g) || !g.Header.CountsFor(school)) continue;
            var away = (g.Header.SchoolId == school) == g.Header.ManagerIsAway;

            var batted = g.PlateAppearances.Where(p => p.IsResolved && p.IsTop == away && p.BatterId == id).ToList();
            var defense = g.PlateAppearances.Where(p => p.IsTop != away).ToList();
            var pitchesThrown = defense.Sum(pa => pa.Pitches.Count(x => x.PitcherId == id));
            var faced = defense.Where(p => p.IsResolved && p.PitcherId == id).ToList();
            var pitched = pitchesThrown > 0 || faced.Count > 0;
            if (batted.Count == 0 && !pitched) continue;

            int scored = 0, allowed = 0, earned = 0, own = 0, opp = 0;
            foreach (var l in g.Runs)
            {
                if (l.IsAway == away) own += l.Scored; else opp += l.Scored;
                if (l.IsAway == away && l.PlayerId == id) { scored += l.Scored; allowed += l.Allowed; earned += l.EarnedAllowed; }
            }

            PitchingGameLine? pitching = null;
            if (pitched)
            {
                var first = defense.FirstOrDefault();
                var starter = MetricInputs.StarterOf(first);
                var outs = faced.Sum(p => p.Outs)
                    + g.BaseRunning.Count(s => s.IsTop != away && s.PitcherId == id && !s.Success)
                    + g.RunnerOuts.Count(o => o.IsTop != away && o.PitcherId == id);
                var counts = BattingCounts.From(faced);
                pitching = new PitchingGameLine
                {
                    Started = starter == id, Outs = outs, Pitches = pitchesThrown, Hits = counts.Hits, StrikeOuts = counts.StrikeOuts,
                    WalksAndHitBatters = counts.Walks + counts.HitByPitches, Runs = allowed, EarnedRuns = earned,
                };
            }

            rows.Add((g, index, new PlayerGameLogRow
            {
                Year = g.Header.Year, Month = g.Header.Month, Day = g.Header.Day, Kind = g.Header.Kind,
                RoundName = g.Header.RoundName, OpponentName = g.Header.OpponentName, OwnRuns = own, OpponentRuns = opp,
                Batting = batted.Count > 0 ? BattingCounts.From(batted, 1) with { Runs = scored } : null,
                Pitching = pitching,
            }));
        }
        return rows.OrderByDescending(r => r.Game.Header.Year).ThenByDescending(r => r.Game.Header.Sequence).ThenByDescending(r => r.Index)
            .Take(limit).Select(r => r.Row).ToList();
    }
}
