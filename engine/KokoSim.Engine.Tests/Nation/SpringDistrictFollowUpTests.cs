using System.Collections.Generic;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Engine.Tests.Saves;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>春・秋の地区予選の取りこぼし（issue #2362）：転任での免除の付け替え・県大会の開幕日のずらし。</summary>
public sealed class SpringDistrictFollowUpTests
{
    private const int Manager = -1;
    private const int OldSchool = 4001;
    private const int Target = 2002;

    [Fact]
    public void Transfer_WithinThePrefecture_MovesTheManagerExemptionToTheOldSchool()
    {
        var back = SpringExemptTransfer.Remap(new[] { Manager, 2001, 2003 }, Manager, OldSchool, Target, samePrefecture: true);
        Assert.Equal(new[] { OldSchool, 2001, 2003 }, back);
        Assert.DoesNotContain(Manager, back);
    }

    [Fact]
    public void Transfer_ToAnExemptSchool_MakesTheNewManagerSchoolExempt()
    {
        var back = SpringExemptTransfer.Remap(new[] { 2001, Target }, Manager, OldSchool, Target, samePrefecture: true);
        Assert.Equal(new[] { 2001, Manager }, back);
    }

    [Fact]
    public void Transfer_AcrossPrefectures_ClearsTheExemption()
    {
        var back = SpringExemptTransfer.Remap(new[] { Manager, 2001 }, Manager, OldSchool, Target, samePrefecture: false);
        Assert.Empty(back);
    }

    [Fact]
    public void Transfer_WithoutAnExemption_StaysEmpty()
        => Assert.Empty(SpringExemptTransfer.Remap(System.Array.Empty<int>(), Manager, OldSchool, Target, samePrefecture: true));

    /// <summary>発表済みのセンバツの出場校（issue #2464）。並びと校数はそのままで、旧校と転任先だけが入れ替わる。</summary>
    [Theory]
    [InlineData(new[] { 2001, Manager, 2003 }, new[] { 2001, OldSchool, 2003 })]              // 自校だけが選ばれていた
    [InlineData(new[] { 2001, Target, 2003 }, new[] { 2001, Manager, 2003 })]                 // 転任先だけが選ばれていた
    [InlineData(new[] { Manager, 2001, Target }, new[] { OldSchool, 2001, Manager })]         // 両方
    [InlineData(new[] { 2001, 2003 }, new[] { 2001, 2003 })]                                  // どちらも選ばれていない
    [InlineData(new int[0], new int[0])]                                                      // 控えが無い
    public void SchoolIdHandover_SwapsOnlyTheTwoSchools(int[] before, int[] after)
        => Assert.Equal(after, SchoolIdHandover.Remap(before, Manager, OldSchool, Target));

    /// <summary>県大会の日付は地区予選の最終日の翌日から数える（開幕日へ戻らない）。</summary>
    [Fact]
    public void StartOffset_ShiftsThePrefectureTournamentPastTheDistrictFinal()
    {
        var s = new TournamentSchedule();
        Assert.Equal((9, 12), TournamentDate.DateOf(s, TournamentKind.Autumn, 0));
        Assert.Equal((9, 21), TournamentDate.DateOf(s, TournamentKind.Autumn, 0, startOffsetDays: 9));
        Assert.Equal("9月24日", TournamentDate.Label(s, TournamentKind.Autumn, 3, startOffsetDays: 9));
        Assert.Equal((4, 16), TournamentDate.DateOf(s, TournamentKind.Spring, 0, startOffsetDays: 0));
    }

    [Fact]
    public void StartOffset_PushesTheClockPastTheLaterDate()
    {
        var s = new TournamentSchedule();
        var cal = new SeasonCalendar();
        var plain = TournamentDate.ClockWeeksAfter(s, cal, TournamentKind.Autumn, 10, currentWeek: 23);
        var shifted = TournamentDate.ClockWeeksAfter(s, cal, TournamentKind.Autumn, 10, currentWeek: 23, startOffsetDays: 14);
        Assert.True(shifted > plain, $"plain={plain} shifted={shifted}");
    }

    [Fact]
    public void LastDayOf_KnockoutIsTheFinalsDay()
    {
        var s = new TournamentSchedule();
        var field = new List<School> { new() { Id = Manager, Name = "自校", PrefectureId = 10, Strength = 60 } };
        for (var i = 0; i < 11; i++)
            field.Add(new School { Id = 500 + i, Name = $"校{i}", PrefectureId = 10, Strength = 30 + i * 4 });
        var runner = new TournamentRunner(field, field[0], new NationCoefficients(),
            new KokoSim.Engine.Core.Xoshiro256Random(1UL), s, "テスト");

        Assert.Equal(s.FinalDay(runner.TotalRounds, runner.FieldSize), TournamentDate.LastDayOf(s, runner));
        Assert.True(TournamentDate.LastDayOf(s, runner) > s.FirstRoundDay);
    }

    [Fact]
    public void TournamentSave_CarriesTheStartOffset_AndOldSavesReadAsZero()
    {
        var state = SaveTestFixtures.BuildRichState();
        state.Tournament = SaveTestFixtures.BuildTournamentState();
        state.Tournament.StartOffsetDays = 11;

        var json = SaveCodec.Serialize(state);
        Assert.True(SaveCodec.TryDeserialize(json, out var back, out var err), err);
        Assert.Equal(11, back.Tournament!.StartOffsetDays);

        var stripped = System.Text.RegularExpressions.Regex.Replace(json, "\"startOffsetDays\":\\d+,?", "");
        Assert.True(SaveCodec.TryDeserialize(stripped, out var old, out var err2), err2);
        Assert.Equal(0, old.Tournament!.StartOffsetDays);
    }
}
