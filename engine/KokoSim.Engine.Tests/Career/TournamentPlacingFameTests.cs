using System.Collections.Generic;
using KokoSim.Engine.Career;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Career;

/// <summary>大会の順位で上がる名声（issue #3524）。</summary>
public sealed class TournamentPlacingFameTests
{
    private const int Me = 7;
    private static readonly CareerCoefficients C = new();

    private static BracketMatch Won(int roundsRemaining) => new("n回戦", roundsRemaining, "自校", "相手", Me, 100 + roundsRemaining, 3, 1, true);
    private static BracketMatch Lost(int roundsRemaining) => new("n回戦", roundsRemaining, "相手", "自校", 100 + roundsRemaining, Me, 3, 1, true);
    private static BracketMatch Other(int roundsRemaining) => new("n回戦", roundsRemaining, "他校", "他校2", 200, 201, 3, 1, false);

    /// <summary>1勝してから、残り <paramref name="lostAt"/> 回戦の所で負けた大会（0＝優勝）。</summary>
    private static List<BracketMatch> Run(int lostAt)
    {
        var list = new List<BracketMatch> { Other(5), Won(5) };
        for (var r = 4; r > lostAt; r--) { list.Add(Other(r)); list.Add(Won(r)); }
        if (lostAt > 0) list.Add(Lost(lostAt));
        return list;
    }

    [Theory]
    [InlineData(TournamentKind.Summer, 2, 3, 4, 6)]
    [InlineData(TournamentKind.Autumn, 1, 2, 3, 4)]
    [InlineData(TournamentKind.Spring, 1, 1, 2, 3)]
    [InlineData(TournamentKind.Regional, 2, 3, 4, 6)]
    [InlineData(TournamentKind.SpringRegional, 2, 3, 4, 6)]
    [InlineData(TournamentKind.Jingu, 2, 3, 4, 6)]
    [InlineData(TournamentKind.SummerKoshien, 4, 6, 8, 10)]
    [InlineData(TournamentKind.SenbatsuKoshien, 4, 6, 8, 10)]
    public void EachPlacing_GivesTheDecidedFame(TournamentKind kind, double best8, double best4, double runnerUp, double champion)
    {
        Assert.Equal(new TournamentPlacingFame.Award("ベスト8", best8), TournamentPlacingFame.Of(kind, Run(3), Me, C));
        Assert.Equal(new TournamentPlacingFame.Award("ベスト4", best4), TournamentPlacingFame.Of(kind, Run(2), Me, C));
        Assert.Equal(new TournamentPlacingFame.Award("準優勝", runnerUp), TournamentPlacingFame.Of(kind, Run(1), Me, C));
        Assert.Equal(new TournamentPlacingFame.Award("優勝", champion), TournamentPlacingFame.Of(kind, Run(0), Me, C));
        Assert.Null(TournamentPlacingFame.Of(kind, Run(4), Me, C));   // ベスト16
    }

    [Fact]
    public void NoWin_NoFame_EvenIfByesCarriedTheTeam()
        => Assert.Null(TournamentPlacingFame.Of(TournamentKind.Summer, new[] { Other(4), Lost(3) }, Me, C));

    /// <summary>3位決定戦は勝っても負けてもベスト4のまま。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ThirdPlaceMatch_DoesNotChangeThePlacing(bool won)
    {
        var list = Run(2);
        list.Add((won ? Won(2) : Lost(2)) with { RoundName = BracketMatch.ThirdPlaceRoundName });
        Assert.Equal(new TournamentPlacingFame.Award("ベスト4", 2.0), TournamentPlacingFame.Of(TournamentKind.Autumn, list, Me, C));
    }

    [Theory]
    [InlineData(TournamentKind.AutumnDistrict)]
    [InlineData(TournamentKind.SpringDistrict)]
    public void DistrictQualifiers_GiveNothing(TournamentKind kind)
        => Assert.Null(TournamentPlacingFame.Of(kind, Run(0), Me, C));
}
