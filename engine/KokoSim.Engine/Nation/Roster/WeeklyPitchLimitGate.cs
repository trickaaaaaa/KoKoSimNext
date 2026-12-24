using System.Collections.Generic;
using KokoSim.Engine.Nation.Tournaments;

namespace KokoSim.Engine.Nation.Roster;

/// <summary>
/// AI校の先発選択で、1週間の球数の上限（設計書05 §1.3）に達した投手を見つける。
/// 数え方は試合中の判定と同じ <see cref="PriorWeekPitchLookup.PitchesOf"/>・上限は <see cref="ModernRules"/>。
/// 乱数を使わない純関数（不変条件#2）。
/// </summary>
internal static class WeeklyPitchLimitGate
{
    /// <summary>上限に達している背番号。台帳が無い・上限の無い年代なら空。</summary>
    public static HashSet<int> SpentNumbers(int schoolId, AceRestContext context, ModernRules? rules, int? calendarYear)
    {
        var spent = new HashSet<int>();
        if (context.Ledger is not { } ledger || rules is null || calendarYear is not { } year) return spent;
        var limit = rules.EffectiveWeeklyPitchLimit(year);
        if (limit == int.MaxValue) return spent;
        for (var number = 1; number <= AiUniformNumbers.BenchSize; number++)
            if (PriorWeekPitchLookup.PitchesOf(
                    PitcherLedgerKey.ForOpponent(schoolId, number), ledger, context.MatchDay, rules.WeeklyPitchWindowDays) >= limit)
                spent.Add(number);
        return spent;
    }
}
