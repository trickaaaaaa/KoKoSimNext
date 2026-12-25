using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// 年間カレンダー（設計書03 §2）の週→暦変換。4月始まり・50週。
/// 合宿/引退のアンカー（夏合宿=第18週≒8月, 冬合宿=第38週≒1月）に整合することを検証する。
/// </summary>
public sealed class SeasonCalendarTests
{
    private readonly SeasonCalendar _cal = new();

    [Fact]
    public void DateOf_SeasonStart_IsAprilWeek1()
    {
        var (month, wom, yo) = _cal.DateOf(0);
        Assert.Equal(4, month);
        Assert.Equal(1, wom);
        Assert.Equal(0, yo);
    }

    [Theory]
    [InlineData(0, 4, 1, 0)]    // シーズン頭 = 4月1週目
    [InlineData(17, 7, 5, 0)]   // 3年引退 = 7月末
    [InlineData(18, 8, 1, 0)]   // 夏合宿 = 8月頭
    [InlineData(38, 1, 1, 1)]   // 冬合宿 = 翌1月
    [InlineData(49, 3, 4, 1)]   // 最終週 = 翌3月4週目
    public void DateOf_MatchesCalendarAnchors(int week, int month, int weekOfMonth, int yearOffset)
    {
        var d = _cal.DateOf(week);
        Assert.Equal((month, weekOfMonth, yearOffset), (d.Month, d.WeekOfMonth, d.YearOffset));
    }

    [Fact]
    public void DateOf_SummerRetireWeek_IsLateJuly()
    {
        // 3年引退週(第17週≒7月末)は7月であること。
        var (month, _, _) = _cal.DateOf(_cal.SummerRetireWeek);
        Assert.Equal(7, month);
    }

    [Fact]
    public void DateOf_SummerTournamentStartWeek_IsEarlyJuly()
    {
        // 夏の地方大会開幕週(第13週)は7月1週目であること（OPEN-QUESTIONS Q23で早期化。現実の夏予選＝7月上旬開幕）。
        var (month, wom, _) = _cal.DateOf(_cal.SummerTournamentStartWeek);
        Assert.Equal((7, 1), (month, wom));
        // 開幕(13)→引退(17)は同月内に中4週の余裕がある（大会モードは1週内で消化）。
        Assert.True(_cal.SummerRetireWeek - _cal.SummerTournamentStartWeek >= 3);
    }

    [Fact]
    public void DateOf_JanToMar_AreNextCalendarYear()
    {
        // 後半の1〜3月は暦年が翌年(YearOffset=1)。
        for (var w = 0; w < _cal.WeeksPerYear; w++)
        {
            var (month, _, yo) = _cal.DateOf(w);
            Assert.Equal(month <= 3 ? 1 : 0, yo);
        }
    }

    // --- 次の公式戦（issue #582: トップバーのカウントダウン） ---

    [Theory]
    [InlineData(0, TournamentKind.Spring, 2)]    // シーズン頭 → 春季県大会まで2週（issue #1813）
    [InlineData(2, TournamentKind.Spring, 0)]    // 春の開幕週＝開催中
    [InlineData(3, TournamentKind.Summer, 10)]   // 春の翌週からは夏を指す
    [InlineData(12, TournamentKind.Summer, 1)]   // 夏の前週
    [InlineData(13, TournamentKind.Summer, 0)]   // 夏の開幕週＝開催中
    [InlineData(14, TournamentKind.Autumn, 9)]   // 夏の翌週からは秋を指す（旧実装はここから負＝ずっと開催中だった）
    [InlineData(22, TournamentKind.Autumn, 1)]   // 秋の前週
    [InlineData(23, TournamentKind.Autumn, 0)]   // 秋の開幕週＝開催中
    [InlineData(24, TournamentKind.Spring, 28)]  // 秋の翌週からは翌年の春へ折り返す
    [InlineData(49, TournamentKind.Spring, 3)]   // 最終週 → 翌年の春まで3週
    public void NextTournament_SwitchesKindAndWrapsAtYearEnd(int week, TournamentKind kind, int weeksLeft)
    {
        Assert.Equal((kind, weeksLeft), _cal.NextTournament(week));
    }

    // --- 出場が決まった大会を数える（センバツ・地区大会・神宮） ---

