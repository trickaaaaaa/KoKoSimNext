using System;
using System.Collections.Generic;

namespace KokoSim.Engine.Season;

/// <summary>1年の並びの1つ。<see cref="YearIndex"/> は年度（1始まり）。センバツは翌年3月の開催だが、年度は変わらない。</summary>
public readonly record struct TournamentYearStep(TournamentKind Kind, int YearIndex);

/// <summary>
/// 大会の無い時期の画面に並べる「大会の一年」（設計書06 §3.5）。どの大会をどの順に並べ、次がどれかを決める純関数。
/// </summary>
public static class TournamentYear
{
    /// <summary>地区予選は、続く県大会と同じ1枚にまとめる。</summary>
    public static TournamentKind MainOf(TournamentKind kind) => kind switch
    {
        TournamentKind.SpringDistrict => TournamentKind.Spring,
        TournamentKind.AutumnDistrict => TournamentKind.Autumn,
        _ => kind,
    };

    /// <summary>
    /// 並べる大会と、次の大会の位置。ふだんは今年度の春からセンバツまで。次の大会が来年度の春になったら（秋の後〜3月）、
    /// 今年度の秋から来年度の甲子園までへずらす＝これから戦う大会がいつも右に続く。
    /// </summary>
    /// <param name="next">次の大会（<see cref="SeasonCalendar"/> が決めた種別。地区予選でもよい）。</param>
    /// <param name="hasSpringRegional">自県に春季地区大会があるか（県大会がそのまま地区大会を兼ねる県には無い）。</param>
    /// <param name="hasAutumnRegional">自県に秋季地区大会があるか。</param>
    public static (IReadOnlyList<TournamentYearStep> Steps, int Next) Around(
        int yearIndex, int week, SeasonCalendar calendar, TournamentKind next, bool hasSpringRegional, bool hasAutumnRegional)
    {
        var main = MainOf(next);
        var firstHalf = new List<TournamentKind> { TournamentKind.Spring };
        if (hasSpringRegional) firstHalf.Add(TournamentKind.SpringRegional);
        firstHalf.Add(TournamentKind.Summer);
        firstHalf.Add(TournamentKind.SummerKoshien);
        var secondHalf = new List<TournamentKind> { TournamentKind.Autumn };
        if (hasAutumnRegional) secondHalf.Add(TournamentKind.Regional);
        secondHalf.Add(TournamentKind.Jingu);
        secondHalf.Add(TournamentKind.SenbatsuKoshien);

        var nextSpring = main == TournamentKind.Spring && week > calendar.SpringTournamentStartWeek;
        var steps = new List<TournamentYearStep>();
        void Add(List<TournamentKind> kinds, int year) { foreach (var k in kinds) steps.Add(new TournamentYearStep(k, year)); }
        if (nextSpring)
        {
            Add(secondHalf, yearIndex);
            Add(firstHalf, yearIndex + 1);
        }
        else
        {
            Add(firstHalf, yearIndex);
            Add(secondHalf, yearIndex);
        }
        return (steps, Math.Max(0, steps.FindIndex(s => s.Kind == main)));
    }
}
