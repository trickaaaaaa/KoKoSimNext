using System;
using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Season;

namespace KokoSim.Engine.Nation.Tournaments;

/// <summary>
/// 準決勝敗退2校の3位決定戦を行う大会の種別（issue #1219）。順位の3位・4位が次の出場枠（秋季地区大会の県内順位・
/// 近畿の決定戦候補・センバツ選考の地区順位）に効く大会だけ＝秋季県大会・秋季地区予選・秋季地区大会。
/// 夏の県大会・甲子園・神宮は勝者だけが意味を持つので行わない。春季県大会・春季地区大会も行わない
/// （甲子園に直結せず3位の意味が薄い・OPEN-QUESTIONS Q64）。
/// </summary>
public static class ThirdPlaceRule
{
    public static bool AppliesTo(TournamentKind kind)
        => kind is TournamentKind.Autumn or TournamentKind.AutumnDistrict or TournamentKind.Regional;
}

/// <summary>
/// 対話プレイ済み <see cref="TournamentRunner"/> の <see cref="BracketMatch"/> 列から、
/// <see cref="Knockout"/> と同じ規則（優勝→準優勝→ベスト4…、同ラウンド内は <see cref="LoserOrdering"/> の順）で
/// 順位付きプレースメントを組み立てる（設計書05 §1.5b）。
///
/// <para><b>存在理由</b>: <see cref="TournamentRunner"/> は自校の対話プレイ・観戦の両方に対応する
/// カード単位の進行体で、<see cref="Knockout.Run"/>（バッチ計算・順位付きで即返す）とは実装が別。
/// 地区大会の出場枠（<see cref="RegionalFormat.BerthsFor"/>）は「県大会で何位だったか」を要るため、
/// 対話プレイされた県大会から順位を逆算するこのヘルパーが要る。</para>
/// </summary>
public static class KnockoutPlacement
{
    /// <summary>
    /// 順位の並びの何番目か（0＝優勝）を、勝ち残りの呼び名にする（「準優勝」「ベスト8」）。ベスト64 に届かない学校は空。
    /// 同じ回で負けた学校どうしの並びは強さなどで付けた順なので、呼び名より細かい順位としては読まない。
    /// </summary>
    public static string LabelOf(int index) => index switch
    {
        < 0 => "",
        0 => "優勝",
        1 => "準優勝",
        < 4 => "ベスト4",
        < 8 => "ベスト8",
        < 16 => "ベスト16",
        < 32 => "ベスト32",
        < 64 => "ベスト64",
        _ => "",
    };

    /// <summary>
    /// 解決済みの全カードから順位を組み立てる。<paramref name="matches"/> は決着済みの大会の
    /// <see cref="TournamentBracketView.Matches"/>（空だと空配列を返す＝呼び出し側で大会未決着を弾く）。
    /// 3位決定戦（<see cref="BracketMatch.IsThirdPlace"/>）があれば、準決勝敗退2校はその勝者が3位・敗者が4位（issue #1219）。
    /// </summary>
    public static IReadOnlyList<School> FromMatches(
        IReadOnlyList<BracketMatch> matches, Func<int, School> byId)
    {
        if (matches.Count == 0) return Array.Empty<School>();

        // RoundsRemaining は「決勝=1」から浅い方へ増える。深い敗退（値が小さい）ほど上位。
        var thirdPlace = matches.FirstOrDefault(m => m.IsThirdPlace);
        var byRound = matches.Where(m => !m.IsThirdPlace).GroupBy(m => m.RoundsRemaining).OrderBy(g => g.Key).ToList();

        var final = byRound[0];
        var championMatch = final.First();
        var placement = new List<School> { byId(championMatch.WinnerId), byId(championMatch.LoserId) };

        for (var i = 1; i < byRound.Count; i++)
        {
            if (byRound[i].Key == 2 && thirdPlace is not null && byRound[i].Count() == 2)
            {
                placement.Add(byId(thirdPlace.WinnerId));
                placement.Add(byId(thirdPlace.LoserId));
                continue;
            }
            // 同じ回の敗者は「負けた相手の最終順位→点差→強さ→ID」で並べる（Knockout.Run と同じ関数・issue #1852）。
            var losses = byRound[i]
                .Select(m => new RoundLoss(byId(m.LoserId), m.WinnerId, m.WinnerScore - m.LoserScore));
            placement.AddRange(LoserOrdering.Order(losses, LoserOrdering.RankIndex(placement)).ToList());
        }

        return placement;
    }

    /// <summary>
    /// 校ID→敗退が決まった試合（3位決定戦を除く）の点差。<see cref="Knockout.Run"/> の
    /// <see cref="KnockoutResult.LossMargins"/> と同じ意味（センバツ選考の入力・issue #1852）。優勝校は持たない。
    /// </summary>
    public static IReadOnlyDictionary<int, int> LossMargins(IReadOnlyList<BracketMatch> matches)
    {
        var d = new Dictionary<int, int>();
        foreach (var m in matches)
            if (!m.IsThirdPlace) d[m.LoserId] = m.WinnerScore - m.LoserScore;
        return d;
    }

    /// <summary>
    /// <paramref name="matches"/>（<see cref="TournamentRecorder.Records"/>・初戦から決勝への順）から
    /// 指定校が実際に戦った相手の並びを組み立てる（<see cref="NationalTournamentEngine.ChampionPathOf"/>
    /// の一般化＝優勝校に限らず、敗退するまでの並びを返す）。センバツの「選手一人一人の地区大会成績」
    /// 再シム（<see cref="QualifierStatsSim"/>）の入力。乱数不使用。
    /// </summary>
    public static IReadOnlyList<ChampionMatchup> PathOf(IReadOnlyList<TournamentMatchRecord> matches, int schoolId)
    {
        var path = new List<ChampionMatchup>();
        foreach (var m in matches)
        {
            if (m.Winner.Id == schoolId) path.Add(new ChampionMatchup(m.Loser.Id, m.RoundsRemaining));
            else if (m.Loser.Id == schoolId)
            {
                path.Add(new ChampionMatchup(m.Winner.Id, m.RoundsRemaining));
                break;   // 敗退＝この校のブラケットはここで終わる（単一エリミネーション）。
            }
        }
        return path;
    }

    /// <summary>
    /// <see cref="PathOf(IReadOnlyList{TournamentMatchRecord}, int)"/> の <see cref="BracketMatch"/> 版（秋季県大会の
    /// 全カードから他県校の道のりを復元する・issue #1850）。<b>3位決定戦は含めない</b>＝道のりは本戦の勝ち上がりだけ
    /// （準決勝敗退校は準決勝までで終わる。3位決定戦の1試合ぶんは打ち直さない）。乱数不使用。
    /// </summary>
    public static IReadOnlyList<ChampionMatchup> PathOf(IReadOnlyList<BracketMatch> matches, int schoolId)
    {
        var path = new List<ChampionMatchup>();
        foreach (var m in matches)
        {
            if (m.IsThirdPlace) continue;
            if (m.WinnerId == schoolId) path.Add(new ChampionMatchup(m.LoserId, m.RoundsRemaining));
            else if (m.LoserId == schoolId)
            {
                path.Add(new ChampionMatchup(m.WinnerId, m.RoundsRemaining));
                break;
            }
        }
        return path;
    }
}
