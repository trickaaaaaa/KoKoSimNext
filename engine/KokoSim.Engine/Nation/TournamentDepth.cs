using System;
using System.Collections.Generic;
using System.Globalization;
using KokoSim.Engine.Season;

namespace KokoSim.Engine.Nation;

/// <summary>
/// 大会の結果を「どこまで勝ち上がったか」の深さで表す純関数（記録の画面の歩みの表・設計書06 §3.8）。
/// 深さは 0（出ていない）〜8（優勝）。5＝ベスト8、6＝ベスト4、7＝準優勝。
/// </summary>
public static class TournamentDepth
{
    public const int None = 0;
    public const int RoundOf8 = 5;
    public const int RoundOf4 = 6;
    public const int RunnerUp = 7;
    public const int Champion = 8;

    public static int Of(TournamentHistoryEntry e) => Of(e.ReachedRoundName, e.ManagerIsChampion);

    public static int Of(string reachedRoundName, bool isChampion)
    {
        if (isChampion) return Champion;
        if (string.IsNullOrEmpty(reachedRoundName)) return None;
        switch (reachedRoundName)
        {
            case "決勝": return RunnerUp;
            case "準決勝": return RoundOf4;
            case "準々決勝": return RoundOf8;
        }
        // 「4回戦」より先の回戦は、どれもベスト8の手前。回戦の付かない名前（リーグ戦・出場校決定戦）はいちばん浅い所に置く
        return Math.Max(1, Math.Min(RoundOf8 - 1, RoundNumber(reachedRoundName)));
    }

    /// <summary>表の1マスに入る短い言い方（「優勝」「準優勝」「ベスト4」「3回戦」）。</summary>
    public static string LabelFor(TournamentHistoryEntry e) => LabelFor(e.ReachedRoundName, e.ManagerIsChampion);

    public static string LabelFor(string reachedRoundName, bool isChampion) => Of(reachedRoundName, isChampion) switch
    {
        None => "",
        Champion => "優勝",
        RunnerUp => "準優勝",
        RoundOf4 => "ベスト4",
        RoundOf8 => "ベスト8",
        _ => reachedRoundName,
    };

    /// <summary>
    /// いちばん誇れる結果。同じ重さなら新しいほう（<paramref name="entries"/> は古い順）。どの大会も戦っていなければ null。
    ///
    /// <para>全国の2大会（甲子園・センバツ）は、出ただけでほかのどの大会の優勝より上。地区大会と神宮大会は県大会より上だが、
    /// 1つも勝てなかったときは県大会の結果のほうを採る（秋の準優勝で地区大会へ進み、初戦で負けた年は「準優勝」）。</para>
    /// </summary>
    public static TournamentHistoryEntry? Best(IEnumerable<TournamentHistoryEntry> entries)
    {
        TournamentHistoryEntry? best = null;
        var top = 0;
        foreach (var e in entries)
        {
            var weight = Weight(e);
            if (weight == 0 || weight < top) continue;
            (best, top) = (e, weight);
        }
        return best;
    }

    private static int Weight(TournamentHistoryEntry e)
    {
        var depth = Of(e);
        if (depth == None) return 0;
        return e.Kind switch
        {
            TournamentKind.SummerKoshien or TournamentKind.SenbatsuKoshien => 100 + depth,
            TournamentKind.Jingu => depth >= RoundOf8 ? 20 + depth : RoundOf4,
            TournamentKind.Regional or TournamentKind.SpringRegional => depth >= RoundOf8 ? 10 + depth : RoundOf8,
            TournamentKind.AutumnDistrict or TournamentKind.SpringDistrict => 1,
            _ => 1 + depth,
        };
    }

    private static int RoundNumber(string name)
        => name.EndsWith("回戦", StringComparison.Ordinal)
           && int.TryParse(name.Substring(0, name.Length - 2), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 1;
}
