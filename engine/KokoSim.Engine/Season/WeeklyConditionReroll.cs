using System.Collections.Generic;
using KokoSim.Engine.Core;
using KokoSim.Engine.Players;

namespace KokoSim.Engine.Season;

/// <summary>
/// セーブを読み直すたびに、自校の部員の今週の調子の波を引き直す（issue #1855・設計書02 §3.3）。
/// 週送りは波を足した前後の値を選手に残す（<see cref="Record"/>）。読み込み後、<see cref="Reroll"/> が
/// 「前の値 → 塩入りの <see cref="FormModel.NextWeeklyCondition"/> → 波のあとに積んだ上下（試合の結果・イベント）」で作り直す。
/// 引き直すのは今週の波の1回分だけ＝前週までの波と、その後の上下は保たれる。
/// </summary>
public static class WeeklyConditionReroll
{
    /// <summary>週の波を足した直後に呼ぶ。<paramref name="before"/> は波を足す前の値。</summary>
    public static void Record(DevelopingPlayer p, double before)
    {
        p.ConditionBeforeWave = before;
        p.ConditionAfterWave = p.ConditionValue;
    }

    /// <summary>
    /// 波の記録がある部員の今週の波を引き直す。<paramref name="rng"/> は塩を混ぜた根の乱数源で、部員ごとに
    /// <see cref="IRandomSource.Fork"/> する（部員の並びや人数が変わっても他の部員の値が動かない）。
    /// </summary>
    public static void Reroll(IEnumerable<DevelopingPlayer> roster, IRandomSource rng, FormCoefficients f)
    {
        foreach (var p in roster)
        {
            if (p.ConditionBeforeWave is not { } before) continue;
            var sinceWave = p.ConditionValue - p.ConditionAfterWave;
            var wave = FormModel.NextWeeklyCondition(before, rng.Fork((ulong)p.Id), f);
            p.ConditionValue = MathUtil.Clamp(wave + sinceWave, -1.0, 1.0);
            p.ConditionAfterWave = wave;
        }
    }
}
