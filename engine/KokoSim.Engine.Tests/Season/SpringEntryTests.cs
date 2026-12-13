using System.Linq;
using KokoSim.Engine.Saves;
using KokoSim.Engine.Season;
using KokoSim.Engine.Season.Events;
using KokoSim.Engine.Tests.Saves;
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
        // 固定行事（入学式は週0）と同じ週に会話を重ねない（1年目は出場確認の代わりに見送りの知らせが同じ週に出る）。
        Assert.Single(Repository(), x => x.Kind == EventKind.Fixed && x.CalendarWeek == e.CalendarWeek && !x.RequiresFirstYear);
        Assert.Single(Repository(), x => x.Kind == EventKind.Fixed && x.CalendarWeek == e.CalendarWeek && !x.RequiresNotFirstYear);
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
    public void LastSpringPlacementIdsAndSeedRanks_RoundTripThroughTheSave_AsOfV63()
    {
        var state = new SaveState
        {
            LastSpringPlacementIds = new System.Collections.Generic.List<int> { -1, 3848, 3867 },
            SpringSeedRanks = new System.Collections.Generic.Dictionary<int, int> { [-1] = 0, [3848] = 1, [3867] = 2 },
            SpringSeedRanksYear = 5,
        };
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(state), out var s, out var err), err);
        Assert.Equal(new System.Collections.Generic.List<int> { -1, 3848, 3867 }, s.LastSpringPlacementIds);
        Assert.Equal(state.SpringSeedRanks, s.SpringSeedRanks);
        Assert.Equal(5, s.SpringSeedRanksYear);
    }

    [Fact]
    public void LastSpringPlacementIdsAndSeedRanks_Unset_RoundTripsAsEmpty()
    {
        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(new SaveState()), out var s, out var err), err);
        Assert.Empty(s.LastSpringPlacementIds);
        Assert.Empty(s.SpringSeedRanks);
        Assert.Equal(0, s.SpringSeedRanksYear);
    }

    /// <summary>v62以前（本項目の追加前）のセーブはキーが無い＝「春季大会の状態が無い」で読める（issue #1818・v63）。</summary>
    [Fact]
    public void V62Save_WithoutSpringPlacementIdsAndSeedRanks_StillLoads_AsEmpty()
    {
        var state = new SaveState
        {
            LastSpringPlacementIds = new System.Collections.Generic.List<int> { -1, 3848 },
            SpringSeedRanks = new System.Collections.Generic.Dictionary<int, int> { [-1] = 0, [3848] = 1 },
            SpringSeedRanksYear = 5,
            ManagerLastGrownYear = 1,
        };
        var json = SaveCodec.Serialize(state);
        var start = json.IndexOf(",\"lastSpringPlacementIds\":", System.StringComparison.Ordinal);
        Assert.True(start >= 0, "lastSpringPlacementIds が直列化されていない");
        var end = json.IndexOf(",\"lastDistrictChampionId\":", System.StringComparison.Ordinal);
        Assert.True(end > start, "lastDistrictChampionId が春季大会の中継値の後に居ない");
        var v62 = json.Remove(start, end - start)
            .Replace($"\"version\":{SaveCodec.CurrentVersion}", "\"version\":62");
        Assert.DoesNotContain("\"lastSpringPlacementIds\"", v62);
        Assert.DoesNotContain("\"springSeedRanks\"", v62);
        Assert.DoesNotContain("\"springSeedRanksYear\"", v62);

        Assert.True(SaveCodec.TryDeserialize(v62, out var s, out var err), err);
        Assert.Empty(s.LastSpringPlacementIds);
        Assert.Empty(s.SpringSeedRanks);
        Assert.Equal(0, s.SpringSeedRanksYear);
        Assert.Equal(1, s.ManagerLastGrownYear);   // 他の項目は素通りで読めている
    }

    /// <summary>
    /// 春の大会の途中（試合と試合の間）でセーブしても、大会の種別・ブラケット・進み具合が往復して続きから戦える
    /// （issue #1818 の完了条件）。大会途中の状態は種別によらず <see cref="TournamentSaveState"/> に載るので、
    /// 春の2種別が名前で書けて読めることを固定する。
    /// </summary>
    [Theory]
    [InlineData(TournamentKind.Spring)]
    [InlineData(TournamentKind.SpringRegional)]
    public void SpringTournamentInProgress_RoundTripsThroughTheSave(TournamentKind kind)
    {
        var s = SaveTestFixtures.BuildRichState();
        s.Tournament = SaveTestFixtures.BuildTournamentState();
        s.Tournament.Kind = kind;

        Assert.True(SaveCodec.TryDeserialize(SaveCodec.Serialize(s), out var back, out var err), err);

        var a = s.Tournament.Runner;
        var b = back.Tournament!.Runner;
        Assert.Equal(kind, back.Tournament.Kind);
        Assert.Equal(a.RoundIndex, b.RoundIndex);
        Assert.Equal(a.RngState, b.RngState);
        Assert.Equal(a.Current, b.Current);
        Assert.Equal(a.Matches, b.Matches);
        Assert.Equal(s.Tournament.FieldSchoolIds, back.Tournament.FieldSchoolIds);
    }

    [Fact]
    public void IsSpring_CoversPrefectureRegionalAndDistrictOnly()
    {
        Assert.True(TournamentKindNames.IsSpring(TournamentKind.Spring));
        Assert.True(TournamentKindNames.IsSpring(TournamentKind.SpringRegional));
        Assert.True(TournamentKindNames.IsSpring(TournamentKind.SpringDistrict));   // 春季地区予選（issue #1819）
        foreach (var k in System.Enum.GetValues<TournamentKind>()
                     .Where(k => k is not (TournamentKind.Spring or TournamentKind.SpringRegional or TournamentKind.SpringDistrict)))
            Assert.False(TournamentKindNames.IsSpring(k), k.ToString());
    }

    private static System.Collections.Generic.IReadOnlyList<GameEvent> Repository() => EventTableTests.RepositoryEvents();
}
