using System;
using System.Collections.Generic;
using KokoSim.Engine.Match.Field;

namespace KokoSim.Engine.Match.Timeline;

public static partial class TimelineBuilder
{
    /// <summary>送球を受けた・投げた後、定位置へ戻り始めるまでの間（秒）。</summary>
    private const double ReturnLegAfterThrowSeconds = 0.3;

    /// <summary>
    /// 決着後の「定位置へ戻る」レッグを、その野手が受ける・投げる最後の送球の後まで遅らせる（issue #2572・表示専用）。
    /// 戻りレッグは決着時刻＋0.3秒で積むため、そのあとに積まれる返球（失策・外野安打の外野手→二塁など）を見ていない。
    /// 送球を全部積み終えた後に1回通し、受け手が球の届く前に定位置へ歩き去る絵を避ける。
    /// 戻りレッグ＝決着後に始まり、行き先が自分の初期位置の Backup/Cutoff/Chase。送球が無い野手・
    /// 既に送球より後に戻るプレーは何も変わらない。判定・乱数は触らない。
    /// </summary>
    public static PlayTimeline DelayReturnLegsPastThrows(PlayTimeline timeline)
    {
        if (timeline.FielderStarts is not { } starts) return timeline;
        List<FielderMove>? moves = null;
        var tail = timeline.Duration;
        for (var i = 0; i < timeline.Moves.Count; i++)
        {
            var m = (moves ?? (IReadOnlyList<FielderMove>)timeline.Moves)[i];
            if (m.T0 < timeline.ResolvedAt) continue;
            if (m.Task is not (FielderTask.Backup or FielderTask.Cutoff or FielderTask.Chase)) continue;
            if (!starts.TryGetValue(m.Role, out var home) || Distance(m.To, home) >= 0.5) continue;

            var lastThrow = double.MinValue;
            foreach (var b in timeline.Ball)
            {
                if (b.Kind != BallSegmentKind.Throw) continue;
                if (b.FromRole != m.Role && b.ToRole != m.Role) continue;
                if (b.T1 > lastThrow) lastThrow = b.T1;
            }
            if (lastThrow == double.MinValue) continue;
            var shift = lastThrow + ReturnLegAfterThrowSeconds - m.T0;
            if (shift <= 0) continue;

            moves ??= new List<FielderMove>(timeline.Moves);
            // 戻りの後ろに同じ野手の動きがあれば、順番を保つよう一緒に送る
            for (var j = 0; j < moves.Count; j++)
            {
                var o = moves[j];
                if (o.Role != m.Role || o.T0 < m.T0) continue;
                moves[j] = o with { T0 = o.T0 + shift, T1 = o.T1 + shift };
                if (moves[j].T1 + 0.5 > tail) tail = moves[j].T1 + 0.5;
            }
        }
        return moves is null ? timeline : timeline with { Moves = moves, Duration = tail };
    }
}
