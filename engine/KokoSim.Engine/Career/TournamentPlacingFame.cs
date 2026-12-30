using System;
using System.Collections.Generic;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;

namespace KokoSim.Engine.Career;

/// <summary>
/// 大会の順位で上がる名声（issue #3524・設計書04 §1.2）。ベスト8・ベスト4・準優勝・優勝なら、対戦相手の強さに関係なく上がる
/// ＝くじ運に恵まれて格下ばかりに勝って勝ち上がった年も報われる。大会が終わったその場で1回だけ入れ、年度末の総括とは別枠にする。
/// 自校の試合だけで決まる（残りのブラケットの決着を待たない）。純関数・乱数なし。
/// </summary>
public static class TournamentPlacingFame
{
    /// <summary>順位の呼び名と、上がる名声。</summary>
    public readonly record struct Award(string Placing, double Fame);

    /// <summary>
    /// 自校が戦い終えた大会の順位と名声。順位がベスト8に届かない・1勝もしていない（不戦勝だけで残った）・順位の加点が無い大会
    /// （地区予選）は null。3位決定戦の勝敗では変わらない（準決勝で負けた2校はどちらもベスト4）。
    /// </summary>
    public static Award? Of(TournamentKind kind, IEnumerable<BracketMatch> matches, int schoolId, CareerCoefficients c)
    {
        var table = TableOf(kind, c);
        if (table is null) return null;
        var wins = 0;
        var placing = -1;   // 順位の並びの何番目か（KnockoutPlacement.LabelOf と同じ。0＝優勝）
        foreach (var m in matches)
        {
            if (m.WinnerId == schoolId)
            {
                wins++;
                if (m.RoundsRemaining == 1 && !m.IsThirdPlace) placing = 0;
            }
            else if (m.LoserId == schoolId && !m.IsThirdPlace)
            {
                placing = 1 << (m.RoundsRemaining - 1);   // 決勝で敗退=1、準決勝=2、準々決勝=4
            }
        }
        if (wins == 0) return null;
        var fame = placing switch { 0 => table[3], 1 => table[2], 2 => table[1], 4 => table[0], _ => 0.0 };
        return fame > 0.0 ? new Award(KnockoutPlacement.LabelOf(placing), fame) : null;
    }

    /// <summary>大会ごとの表 {ベスト8, ベスト4, 準優勝, 優勝}。加点の無い大会は null。</summary>
    private static IReadOnlyList<double>? TableOf(TournamentKind kind, CareerCoefficients c) => kind switch
    {
        TournamentKind.Summer => c.FamePlacingSummer,
        TournamentKind.Autumn => c.FamePlacingAutumn,
        TournamentKind.Spring => c.FamePlacingSpring,
        TournamentKind.Regional or TournamentKind.SpringRegional or TournamentKind.Jingu => c.FamePlacingRegional,
        TournamentKind.SummerKoshien or TournamentKind.SenbatsuKoshien => c.FamePlacingKoshien,
        _ => null,
    };
}
