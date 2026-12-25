using KokoSim.Engine.Core;

namespace KokoSim.Engine.Nation.Tournaments;

/// <summary>県大会の結果。優勝校と最終順位（地区大会へ送る校数は <c>RegionalFormat.BerthsFor</c> が決め、この順位から上位を取る）。</summary>
public sealed record PrefTournamentResult(
    School Champion,
    IReadOnlyList<School> FinalPlacement)
{
    /// <summary>校ID→敗退が決まった試合の点差（最終ステージが knockout のときだけ。センバツ選考の入力・issue #1852）。</summary>
    public IReadOnlyDictionary<int, int> LossMargins { get; init; } = new Dictionary<int, int>();
}

/// <summary>
/// 県フォーマット（設計書05 §1.5）を実行する。ステージ列（group_split→県大会 等）を順に処理し、
/// 優勝校と最終順位を返す。予選免除（seed_exemption）の推薦校は県大会から登場。
/// エンジンは pref-format の型を解釈するだけで、県ごとの差異は全て data で表現される（不変条件#4）。決定論。
/// </summary>
public static class PrefTournamentEngine
{
    public static PrefTournamentResult Run(
        PrefFormat format, IReadOnlyList<School> entrants, NationCoefficients coeff, IRandomSource rng,
        School? recommended = null)
    {
        if (entrants.Count == 0) throw new System.ArgumentException("参加校が空です。");

        System.Func<School, int?>? districtOf = format.DistrictAssignment == DistrictAssignment.Geographic
            ? s => s.DistrictId
            : null;

        var pool = entrants.ToList();
        KnockoutResult? lastKnock = null;
        IReadOnlyList<Standing>? lastStandings = null;
        var recommendedAdded = false;

        foreach (var stage in format.Stages)
        {
            switch (stage.Type)
            {
                case StageType.GroupSplit:
                    pool = GroupSplit.Run(pool, stage, coeff, rng, districtOf).ToList();
                    lastStandings = null;
                    lastKnock = null;
                    break;

                case StageType.RoundRobin:
                    lastStandings = RoundRobin.Run(pool, coeff, rng);
                    pool = lastStandings.Select(s => s.School).ToList();
                    lastKnock = null;
                    break;

                case StageType.Knockout:
                    // 予選免除（設計書05 §1.5 / CHANGELOG 27）: 夏甲子園校を県大会（knockoutステージ）へ推薦。
                    if (format.SeedExemption && recommended is not null && !recommendedAdded)
                    {
                        pool.Add(recommended);
                        recommendedAdded = true;
                    }
                    lastKnock = Knockout.Run(pool, coeff, rng, stage.ThirdPlaceMatch);
                    pool = lastKnock.Placement.ToList();
                    lastStandings = null;
                    break;
            }
        }

        // 最終ステージの型で出場校・優勝・順位を決める。
        if (lastKnock is not null)
        {
            return new PrefTournamentResult(lastKnock.Champion, lastKnock.Placement)
            {
                LossMargins = lastKnock.LossMargins,
            };
        }
        if (lastStandings is not null)
        {
            var placement = lastStandings.Select(s => s.School).ToList();
            return new PrefTournamentResult(placement[0], placement);
        }
        // 最終が group_split（進出校リストのみ）の場合はその並びを順位とみなす。
        return new PrefTournamentResult(pool[0], pool);
    }
}
