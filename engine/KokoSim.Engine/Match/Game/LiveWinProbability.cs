using System;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Timeline.Playback;

namespace KokoSim.Engine.Match.Game;

/// <summary>
/// 高速試合モードの勝率バー用の簡易の期待勝率（issue #1494）。点差・回・表裏・アウト・走者から、後攻が勝つ確率を出す。
/// <b>表示専用</b>＝乱数を引かず、試合の進行・結果・指紋に触れない。
///
/// <para>終盤ほど点差が効く正規近似（残りの半回ぶんの得点のばらつき）を、ロジスティックで写したもの
/// （<see cref="Nation.AggregateMatch.WinProbability"/> と同じ対数オッズの流儀）。現在の半回の得点期待は
/// 走者・アウト別の得点期待表から引く。試合前の勝ちやすさ（<c>homePrior</c>）は
/// 残りの半回が減るほど薄まる＝試合開始時はちょうど <c>homePrior</c> に一致する。</para>
/// </summary>
public static class LiveWinProbability
{
    private const double RunsPerHalfInning = 0.5;       // 1半回の平均得点
    private const double VariancePerHalfInning = 1.1;   // 1半回の得点の分散
    private const double LogisticScale = 1.702;         // 正規CDF ≒ logistic(1.702x)
    private const double HalvesInNineInnings = 18.0;
    private const double MinProbability = 0.0005;
    private const int ExtraInningTail = 2;              // 延長は決着の読めない半回を2つ残す

    // 得点期待（走者の並び×アウト0〜2）。添字＝(一塁 | 二塁<<1 | 三塁<<2) * 3 + アウト。
    private static readonly double[] RunExpectancy =
    {
        0.50, 0.27, 0.10,   // 走者なし
        0.90, 0.54, 0.24,   // 一塁
        1.10, 0.66, 0.32,   // 二塁
        1.45, 0.93, 0.45,   // 一二塁
        1.35, 0.95, 0.36,   // 三塁
        1.80, 1.14, 0.49,   // 一三塁
        1.96, 1.38, 0.54,   // 二三塁
        2.30, 1.55, 0.75,   // 満塁
    };

    /// <summary>
    /// 直前に確定した打席（<see cref="PlayLogEntry"/>）の直後の場面から出す。3アウトで終わっていれば次の半回の頭
    /// （アウト0・走者なし）、そうでなければその打席後のアウト・走者。ログが空なら試合開始。
    /// 打席の途中の状態（<c>CurrentAtBat</c>）を読まずに済む＝早送りの直後でも安全に呼べる。
    /// </summary>
    public static double HomeWinProbability(
        PlayLogEntry? lastPlay, int awayRuns, int homeRuns,
        int regulationInnings = 9, double homePrior = 0.5, int? tieBreakStartInning = null)
    {
        if (lastPlay is null)
            return HomeWinProbability(awayRuns, homeRuns, 1, true, 0, false, false, false, regulationInnings, homePrior, tieBreakStartInning);
        var outs = lastPlay.OutsBefore + lastPlay.OutsThisPa;
        if (outs >= 3 || lastPlay.RunnerOutEndedHalf)
        {
            var nextIsTop = !lastPlay.IsTop;
            var inning = lastPlay.IsTop ? lastPlay.Inning : lastPlay.Inning + 1;
            // タイブレークの回の頭は無死一・二塁（設計書09 §7）。
            var tb = tieBreakStartInning is { } t && inning >= t;
            return HomeWinProbability(awayRuns, homeRuns, inning, nextIsTop, 0, tb, tb, false, regulationInnings, homePrior, tieBreakStartInning);
        }
        return HomeWinProbability(awayRuns, homeRuns, lastPlay.Inning, lastPlay.IsTop, outs,
            lastPlay.BaseFirstAfter, lastPlay.BaseSecondAfter, lastPlay.BaseThirdAfter, regulationInnings, homePrior, tieBreakStartInning);
    }

    /// <summary>
    /// 采配窓で止まっているときの場面（<see cref="LiveAtBat"/>＝回・表裏・アウト・塁）から出す。
    /// 盗塁死・牽制死で打席が確定せず攻撃が終わった直後でも、止まっている窓＝次の半回の頭の値になる（#3009）。
    /// </summary>
    public static double HomeWinProbabilityAtWindow(
        LiveAtBat atBat, int awayRuns, int homeRuns,
        int regulationInnings = 9, double homePrior = 0.5, int? tieBreakStartInning = null)
        => HomeWinProbability(awayRuns, homeRuns, atBat.Inning, atBat.IsTop, atBat.Outs,
            atBat.BaseFirst, atBat.BaseSecond, atBat.BaseThird, regulationInnings, homePrior, tieBreakStartInning);

    /// <summary>後攻が勝つ確率（0〜1）。</summary>
    /// <param name="tieBreakStartInning">タイブレークの開始回（無ければ null）。</param>
    /// <param name="homePrior">試合前の後攻の勝率（既定0.5＝力の差を見ない）。</param>
    public static double HomeWinProbability(
        int awayRuns, int homeRuns, int inning, bool isTop, int outs,
        bool first, bool second, bool third,
        int regulationInnings = 9, double homePrior = 0.5, int? tieBreakStartInning = null)
    {
        var o = Math.Clamp(outs, 0, 2);
        var mask = (first ? 1 : 0) | (second ? 2 : 0) | (third ? 4 : 0);
        var currentRuns = RunExpectancy[mask * 3 + o];

        // タイブレークの回は、これから始まる半回も無死一・二塁から始まる＝平均得点は表の値（#2998）。
        var perHalf = tieBreakStartInning is { } tbStart && inning >= tbStart
            ? RunExpectancy[(1 | 2) * 3]
            : RunsPerHalfInning;

        int awayFuture, homeFuture;
        if (inning <= regulationInnings)
        {
            awayFuture = regulationInnings - inning;
            homeFuture = regulationInnings - inning + (isTop ? 1 : 0);
        }
        else
        {
            awayFuture = 0;
            homeFuture = isTop ? 1 : 0;
        }

        var remaining = awayFuture + homeFuture + (3 - o) / 3.0;
        if (inning > regulationInnings) remaining += ExtraInningTail;

        var margin = homeRuns - awayRuns
            + perHalf * (homeFuture - awayFuture)
            + (isTop ? -currentRuns : currentRuns);

        var prior = Math.Clamp(homePrior, MinProbability, 1.0 - MinProbability);
        var priorLogit = Math.Log(prior / (1.0 - prior));
        var logit = LogisticScale * margin / Math.Sqrt(VariancePerHalfInning * remaining)
            + priorLogit * Math.Sqrt(remaining / HalvesInNineInnings);
        return Math.Clamp(MathUtil.Logistic(logit), MinProbability, 1.0 - MinProbability);
    }
}