    [Theory]
    [InlineData(24, 18)]   // 秋の後・選考待ちの冬のはじめ
    [InlineData(30, 12)]
    [InlineData(41, 1)]    // 選考発表の前週
    [InlineData(42, 0)]    // 発表週（2月1週目）＝センバツ開幕
    public void NextTournament_SenbatsuBerth_CountsDownToAnnounceWeek(int week, int weeksLeft)
    {
        var entered = new[] { TournamentKind.SenbatsuKoshien };
        Assert.Equal((TournamentKind.SenbatsuKoshien, weeksLeft), _cal.NextTournament(week, entered));
    }

    [Fact]
    public void NextTournament_SenbatsuCandidate_NeverReachesZeroBeforeAnnounceWeek()
    {
        // 候補の年は「発表まで残り○週」を数える。発表週より前に「開催中（残り0）」へは落ちない（当落を読ませない・#1863）。
        var entered = new[] { TournamentKind.SenbatsuKoshien };
        for (var w = _cal.AutumnTournamentStartWeek + 1; w < _cal.SenbatsuAnnounceWeek; w++)
        {
            var (kind, left) = _cal.NextTournament(w, entered);
            Assert.Equal(TournamentKind.SenbatsuKoshien, kind);
            Assert.Equal(_cal.SenbatsuAnnounceWeek - w, left);
            Assert.True(left > 0);
        }
    }

    [Theory]
    [InlineData(TournamentKind.Regional)]
    [InlineData(TournamentKind.Jingu)]
    public void NextTournament_ChainedTournament_IsLiveWhenEntered(TournamentKind kind)
    {
        Assert.Equal((kind, 0), _cal.NextTournament(24, new[] { kind }));
    }

    [Fact]
    public void NextTournament_NothingEntered_FallsBackToSummerAndAutumn()
    {
        for (var w = 0; w < _cal.WeeksPerYear; w++)
        {
            Assert.Equal(_cal.NextTournament(w), _cal.NextTournament(w, System.Array.Empty<TournamentKind>()));
            Assert.Equal(_cal.NextTournament(w), _cal.NextTournament(w, null));
        }
    }

    [Fact]
    public void NextTournament_EnteredOutsideTheWindow_IsIgnored()
    {
        var entered = new[] { TournamentKind.SenbatsuKoshien };
        // 秋の開幕前・秋の開幕週・センバツ開幕後は、決まっていても従来どおり。
        foreach (var w in new[] { 0, 13, 22, 23, 43, 49 })
            Assert.Equal(_cal.NextTournament(w), _cal.NextTournament(w, entered));
    }

    [Fact]
    public void NextTournament_NeverGoesNegative_AndCountsDownByOne()
    {
        // 全50週で残り週が非負（「開催中」は春・夏・秋の開幕週の3回だけ）。
        var live = 0;
        for (var w = 0; w < _cal.WeeksPerYear; w++)
        {
            var (_, left) = _cal.NextTournament(w);
            Assert.True(left >= 0, $"第{w}週の残り週が負: {left}");
            if (left == 0) live++;
        }
        Assert.Equal(3, live);   // 春・夏・秋の開幕週

        // 週が1つ進むと残りはちょうど1つ減る（開幕週で次の大会へ乗り換わる所を除く）。
        for (var w = 0; w < _cal.WeeksPerYear - 1; w++)
        {
            var (kind, left) = _cal.NextTournament(w);
            var (nextKind, nextLeft) = _cal.NextTournament(w + 1);
            if (kind == nextKind) Assert.Equal(left - 1, nextLeft);
        }
    }

    [Fact]
    public void NextTournament_StartWeeks_AgreeWithTournamentStartingAt()
    {
        // 「開催中(残り0)」と「その週に開幕する大会がある」は同じ週でなければならない。
        for (var w = 0; w < _cal.WeeksPerYear; w++)
        {
            var (kind, left) = _cal.NextTournament(w);
            Assert.Equal(left == 0 ? kind : (TournamentKind?)null, _cal.TournamentStartingAt(w));
        }
    }

