using System;
using KokoSim.Engine.Nation.Tournaments;

namespace KokoSim.Engine.Season;

/// <summary>
/// 大会期間だけに持たせる実月日（issue #583）。
///
/// <para><b>週暦（<see cref="SeasonCalendar"/>）は触らない。</b> ゲーム内暦は 50週×7日＝350日で実暦365日と
/// 一致せず、<c>MonthOrder</c>／<c>WeeksPerMonth</c> は<b>週配分の表示用</b>で月の実日数と対応していない
/// （例: 7月は5週配分＝35日ぶん）。「週→実月日」を素朴に作ると月末を突き抜けるので、
/// <b>大会種別ごとの実開幕月日＋大会内経過日</b>だけを実カレンダーで数える。
/// これなら成長段階・合宿・引退週の判定に一切触らない＝帯へ波及しない。</para>
///
/// <para>閏年は扱わない（大会は7月／9月開幕で2月を跨がない）。年跨ぎも起きない。</para>
/// </summary>
public static class TournamentDate
{
    private static readonly int[] DaysInMonth = { 31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31 };

    /// <summary>その月の日数（1〜12月。範囲外は31を返す＝落とさない）。</summary>
    public static int DaysIn(int month)
        => month >= 1 && month <= 12 ? DaysInMonth[month - 1] : 31;

    /// <summary>
    /// 開幕月日から <paramref name="dayOffset"/> 日後の月日（月跨ぎを繰り上げる）。
    /// <paramref name="dayOffset"/> が0なら開幕日そのもの。12月を越えたら1月へ折り返す。
    /// </summary>
    public static (int Month, int Day) AddDays(int openMonth, int openDay, int dayOffset)
    {
        var month = Math.Clamp(openMonth, 1, 12);
        var day = Math.Max(1, openDay) + Math.Max(0, dayOffset);
        while (day > DaysIn(month))
        {
            day -= DaysIn(month);
            month = month == 12 ? 1 : month + 1;
        }
        return (month, day);
    }

    /// <summary>大会種別ごとの実開幕月日（<see cref="TournamentSchedule"/> ＝ YAML 駆動）。</summary>
    public static (int Month, int Day) OpeningOf(TournamentSchedule schedule, TournamentKind kind) => kind switch
    {
        TournamentKind.Spring or TournamentKind.SpringDistrict => (schedule.SpringOpenMonth, schedule.SpringOpenDay),
        TournamentKind.SpringRegional => (schedule.SpringRegionalOpenMonth, schedule.SpringRegionalOpenDay),
        TournamentKind.Summer => (schedule.SummerOpenMonth, schedule.SummerOpenDay),
        TournamentKind.SummerKoshien => (schedule.KoshienOpenMonth, schedule.KoshienOpenDay),
        TournamentKind.Regional => (schedule.RegionalOpenMonth, schedule.RegionalOpenDay),
        TournamentKind.Jingu => (schedule.JinguOpenMonth, schedule.JinguOpenDay),
        TournamentKind.SenbatsuKoshien => (schedule.SenbatsuOpenMonth, schedule.SenbatsuOpenDay),
        _ => (schedule.AutumnOpenMonth, schedule.AutumnOpenDay),
    };

    /// <summary>
    /// 大会内経過日（0＝開幕日）の実月日。<paramref name="startOffsetDays"/> は開幕日を後ろへずらす日数
    /// （地区予選のあとの県大会は、地区予選の最終日の翌日から始まる・issue #2362）。
    /// </summary>
    public static (int Month, int Day) DateOf(
        TournamentSchedule schedule, TournamentKind kind, int tournamentDay, int startOffsetDays = 0)
    {
        var (m, d) = OpeningOf(schedule, kind);
        return AddDays(m, d, tournamentDay + Math.Max(0, startOffsetDays));
    }

    /// <summary>
    /// 大会の最終日（0＝開幕日）。勝ち抜き戦は決勝の日、ブロックリーグ戦は最終節の日。自校が先に敗退して
    /// 大会モードを抜けたあとも、大会そのものが終わる日を返す（地区予選のあとの県大会の開幕日の材料・issue #2362）。
    /// </summary>
    public static int LastDayOf(TournamentSchedule schedule, ITournamentRunner runner)
        => runner is BlockLeagueRunner
            ? schedule.LeagueMatchDay(Math.Max(0, runner.TotalRounds - 1))
            : schedule.FinalDay(runner.TotalRounds, runner.FieldSize);

