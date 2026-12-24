using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// 大会明けの時計送り（issue #1548）。大会は日で進み週暦は開幕時点で止まっているので、
/// 止まっていた週から数えた「M月W週」が大会の最終日の実月日より前に見えないことを固定する。
/// </summary>
public sealed class TournamentClockWeeksTests
{
    private static readonly TournamentSchedule S = new();
    private static readonly SeasonCalendar Cal = new();

    /// <summary>(月, 月内の週) を週インデックスへ。DateOf の逆引きとして往復が合う。</summary>
    [Theory]
    [InlineData(7, 1, 13)]
    [InlineData(7, 10, 14)]
    [InlineData(7, 16, 15)]
    [InlineData(7, 28, 16)]
    [InlineData(7, 31, 17)]
    [InlineData(8, 6, 18)]
    [InlineData(9, 12, 23)]
    [InlineData(9, 30, 24)]   // 9月は3週配分＝30日でも最後の3週目に丸める
    [InlineData(3, 31, 49)]
    public void WeekOf_PicksTheCalendarWeekOfTheRealDate(int month, int day, int week)
        => Assert.Equal(week, Cal.WeekOf(month, day));

    [Fact]
    public void WeekOf_IsConsistentWithDateOf()
    {
        for (var w = 0; w < Cal.WeeksPerYear; w++)
        {
            var d = Cal.DateOf(w);
            Assert.Equal(w, Cal.WeekOf(d.Month, (d.WeekOfMonth - 1) * 7 + 1));
        }
    }

    /// <summary>報告の症状: 7月16日（開幕6日目）に負けたあと、時計は7月2週でなく7月3週以降になる。</summary>
    [Fact]
    public void SummerLossOnJuly16_ClockIsNotBeforeTheDate()
    {
        var open = Cal.SummerTournamentStartWeek;
        var weeks = TournamentDate.ClockWeeksAfter(S, Cal, TournamentKind.Summer, 6, open);
        Assert.Equal(2, weeks);
        AssertClockNotBeforeFinalDate(TournamentKind.Summer, 6, open, weeks);
    }

    /// <summary>夏の県大会の全ての長さ（初日〜神奈川の決勝7月31日）で、明けの時計が最終日より前にならない。</summary>
    [Fact]
    public void Summer_EveryLastDay_ClockIsNotBeforeTheDate()
    {
        var open = Cal.SummerTournamentStartWeek;
        for (var day = 0; day <= 21; day++)
            AssertClockNotBeforeFinalDate(TournamentKind.Summer, day, open,
                TournamentDate.ClockWeeksAfter(S, Cal, TournamentKind.Summer, day, open));
    }

    /// <summary>神奈川200校（21日・決勝7月31日）は7月5週＝引退週（第17週）まで。第18週の新チーム発足を跨がない。</summary>
    [Fact]
    public void Summer_LongestTournament_StopsAtRetireWeek()
    {
        var open = Cal.SummerTournamentStartWeek;
        var weeks = TournamentDate.ClockWeeksAfter(S, Cal, TournamentKind.Summer, 21, open);
        Assert.Equal(Cal.SummerRetireWeek, open + weeks);
    }

    /// <summary>秋季県大会は開幕週（第23週＝9月2週）が実開幕日（9月12日）と揃っているので従来の週数のまま。</summary>
    [Fact]
    public void Autumn_KeepsTheBaselineWeeks()
    {
        var open = Cal.AutumnTournamentStartWeek;
        for (var day = 0; day <= 21; day++)
        {
            var weeks = TournamentDate.ClockWeeksAfter(S, Cal, TournamentKind.Autumn, day, open);
            Assert.Equal(TournamentDate.BaselineClockWeeks(day), weeks);
            AssertClockNotBeforeFinalDate(TournamentKind.Autumn, day, open, weeks);
        }
    }

    /// <summary>
    /// 甲子園・地区大会・神宮・センバツは前の大会や選考発表週の時計から直接つながる＝時計が実月日より手前にいる。
    /// どの長さでも明けの時計が最終日の週に届く。
    /// </summary>
    [Theory]
    [InlineData(TournamentKind.SummerKoshien, 17, 0)]
    [InlineData(TournamentKind.SummerKoshien, 17, 12)]
    [InlineData(TournamentKind.Regional, 25, 8)]
    [InlineData(TournamentKind.Jingu, 28, 9)]
    [InlineData(TournamentKind.SenbatsuKoshien, 39, 12)]
    public void ChainedTournaments_ReachTheFinalDate(TournamentKind kind, int clockWeek, int finalDay)
    {
        var weeks = TournamentDate.ClockWeeksAfter(S, Cal, kind, finalDay, clockWeek);
        AssertClockNotBeforeFinalDate(kind, finalDay, clockWeek, weeks);
    }

