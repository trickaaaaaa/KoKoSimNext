using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Nation;

namespace KokoSim.Engine.Practice;

/// <summary>練習試合の相手を探す目的（設計書06 §3.3c・2026-12-30 オーナー決定「目的のカード」）。</summary>
public enum PracticeAim
{
    /// <summary>勝負になる相手: 総合が近い順。</summary>
    EvenMatch,
    /// <summary>格上に挑む: ランクが上の学校。</summary>
    Stronger,
    /// <summary>いい投手と当たる: 投手力が高い順。</summary>
    GoodPitching,
    /// <summary>強い打線と当たる: 打撃力が高い順。</summary>
    StrongBatting,
    /// <summary>前に負けた相手: 前回の対戦で負けた学校。</summary>
    Revenge,
    /// <summary>県外へ遠征: 年契約「遠征」で組める県外の学校。</summary>
    Away,
}

/// <summary>相手選びの材料になる1校。値は画面に出しているものと同じ物差し（実際に出る選手から出した6指標）。</summary>
/// <param name="AcceptChance">受けてくれる見込み（0〜1）。</param>
/// <param name="LostSequence">前回の対戦で負けていれば、その試合の通し番号（大きいほど最近）。負けていなければ null。</param>
/// <param name="IsAway">県外の学校（年契約「遠征」）。</param>
public sealed record PracticeCandidate(
    int SchoolId, Tier Tier, double Overall, double Batting, double Pitching,
    double AcceptChance, int? LostSequence = null, bool IsAway = false);

/// <summary>
/// 目的に合う練習試合の相手を選ぶ。乱数を使わない純関数＝同じ材料なら同じ顔ぶれ・同じ並び（不変条件#2）。
/// 県外の学校は <see cref="PracticeAim.Away"/> にだけ出す。
/// </summary>
public static class PracticeOpponentPicker
{
    /// <summary>見込みは 0.8−0.2×3 のような引き算で出るので、境目ちょうどの学校を落とさないための遊び。</summary>
    private const double Slack = 1e-9;

    public static IReadOnlyList<PracticeCandidate> Pick(
        PracticeAim aim, IReadOnlyList<PracticeCandidate> all, Tier ownTier, double ownOverall, PracticeMatchCoefficients c)
    {
        var pool = all.Where(x => x.IsAway == (aim == PracticeAim.Away));
        IOrderedEnumerable<PracticeCandidate> ordered = aim switch
        {
            PracticeAim.EvenMatch => pool
                .OrderBy(x => Math.Abs(x.Overall - ownOverall))
                .ThenByDescending(x => x.Overall),
            PracticeAim.Stronger => Reachable(pool.Where(x => x.Tier > ownTier), c.PickMinAccept),
            PracticeAim.Away => Reachable(pool, c.PickMinAccept),
            PracticeAim.GoodPitching => Likely(pool, c.PickLikelyAccept, x => x.Pitching),
            PracticeAim.StrongBatting => Likely(pool, c.PickLikelyAccept, x => x.Batting),
            PracticeAim.Revenge => pool
                .Where(x => x.LostSequence is not null)
                .OrderByDescending(x => x.LostSequence),
            _ => throw new ArgumentOutOfRangeException(nameof(aim)),
        };
        return ordered.ThenBy(x => x.SchoolId).Take(c.PickCount).ToList();
    }

    /// <summary>
    /// 届く見込みのある学校を強い順。足りないぶんは、その先の学校を見込みの高い順（同じなら弱い順）に続ける
    /// ＝格上が遠い学校ばかりの県でも、いちばん手前の相手から並ぶ。
    /// </summary>
    private static IOrderedEnumerable<PracticeCandidate> Reachable(IEnumerable<PracticeCandidate> pool, double min)
        => pool.OrderByDescending(x => x.AcceptChance >= min - Slack)
            .ThenByDescending(x => x.AcceptChance >= min - Slack ? 0.0 : x.AcceptChance)
            .ThenByDescending(x => x.AcceptChance >= min - Slack ? x.Overall : -x.Overall);

    /// <summary>受けてくれそうな学校を、見たい力の高い順。足りないぶんは見込みの高い順に続ける。</summary>
    private static IOrderedEnumerable<PracticeCandidate> Likely(
        IEnumerable<PracticeCandidate> pool, double min, Func<PracticeCandidate, double> value)
        => pool.OrderByDescending(x => x.AcceptChance >= min - Slack)
            .ThenByDescending(x => x.AcceptChance >= min - Slack ? 0.0 : x.AcceptChance)
            .ThenByDescending(value);
}