    /// <summary>
    /// その大会が開幕日の入る暦週（<see cref="SeasonCalendar.WeekOf"/>）で開幕する種別について、
    /// 暦週に大会モードへ入る口（issue #1864）。センバツ（選考発表週と開幕週が分かれる大会）も使う。
    /// 地区大会・神宮大会・春季地区大会も同じ口で開幕週を引く（<c>GameClock</c> が使う）。
    /// <see cref="SeasonCalendar.TournamentStartingAt"/> が返すのは夏・秋・春の県大会の3つだけ（センバツの選考発表週・開幕週は <c>GameClock</c> が別に判定する）。
    /// </summary>
    public static int OpeningWeek(TournamentSchedule schedule, SeasonCalendar calendar, TournamentKind kind)
    {
        var (month, day) = OpeningOf(schedule, kind);
        return calendar.WeekOf(month, day);
    }

    /// <summary>
    /// 前段の大会の後始末時点（<paramref name="currentWeek"/>）から、この大会の開幕週までの残り週（issue #1847）。
    /// 1以上＝即座連鎖せず通常モードへ戻し、開幕週まで控える（<see cref="OpeningWeek"/> まで練習・イベント等が普通に回る）。
    /// 0以下＝暦が既に開幕週に追いついている（固定行事と重なって足止めされた等）ので即座に連鎖してよい。
    /// 地区大会・神宮大会（<see cref="TournamentKind.Regional"/>／<see cref="TournamentKind.Jingu"/>）が使う。
    /// 甲子園（<see cref="TournamentKind.SummerKoshien"/>）は対象外＝常に即座連鎖（オーナー決定 2026-11-29）。
    /// </summary>
    public static int GapWeeksBeforeOpening(TournamentSchedule schedule, SeasonCalendar calendar, TournamentKind kind, int currentWeek)
        => OpeningWeek(schedule, calendar, kind) - currentWeek;

    /// <summary>
    /// 大会明けの時計送りの下限＝従来の数え方（最終日が入る週までの切り捨て・最低1週）。
    /// <b>大会中に練習が当たった週数ではない</b>＝1〜6日で終わった大会では練習が1回も当たらないのに1を返す（issue #2504）。
    /// 練習済みの週数は <see cref="PracticedWeeksDuringTournament"/>。
    /// </summary>
    public static int BaselineClockWeeks(int tournamentDay) => Math.Max(1, tournamentDay / 7);

    /// <summary>
    /// 大会のこの日（大会内経過日・初日は0）に練習1週ぶんが当たるか（7日ごとに1回）。日送り（GameSession.AdvanceDay）が使う。
    /// </summary>
    public static bool IsPracticeDay(int tournamentDay) => tournamentDay > 0 && tournamentDay % 7 == 0;

    /// <summary>
    /// 大会中に実際に練習が当たった週数＝1日目からこの日までの <see cref="IsPracticeDay"/> の回数。
    /// 1〜6日で負けると0（issue #2504）。大会明けは <see cref="ClockWeeksAfter"/> からこれを引いた週数を通常の練習週として回す。
    /// </summary>
    public static int PracticedWeeksDuringTournament(int tournamentDay) => tournamentDay / 7;

    /// <summary>
    /// 大会明けに共有週を進める週数（issue #1548）。大会は日で進み週暦は開幕時点で止まっているので、
    /// 従来の切り捨て（<see cref="BaselineClockWeeks"/>）だけだと、止まっていた週から数えた「M月W週」が
    /// 最終日の実月日より前に見える（7月16日に負けたのに7月2週）。そこで最終日の実月日が入る週
    /// （<see cref="SeasonCalendar.WeekOf"/>）まで進める。<paramref name="currentWeek"/> は止まっている現在の週。
    /// 従来の週数より少なくなることはない（時計が日付より先にいるときは従来どおり）。
    /// </summary>
    public static int ClockWeeksAfter(
        TournamentSchedule schedule, SeasonCalendar calendar, TournamentKind kind, int tournamentDay, int currentWeek,
        int startOffsetDays = 0)
    {
        var (month, day) = DateOf(schedule, kind, tournamentDay, startOffsetDays);
        return Math.Max(BaselineClockWeeks(tournamentDay), calendar.WeekOf(month, day) - currentWeek);
    }

    /// <summary>表示文字列（"7月13日"）。書式を画面ごとに作らないための単一ソース。</summary>
    public static string Label(TournamentSchedule schedule, TournamentKind kind, int tournamentDay, int startOffsetDays = 0)
    {
        var (m, d) = DateOf(schedule, kind, tournamentDay, startOffsetDays);
        return m + "月" + d + "日";
    }
}
