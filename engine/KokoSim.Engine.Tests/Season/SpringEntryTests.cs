using System.Linq;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Engine.Season.Events;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>春季大会②（issue #1813）: 県大会の開幕の暦・参加確認の会話・辞退（夏はノーシード）。</summary>
public sealed class SpringEntryTests
{
    private readonly SeasonCalendar _cal = new();

    [Fact]
    public void SpringStartsOnItsWeek_AndOnlyThere()
    {
        Assert.Equal(TournamentKind.Spring, _cal.TournamentStartingAt(_cal.SpringTournamentStartWeek));
        for (var w = 0; w < _cal.WeeksPerYear; w++)
        {
            if (w == _cal.SpringTournamentStartWeek) continue;
            Assert.NotEqual(TournamentKind.Spring, _cal.TournamentStartingAt(w));
            Assert.NotEqual(TournamentKind.SpringRegional, _cal.TournamentStartingAt(w));
        }
    }

    [Fact]
    public void DecliningSpring_StartsNothingThatWeek_AndLeavesTheRestOfTheYearAlone()
    {
        Assert.Null(_cal.TournamentStartingAt(_cal.SpringTournamentStartWeek, springDeclined: true));
        Assert.Equal(TournamentKind.Summer, _cal.TournamentStartingAt(_cal.SummerTournamentStartWeek, springDeclined: true));
        Assert.Equal(TournamentKind.Autumn, _cal.TournamentStartingAt(_cal.AutumnTournamentStartWeek, springDeclined: true));
    }

    [Fact]
    public void AskWeek_IsTheWeekBeforeOpening_AndMatchesTheEventTable()
    {
        Assert.Equal(_cal.SpringTournamentStartWeek - 1, _cal.SpringEntryAskWeek);
        var e = Repository().Single(x => x.Id == "spring_entry");
        Assert.Equal(EventKind.Fixed, e.Kind);
        Assert.Equal(_cal.SpringEntryAskWeek, e.CalendarWeek);
        // 固定行事（入学式は週0）と同じ週に会話を重ねない。
        Assert.Single(Repository(), x => x.Kind == EventKind.Fixed && x.CalendarWeek == e.CalendarWeek);
    }

    [Fact]
    public void NextTournament_CountsDownToSpring_ThenSummer()
    {
        Assert.Equal((TournamentKind.Spring, 2), _cal.NextTournament(0));
        Assert.Equal((TournamentKind.Spring, 1), _cal.NextTournament(1));
        Assert.Equal((TournamentKind.Spring, 0), _cal.NextTournament(2));
        Assert.Equal((TournamentKind.Summer, _cal.SummerTournamentStartWeek - 3), _cal.NextTournament(3));
        Assert.Equal((TournamentKind.Autumn, 0), _cal.NextTournament(_cal.AutumnTournamentStartWeek));
    }

    [Fact]
    public void NextTournament_AfterAutumn_IsNextYearsSpring()
    {
        var w = _cal.AutumnTournamentStartWeek + 1;
        Assert.Equal((TournamentKind.Spring, _cal.WeeksPerYear - w + _cal.SpringTournamentStartWeek), _cal.NextTournament(w));
        Assert.Equal(TournamentKind.Spring, _cal.NextTournament(_cal.WeeksPerYear - 1).Kind);
    }

    [Fact]
    public void NextTournament_WhenDeclined_SkipsSpringThisYearOnly()
    {
        Assert.Equal((TournamentKind.Summer, _cal.SummerTournamentStartWeek), _cal.NextTournament(0, springDeclined: true));
        Assert.Equal((TournamentKind.Summer, _cal.SummerTournamentStartWeek - 2), _cal.NextTournament(2, springDeclined: true));
        // 秋の後は翌年の春＝まだ聞いていないので辞退は見ない。
        var w = _cal.AutumnTournamentStartWeek + 1;
        Assert.Equal(TournamentKind.Spring, _cal.NextTournament(w, null, springDeclined: true).Kind);
    }

    [Fact]
    public void SeasonTransition_OnSpringWeek_EntersSpringUnlessDeclined()
    {
        var roster = new System.Collections.Generic.List<DevelopingPlayer>();
        Assert.Equal(TournamentKind.Spring,
            SeasonTransitions.OnWeekEntered(roster, _cal.SpringTournamentStartWeek, _cal).TournamentStarting);
        Assert.Null(SeasonTransitions.OnWeekEntered(roster, _cal.SpringTournamentStartWeek, _cal, springDeclined: true)
            .TournamentStarting);
    }

    [Fact]
    public void SpringEntryEvent_AsksWithTwoChoices_AndAnswersBoth()
    {
        var e = Repository().Single(x => x.Id == "spring_entry");
        Assert.Equal(new[] { EventStance.SpringEnter, EventStance.SpringDecline }, e.Choices.Select(c => c.Stance).ToArray());
        Assert.All(e.Choices, c => Assert.Equal(1.0, c.ImproveProb));
        foreach (var stance in new[] { EventStance.SpringEnter, EventStance.SpringDecline })
            Assert.Contains(e.Outcomes, o => o.Stance == stance && o.Improved);
        Assert.True(EventStances.IsSpringDecision(EventStance.SpringEnter));
        Assert.True(EventStances.IsSpringDecision(EventStance.SpringDecline));
        Assert.False(EventStances.MovesCohesion(EventStance.SpringDecline));
        Assert.False(EventStances.IsCampDecision(EventStance.SpringEnter));
    }

    [Fact]
    public void SpringDeclinedYear_RoundTripsThroughTheSave_AndOldSavesReadAsNotDeclined()
    {
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(new SaveState { SpringDeclinedYear = 3 }), out var back, out var err1), err1);
        Assert.Equal(3, back.SpringDeclinedYear);

        var json = SaveCodec.Serialize(new SaveState { SpringDeclinedYear = 3 });
        var stripped = System.Text.RegularExpressions.Regex.Replace(json, "\"springDeclinedYear\":\\d+,?", "")
            .Replace(",}", "}");
        Assert.DoesNotContain("springDeclinedYear", stripped);
        Assert.True(SaveCodec.TryDeserialize(stripped, out var old, out var err2), err2);
        Assert.Equal(0, old.SpringDeclinedYear);
    }

    [Fact]
    public void IsSpring_CoversPrefectureAndRegionalOnly()
    {
        Assert.True(TournamentKindNames.IsSpring(TournamentKind.Spring));
        Assert.True(TournamentKindNames.IsSpring(TournamentKind.SpringRegional));
        foreach (var k in System.Enum.GetValues<TournamentKind>().Where(k => k is not (TournamentKind.Spring or TournamentKind.SpringRegional)))
            Assert.False(TournamentKindNames.IsSpring(k), k.ToString());
    }

    private static System.Collections.Generic.IReadOnlyList<GameEvent> Repository() => EventTableTests.RepositoryEvents();
}