    // 入部予定者の確定週（issue #587）: 暦の3月1週目でなければならない。
    // 週番号を直に持つ定数なので、月配分（WeeksPerMonth）を触ると黙ってずれる＝ここで固定する。
    [Fact]
    public void ProspectConfirmWeek_IsFirstWeekOfMarch()
    {
        var (month, weekOfMonth, yearOffset) = _cal.DateOf(_cal.ProspectConfirmWeek);
        Assert.Equal(3, month);
        Assert.Equal(1, weekOfMonth);
        Assert.Equal(1, yearOffset);   // 3月は年度開始の翌暦年

        // 年度替わり（週0）より前で、その年の秋の大会より後（＝その年度の結果が出そろっている）。
        Assert.True(_cal.ProspectConfirmWeek > _cal.AutumnTournamentStartWeek);
        Assert.True(_cal.ProspectConfirmWeek < _cal.WeeksPerYear);

        for (var w = 0; w < _cal.WeeksPerYear; w++)
            Assert.Equal(w == _cal.ProspectConfirmWeek, _cal.IsProspectConfirmWeek(w));
    }

    // センバツ選考発表週（設計書05 §1.5b・issue #1732）: 2月1週目＝第42週に固定。
    // 神宮大会（11月頃）〜選考発表の間に現実の実プレイ週（冬合宿）が挟まるため、
    // 地区大会・神宮大会と違い週アンカーが要る＝ここで固定する。
    [Fact]
    public void SenbatsuAnnounceWeek_IsFebruaryWeek1_AfterWinterCamp_NoCollision()
    {
        var (month, weekOfMonth, yearOffset) = _cal.DateOf(_cal.SenbatsuAnnounceWeek);
        Assert.Equal(2, month);
        Assert.Equal(1, weekOfMonth);
        Assert.Equal(1, yearOffset);
        Assert.Equal(42, _cal.SenbatsuAnnounceWeek);
        Assert.NotEqual(_cal.WinterGrowthNodeWeek, _cal.SenbatsuAnnounceWeek);
        Assert.True(_cal.WinterGrowthNodeWeek < _cal.SenbatsuAnnounceWeek);

        Assert.True(_cal.SenbatsuAnnounceWeek > _cal.WinterCampWeek);
        Assert.NotEqual(_cal.WinterCampWeek, _cal.SenbatsuAnnounceWeek);
        Assert.NotEqual(_cal.DraftWeek, _cal.SenbatsuAnnounceWeek);
        Assert.NotEqual(_cal.RecruitListWeek, _cal.SenbatsuAnnounceWeek);
        Assert.NotEqual(_cal.ProspectConfirmWeek, _cal.SenbatsuAnnounceWeek);
        Assert.True(_cal.SenbatsuAnnounceWeek < _cal.ProspectConfirmWeek);

        for (var w = 0; w < _cal.WeeksPerYear; w++)
            Assert.Equal(w == _cal.SenbatsuAnnounceWeek, _cal.IsSenbatsuAnnounceWeek(w));
    }

    // 1年を1週ずつ送ったとき、選考発表の週は1回だけ通る。2月1週目より前には1回も通らない（issue #1732）。
    [Fact]
    public void SenbatsuAnnounceWeek_IsPassedExactlyOnce_AndNeverBeforeFebruary()
    {
        var hits = new System.Collections.Generic.List<int>();
        for (var w = 0; w < _cal.WeeksPerYear; w++)
            if (_cal.IsSenbatsuAnnounceWeek(w)) hits.Add(w);

        var only = Assert.Single(hits);
        var (month, _, yearOffset) = _cal.DateOf(only);
        Assert.Equal((2, 1), (month, yearOffset));
        for (var w = 0; w < only; w++) Assert.False(_cal.IsSenbatsuAnnounceWeek(w));
    }

    [Fact]
    public void DateOf_CoversExactlyFiftyWeeks_NoGaps()
    {
        // 全50週が (月,週目) で連番になり、月ごとの週目が1から始まること。
        var seenWeeks = 0;
        var prevMonth = 0;
        for (var w = 0; w < _cal.WeeksPerYear; w++)
        {
            var (month, wom, _) = _cal.DateOf(w);
            if (month != prevMonth) { Assert.Equal(1, wom); prevMonth = month; }
            seenWeeks++;
        }
        Assert.Equal(50, seenWeeks);
    }
}
