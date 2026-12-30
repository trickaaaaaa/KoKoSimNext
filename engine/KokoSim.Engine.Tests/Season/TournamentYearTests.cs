using System.Linq;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>大会の無い時期の画面に並べる「大会の一年」（設計書06 §3.5）。</summary>
public sealed class TournamentYearTests
{
    private static readonly SeasonCalendar Calendar = new();

    private static string Text(int week, TournamentKind next, bool springRegional = true, bool autumnRegional = true)
    {
        var (steps, at) = TournamentYear.Around(5, week, Calendar, next, springRegional, autumnRegional);
        return string.Join(" ", steps.Select((s, i) => (i == at ? "*" : "") + s.Kind + s.YearIndex));
    }

    [Fact]
    public void UntilTheAutumn_ShowsThisYear_FromSpringToTheSenbatsu()
    {
        const string rest = "SummerKoshien5 Autumn5 Regional5 Jingu5 SenbatsuKoshien5";
        Assert.Equal("*Spring5 SpringRegional5 Summer5 " + rest, Text(0, TournamentKind.Spring));
        Assert.Equal("*Spring5 SpringRegional5 Summer5 " + rest, Text(Calendar.SpringTournamentStartWeek, TournamentKind.SpringDistrict));
        Assert.Equal("Spring5 SpringRegional5 *Summer5 " + rest, Text(6, TournamentKind.Summer));
        Assert.Equal("Spring5 *SpringRegional5 Summer5 " + rest, Text(5, TournamentKind.SpringRegional));
        Assert.Equal("Spring5 SpringRegional5 Summer5 SummerKoshien5 *Autumn5 Regional5 Jingu5 SenbatsuKoshien5", Text(18, TournamentKind.AutumnDistrict));
        Assert.Equal("Spring5 SpringRegional5 Summer5 SummerKoshien5 Autumn5 Regional5 Jingu5 *SenbatsuKoshien5", Text(40, TournamentKind.SenbatsuKoshien));
    }

    /// <summary>秋の後に次が来年の春になったら、終わった大会は秋からだけにして、来年の甲子園まで見せる。</summary>
    [Fact]
    public void AfterTheAutumn_RollsOverToNextYear()
        => Assert.Equal(
            "Autumn5 Regional5 Jingu5 SenbatsuKoshien5 *Spring6 SpringRegional6 Summer6 SummerKoshien6",
            Text(30, TournamentKind.Spring));

    /// <summary>県大会が地区大会を兼ねる県（北海道・東京の秋）では、地区大会の1枚を出さない。</summary>
    [Fact]
    public void PrefecturesWithoutARegional_SkipThatCard()
    {
        Assert.Equal("Spring5 *Summer5 SummerKoshien5 Autumn5 Jingu5 SenbatsuKoshien5", Text(6, TournamentKind.Summer, false, false));
        Assert.Equal("Autumn5 Jingu5 SenbatsuKoshien5 *Spring6 SpringRegional6 Summer6 SummerKoshien6", Text(30, TournamentKind.Spring, true, false));
    }

    /// <summary>暦が返すどの週の「次の大会」も、並びの中で必ず見つかる。</summary>
    [Fact]
    public void TheNextTournament_IsAlwaysInTheRow()
    {
        for (var week = 0; week < Calendar.WeeksPerYear; week++)
        {
            var next = Calendar.NextTournament(week).Kind;
            var (steps, at) = TournamentYear.Around(1, week, Calendar, next, true, true);
            Assert.Equal(8, steps.Count);
            Assert.Equal(next, steps[at].Kind);
            Assert.Equal(week > Calendar.AutumnTournamentStartWeek ? 2 : 1, steps[at].YearIndex);
        }
    }
}
