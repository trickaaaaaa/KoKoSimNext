using KokoSim.Engine.Core;

namespace KokoSim.Engine.Nation.Tournaments;

/// <summary>順位付きトーナメント結果（優勝→準優勝→ベスト4…の並び）。</summary>
public sealed record KnockoutResult(IReadOnlyList<School> Placement, IReadOnlyDictionary<int, int> WinsBySchool)
{
    private static readonly IReadOnlyDictionary<int, int> NoMargins = new Dictionary<int, int>();

    /// <summary>校ID→敗退が決まった試合（3位決定戦を除く）の点差。センバツ選考が「負けた試合の点差」で比べる入力（issue #1852）。優勝校は持たない。</summary>
    public IReadOnlyDictionary<int, int> LossMargins { get; init; } = NoMargins;

    public School Champion => Placement[0];
    /// <summary>上位 n 校（進出枠のカット）。</summary>
    public IReadOnlyList<School> Top(int n) => Placement.Take(System.Math.Max(0, n)).ToList();
}

/// <summary>
/// シード付きシングルエリミネーション（設計書05 §1.5 knockout）。強豪をブラケット対角へ分散。
/// 敗退ラウンドを記録して順位（優勝/準優勝/ベスト4…）を返す。3位決定戦にも対応。決定論。
/// </summary>
public static class Knockout
{
    public static KnockoutResult Run(
        IReadOnlyList<School> entrants, NationCoefficients coeff, IRandomSource rng, bool thirdPlaceMatch = false,
        TournamentRecorder? recorder = null, RegionalDrawPlan? regionalDraw = null)
    {
        if (entrants.Count == 0) throw new System.ArgumentException("参加校が空です。");
        var wins = new Dictionary<int, int>();
        foreach (var s in entrants) wins[s.Id] = 0;
        if (entrants.Count == 1) return new KnockoutResult(new[] { entrants[0] }, wins);

        // 組み合わせ抽選（issue #631）。抽選は Fork した専用ストリーム＝試合の乱数列は従来のまま。
        // 地区大会は県大会の順位をもとにした決まりで組む（issue #2332）。それ以外は従来どおり。
        var current = regionalDraw is not null
            ? regionalDraw.Arrange(entrants, rng.Fork(TournamentDraw.DrawStreamId))
            : TournamentDraw.Arrange(entrants, rng.Fork(TournamentDraw.DrawStreamId));

        // ラウンドごとの敗者（浅い敗退＝下位）。最後に優勝→準優勝→…の順へ組み立てる。
        var losersByRound = new List<List<RoundLoss>>();
        var lossMargins = new Dictionary<int, int>();
        while (current.Length > 1)
        {
            var next = new School?[current.Length / 2];
            var losers = new List<RoundLoss>();
            for (var i = 0; i < next.Length; i++)
            {
                var a = current[2 * i];
                var b = current[2 * i + 1];
                if (a is null) { next[i] = b; continue; }
                if (b is null) { next[i] = a; continue; }
                var (winner, loser, margin) = AggregateMatch.PlayDetailed(a, b, coeff, rng);
                wins[winner.Id]++;
                losers.Add(new RoundLoss(loser, winner.Id, margin));
                lossMargins[loser.Id] = margin;
                next[i] = winner;
                recorder?.Record(TournamentRecorder.RoundsRemaining(current.Length), winner, loser, margin);
            }
            losersByRound.Add(losers);
            current = next;
        }

        var champion = current[0]!;
        var placement = new List<School> { champion };

        // 各ラウンド敗者を「深い敗退＝上位」から並べる。準決勝敗者は3位決定戦で並べ替え可。
        for (var r = losersByRound.Count - 1; r >= 0; r--)
        {
            var losers = losersByRound[r];
            var isSemifinal = r == losersByRound.Count - 2; // 決勝の1つ前
            if (isSemifinal && thirdPlaceMatch && losers.Count == 2)
            {
                var (third, fourth, tpMargin) = AggregateMatch.PlayDetailed(losers[0].Loser, losers[1].Loser, coeff, rng);
                wins[third.Id]++; // 3位決定戦の勝利も進出度に反映
                placement.Add(third);
                placement.Add(fourth);
                recorder?.Record(2, third, fourth, tpMargin); // 3位決定戦は準決勝相当の会場

            }
            else
            {
                // 同じ回の敗者は「負けた相手の最終順位→点差→強さ→ID」で並べる（issue #1852）。
                // 相手は必ず後の回へ進んでいる＝この時点で placement に積み終えている。
                placement.AddRange(LoserOrdering.Order(losers, LoserOrdering.RankIndex(placement)).ToList());
            }
        }

        return new KnockoutResult(placement, wins) { LossMargins = lossMargins };
    }
}
