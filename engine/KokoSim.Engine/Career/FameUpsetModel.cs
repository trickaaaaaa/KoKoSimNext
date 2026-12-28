using System.Collections.Generic;
using KokoSim.Engine.Nation;

namespace KokoSim.Engine.Career;

/// <summary>
/// 番狂わせ（アップセット）に連動する名声デルタ（issue #170・設計書04 §1.2）。
/// 「格上に勝つ→名声↑（金星）」「格下に負ける→名声↓（取りこぼし）」を Tier 格差で表現する。
/// 順当な結果（同格・格上に負け・格下に勝ち）は 0＝名声をほとんど動かさない。純関数・決定論。
/// </summary>
public static class FameUpsetModel
{
    /// <summary>相手Tier − 自校Tier（正＝相手が格上）。名声の番狂わせ・大舞台の化け（#862）が共有する格差の定義。</summary>
    public static int TierGap(double selfStrength, double opponentStrength)
        => (int)Tiers.FromStrength(opponentStrength) - (int)Tiers.FromStrength(selfStrength);

    /// <summary>
    /// 1試合の名声デルタ。gap = 相手Tier − 自校Tier（正＝相手が格上）。
    /// 金星（格上に勝利）で正、取りこぼし（格下に敗北）で負、その他 0。
    /// </summary>
    public static double MatchDelta(double selfStrength, double opponentStrength, bool won, CareerCoefficients c)
    {
        var gap = TierGap(selfStrength, opponentStrength);
        if (won && gap > 0) return c.FameUpsetWinPerTier * gap;    // 金星：格差ほど大きい
        if (!won && gap == -1) return -c.FameUpsetLossOneTier;     // 1ランク下：軽い（#3181）
        if (!won && gap < 0) return c.FameUpsetLossPerTier * gap;  // 取りこぼし：gap<0 なので負に働く
        return 0.0;                                                // 順当（同格含む）はほぼ動かさない
    }

    /// <summary>
    /// シーズン内の各試合デルタを年次 Fame 更新へ畳み込む代表値（設計判断: 総和）。
    /// 上昇側だけ FameUpsetSeasonCap で頭打ちにする（「ポンポン上がると面白くない」＝1シーズンの金星ラッシュでも
    /// 急上昇しない）。下降側（取りこぼし）は頭打ちせず、緊張感を残す。
    /// </summary>
    public static double SeasonDelta(IEnumerable<TrackedMatch> matches, double selfStrength, CareerCoefficients c)
    {
        var deltas = new List<double>();
        foreach (var m in matches) deltas.Add(MatchDelta(selfStrength, m.OpponentStrength, m.Won, c));
        return SeasonDelta(deltas, c);
    }

    /// <summary>
    /// <see cref="MatchDelta"/> を試合ごとに<b>その時点の自校の強さ</b>で先に出しておき、年度末に畳み込む形
    /// （実ゲーム用・2026-08-15）。実ゲームは自校の強さがロスター由来で季節ごとに動く（夏は3年生込み、
    /// 3月は新チーム）ので、年度末の1値で全試合を評価すると「格上に勝った」が誇張される。
    /// 畳み込み規則は上のオーバーロードと同じ（上昇側だけ FameUpsetSeasonCap で頭打ち・下降側は頭打ちなし）。
    /// </summary>
    public static double SeasonDelta(IEnumerable<double> matchDeltas, CareerCoefficients c)
    {
        var (gain, loss) = SeasonSplit(matchDeltas, c);
        return gain + loss;
    }

    /// <summary>
    /// <see cref="SeasonDelta(IEnumerable{double}, CareerCoefficients)"/> を上昇（金星・季上限適用済み）と
    /// 取りこぼし（負）に分けて返す。年次の名声更新は両者を別枠で扱う（issue #868・<see cref="CareerEngine.NextFame"/>）。
    /// </summary>
    public static (double Gain, double Loss) SeasonSplit(IEnumerable<double> matchDeltas, CareerCoefficients c)
    {
        double up = 0.0, down = 0.0;
        foreach (var d in matchDeltas)
        {
            if (d > 0) up += d; else down += d;
        }
        if (up > c.FameUpsetSeasonCap) up = c.FameUpsetSeasonCap;
        return (up, down);
    }

    /// <summary><see cref="SeasonSplit(IEnumerable{double}, CareerCoefficients)"/> の試合列版（自校の強さは年度末の1値）。</summary>
    public static (double Gain, double Loss) SeasonSplit(IEnumerable<TrackedMatch> matches, double selfStrength, CareerCoefficients c)
    {
        var deltas = new List<double>();
        foreach (var m in matches) deltas.Add(MatchDelta(selfStrength, m.OpponentStrength, m.Won, c));
        return SeasonSplit(deltas, c);
    }
}
