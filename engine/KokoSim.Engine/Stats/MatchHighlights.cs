using System;
using System.Collections.Generic;

namespace KokoSim.Engine.Stats;

/// <summary>
/// 監督が率いた公式戦の台帳（<see cref="MatchRecordBook"/>）から「自慢の試合」を引く純関数（記録の画面のカード・設計書06 §3.8）。
/// 渡す並びは古い順。同じ数字なら新しいほうを採る。
/// </summary>
public static class MatchHighlights
{
    /// <summary>勝った試合のうち、いちばん点を取った試合。同じ得点なら失点の少ないほう。1つも勝っていなければ null。</summary>
    public static MatchRecord? HighestScoringWin(IEnumerable<MatchRecord> records)
    {
        MatchRecord? best = null;
        foreach (var r in records)
        {
            if (!r.Won) continue;
            if (best is not null && (r.OwnRuns < best.OwnRuns
                || (r.OwnRuns == best.OwnRuns && r.OpponentRuns > best.OpponentRuns))) continue;
            best = r;
        }
        return best;
    }

    /// <summary>いちばん長い連勝と、その最後の試合。引き分けは連勝を切らない（数にも入れない）。</summary>
    public static (int Length, MatchRecord? Last) LongestWinStreak(IEnumerable<MatchRecord> records)
    {
        var run = 0;
        (int Length, MatchRecord? Last) best = (0, null);
        foreach (var r in records)
        {
            if (r.Lost) run = 0;
            if (!r.Won) continue;
            run++;
            if (run >= best.Length) best = (run, r);
        }
        return best;
    }

    /// <summary>
    /// いちばん勝った年と、その勝ち数。年の数え方（暦年か年度か）は呼び出し側が <paramref name="yearOf"/> で渡す
    /// ＝暦の起点を engine は持たない（不変条件#3）。1つも勝っていなければ (0, 0)。
    /// </summary>
    public static (int Year, int Wins) BestYear(IEnumerable<MatchRecord> records, Func<MatchRecord, int> yearOf)
    {
        var wins = new SortedDictionary<int, int>();
        foreach (var r in records)
        {
            if (!r.Won) continue;
            var y = yearOf(r);
            wins[y] = wins.TryGetValue(y, out var n) ? n + 1 : 1;
        }
        var best = (Year: 0, Wins: 0);
        foreach (var kv in wins)
            if (kv.Value >= best.Wins) best = (kv.Key, kv.Value);
        return best;
    }
}
