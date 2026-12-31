using System;
using System.Collections.Generic;

namespace KokoSim.Engine.Match.Timeline.Playback;

/// <summary>得点を掲げる1回分。</summary>
/// <param name="NewRuns">いま還った点。</param>
/// <param name="StillRunning">同じ打球の点のうち、まだ本塁に着いていない数（掲げるスコアは、最終の得点からこれを引いた値）。</param>
/// <param name="First">この打球の最初の点か（歓声とブラスバンドは最初だけ鳴らす）。</param>
public readonly record struct RunScoreStep(int NewRuns, int StillRunning, bool First);

/// <summary>
/// 1つの打球で入る点を、走者が本塁に着くたびに1点ずつ掲げる順番（issue #3589・オーナー指示 2026-12-31。それまでは最後の走者でまとめて
/// 掲げていた）。時刻は <see cref="PlaybackDisplaySync.RunScoreTimes"/> が決める。加点前のスコアを出す段は無い（issue #643）。
/// </summary>
public sealed class RunScoreReveal
{
    private IReadOnlyList<double> _times = Array.Empty<double>();
    private int _shown;

    /// <summary>点が入る時刻（昇順）。</summary>
    public IReadOnlyList<double> Times => _times;

    /// <summary>次の打球を始める。</summary>
    public void Begin(IReadOnlyList<double> times)
    {
        _times = times ?? Array.Empty<double>();
        _shown = 0;
    }

    /// <summary>時刻 <paramref name="t"/> までに新しく還った点があれば、その1回分。無ければ null。同時に着いた点はまとめて1回。</summary>
    public RunScoreStep? At(double t)
    {
        var scored = _shown;
        while (scored < _times.Count && t >= _times[scored]) scored++;
        if (scored == _shown) return null;
        var step = new RunScoreStep(scored - _shown, _times.Count - scored, First: _shown == 0);
        _shown = scored;
        return step;
    }
}
