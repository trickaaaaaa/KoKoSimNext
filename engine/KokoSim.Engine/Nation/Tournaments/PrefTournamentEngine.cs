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
        IReadOnlyList<School>? recommended = null)
    {
        if (entrants.Count == 0) throw new System.ArgumentException("参加校が空です。");

        System.Func<School, int?>? districtOf = format.DistrictAssignment == DistrictAssignment.Geographic
            ? s => s.DistrictId
            : null;

        var pool = entrants.ToList();
        // 予選免除: 推薦校は地区予選（最初のステージ群）に出ず、県大会（knockout）から1回だけ登場する。
        // 県の全校に含まれたまま渡されても、ここで Id で除いておく（除かないと県大会の段で同じ校が2回入る・issue #3065）。
        var exempt = format.SeedExemption && recommended is { Count: > 0 }
            ? recommended.GroupBy(r => r.Id).Select(g => g.First()).ToList()
            : new List<School>();
        if (exempt.Count > 0)
        {
            var ids = new HashSet<int>(exempt.Select(r => r.Id));
            var rest = pool.Where(sc => !ids.Contains(sc.Id)).ToList();
            if (rest.Count > 0) pool = rest;
        }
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
                    // 予選免除（設計書05 §1.5 / CHANGELOG 27）: 夏の代表校（複数可・東京は2校）を県大会（knockoutステージ）へ推薦。
                    if (!recommendedAdded)
                    {
                        foreach (var r in exempt)
                            if (pool.All(x => x.Id != r.Id)) pool.Add(r);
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
