using System.Collections.Generic;

namespace KokoSim.Engine.Match.Tactics;

/// <summary>
/// 相手バッテリーが覚えている「見送りの指示（待て・待球策）」（設計書09 §1.1・issue #3687 #3694）。2ストライク前の球だけを数える。
/// <list type="bullet">
/// <item>全体: 直近の球のほとんどが見送りなら、この打線は振ってこないと気づく。</item>
/// <item>ボール先行: 1つ先行（1-0・2-1）と2つ以上の先行（2-0・3-0・3-1）を別々に覚える。その組で見送りが続けば、そのカウントでは待ってくると気づく。</item>
/// </list>
/// どれも直近の数球だけ＝普通に打たせれば忘れられる。乱数は使わない。判定は「この球より前の球」だけで決める。
/// </summary>
public sealed class TakeOrderMemory
{
    private readonly Queue<bool> _all = new();
    private readonly Queue<bool> _aheadByOne = new();
    private readonly Queue<bool> _aheadByMore = new();

    /// <summary>この球に見送りの指示が出ていたかを覚える。</summary>
    public void Note(bool ordered, int balls, int strikes, TacticsCoefficients c)
    {
        Push(_all, ordered, c.TakeNoticeWindow);
        if (AheadGroup(balls, strikes) is { } group) Push(group, ordered, c.AheadTakeNoticeWindow);
    }

    /// <summary>打線全体が振ってこないと気づかれているか。</summary>
    public bool NoticedOverall(TacticsCoefficients c) => Count(_all) >= c.TakeNoticeCount;

    /// <summary>このボール先行のカウントでは待ってくると気づかれているか（先行していなければ常に false）。</summary>
    public bool NoticedWhenAhead(int balls, int strikes, TacticsCoefficients c)
        => AheadGroup(balls, strikes) is { } group && Count(group) >= c.AheadTakeNoticeCount;

    private Queue<bool>? AheadGroup(int balls, int strikes)
        => balls <= strikes ? null : balls - strikes == 1 ? _aheadByOne : _aheadByMore;

    private static void Push(Queue<bool> recent, bool ordered, int window)
    {
        recent.Enqueue(ordered);
        while (recent.Count > window) recent.Dequeue();
    }

    private static int Count(Queue<bool> recent)
    {
        var n = 0;
        foreach (var ordered in recent) if (ordered) n++;
        return n;
    }
}