    /// <summary>
    /// 大会日数0〜21の全部で「大会中の練習回数＋明けに回す練習回数＝進んだ週数」（issue #2504）。
    /// 大会中の回数は、日送りが使う判定（<see cref="TournamentDate.IsPracticeDay"/>）で練習が当たる日を1日ずつ数える。
    /// 時計だけ進める週数がこの回数とずれると、暦が進んだのに練習・怪我の回復が無い週（または二重の週）ができる。
    /// </summary>
    [Theory]
    [InlineData(TournamentKind.Summer)]
    [InlineData(TournamentKind.Autumn)]
    [InlineData(TournamentKind.Spring)]
    [InlineData(TournamentKind.Regional)]
    [InlineData(TournamentKind.SpringRegional)]
    public void PracticeDaysPlusWeeksAfter_EqualsAdvancedWeeks(TournamentKind kind)
    {
        var open = TournamentDate.OpeningWeek(S, Cal, kind);
        var practicedDays = 0;
        for (var day = 0; day <= 21; day++)
        {
            if (TournamentDate.IsPracticeDay(day)) practicedDays++;
            var weeks = TournamentDate.ClockWeeksAfter(S, Cal, kind, day, open);
            var clockOnly = TournamentDate.PracticedWeeksDuringTournament(day);   // 後始末で時計だけ進める週数
            var after = weeks - clockOnly;                                       // 残り＝通常の練習週として回す
            Assert.True(after >= 0, $"{kind} {day}日目: 進む {weeks}週 < 練習済み {clockOnly}週");
            Assert.True(practicedDays + after == weeks,
                $"{kind} {day}日目: 大会中の練習 {practicedDays}回＋明け {after}回 ≠ 進む {weeks}週");
        }
        Assert.Equal(3, practicedDays);   // 7・14・21日目
    }

    /// <summary>初戦などで7日未満に負けた大会は、進む週の全部を明けの練習週として回す（issue #2504）。</summary>
    [Fact]
    public void LosingWithinAWeek_LeavesEveryAdvancedWeekToPractice()
    {
        for (var day = 0; day <= 6; day++)
        {
            Assert.Equal(0, TournamentDate.PracticedWeeksDuringTournament(day));
            Assert.True(TournamentDate.ClockWeeksAfter(S, Cal, TournamentKind.Autumn, day, Cal.AutumnTournamentStartWeek) >= 1);
        }
    }

    /// <summary>従来の週数（切り捨て・最低1週）より減ることはない＝時計が日付より先にいても戻さない。</summary>
    [Fact]
    public void NeverFewerThanBaseline()
    {
        var weeks = TournamentDate.ClockWeeksAfter(S, Cal, TournamentKind.Summer, 14, 30);
        Assert.Equal(TournamentDate.BaselineClockWeeks(14), weeks);
    }

    /// <summary>
    /// センバツの開幕週（issue #1864）: 開幕日（既定3月19日）が入る暦週を返す単一口。
    /// 選考発表週（第42週＝2月1週）より後＝発表のあと通常運行する週が間に挟まる。
    /// </summary>
    [Fact]
    public void OpeningWeek_SenbatsuKoshien_IsAfterTheAnnounceWeek_AndMatchesWeekOf()
    {
        var week = TournamentDate.OpeningWeek(S, Cal, TournamentKind.SenbatsuKoshien);
        Assert.True(week > Cal.SenbatsuAnnounceWeek, "開幕週が選考発表週より後になっていない");
        var (m, d) = TournamentDate.OpeningOf(S, TournamentKind.SenbatsuKoshien);
        Assert.Equal(Cal.WeekOf(m, d), week);
    }

    /// <summary>
    /// 地区大会・神宮大会の開幕週までの残り週（issue #1847）。既定日程では秋季県大会の後始末（第24週前後）から
    /// 地区大会開幕（第27週）・地区大会の後始末から神宮大会開幕（第31週）まで、いずれも1週以上空く
    /// ＝即座連鎖せず通常モードへ戻ってよい間隔になっている（issue本文の「約3週」の実測固定）。
    /// </summary>
    [Theory]
    [InlineData(TournamentKind.Regional, 24, 3)]
    [InlineData(TournamentKind.Jingu, 28, 3)]
    public void GapWeeksBeforeOpening_DefaultSchedule_IsAtLeastOneWeek(TournamentKind kind, int afterWeek, int expectedGap)
    {
        var gap = TournamentDate.GapWeeksBeforeOpening(S, Cal, kind, afterWeek);
        Assert.Equal(expectedGap, gap);
        Assert.True(gap >= 1, "既定日程では1週以上空く想定（空かないなら即座連鎖の分岐がテストされていない）");
    }

    /// <summary>暦が既に開幕週へ追いついている（固定行事で足止めされた等）ときは0以下＝即座連鎖でよい。</summary>
    [Fact]
    public void GapWeeksBeforeOpening_WhenClockAlreadyReachedOpeningWeek_IsNotPositive()
    {
        var openWeek = TournamentDate.OpeningWeek(S, Cal, TournamentKind.Regional);
        Assert.True(TournamentDate.GapWeeksBeforeOpening(S, Cal, TournamentKind.Regional, openWeek) <= 0);
        Assert.True(TournamentDate.GapWeeksBeforeOpening(S, Cal, TournamentKind.Regional, openWeek + 2) <= 0);
    }

    private static void AssertClockNotBeforeFinalDate(TournamentKind kind, int finalDay, int clockWeek, int weeks)
    {
        var (m, d) = TournamentDate.DateOf(S, kind, finalDay);
        Assert.True(clockWeek + weeks >= Cal.WeekOf(m, d),
            $"{kind} 最終日{finalDay}日目({m}/{d})の後の時計が第{clockWeek + weeks}週で、日付の週（第{Cal.WeekOf(m, d)}週）より前");
    }
}
