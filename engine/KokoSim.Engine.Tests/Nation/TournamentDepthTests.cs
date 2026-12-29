using System;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>大会の到達の深さと、いちばん誇れる結果の選び方（記録の画面・設計書06 §3.8）。</summary>
public sealed class TournamentDepthTests
{
    private static TournamentHistoryEntry E(TournamentKind kind, string round, bool champion = false, int year = 1)
        => new(year, kind, round, champion, 7, "優勝校", 13);

    [Theory]
    [InlineData("", false, 0, "")]
    [InlineData("リーグ第2戦", false, 1, "リーグ第2戦")]
    [InlineData("出場校決定戦", false, 1, "出場校決定戦")]
    [InlineData("1回戦", false, 1, "1回戦")]
    [InlineData("3回戦", false, 3, "3回戦")]
    [InlineData("4回戦", false, 4, "4回戦")]
    [InlineData("5回戦", false, 4, "5回戦")]
    [InlineData("準々決勝", false, 5, "ベスト8")]
    [InlineData("準決勝", false, 6, "ベスト4")]
    [InlineData("決勝", false, 7, "準優勝")]
    [InlineData("決勝", true, 8, "優勝")]
    public void Depth_GoesDeeperRoundByRound(string round, bool champion, int depth, string label)
    {
        Assert.Equal(depth, TournamentDepth.Of(round, champion));
        Assert.Equal(label, TournamentDepth.LabelFor(E(TournamentKind.Summer, round, champion)));
    }

    /// <summary>左ほど誇れる。隣どうしを、どちらの順で渡しても左が選ばれる。</summary>
    [Fact]
    public void Best_RanksTheTournamentsTheWayAManagerWouldBoast()
    {
        var order = new[]
        {
            E(TournamentKind.SummerKoshien, "決勝", true),
            E(TournamentKind.SenbatsuKoshien, "準決勝"),
            E(TournamentKind.SummerKoshien, "1回戦"),            // 甲子園は出ただけで、ほかの優勝より上
            E(TournamentKind.Jingu, "決勝", true),
            E(TournamentKind.Jingu, "準々決勝"),
            E(TournamentKind.Regional, "決勝", true),
            E(TournamentKind.SpringRegional, "準々決勝"),
            E(TournamentKind.Summer, "決勝", true),
            E(TournamentKind.Autumn, "決勝"),
            E(TournamentKind.Spring, "準決勝"),
            E(TournamentKind.Jingu, "1回戦"),                    // 1つも勝てなかった上の大会は、県のベスト4より下
            E(TournamentKind.Regional, "1回戦"),
            E(TournamentKind.Summer, "3回戦"),
            E(TournamentKind.Summer, "1回戦"),
            E(TournamentKind.AutumnDistrict, "リーグ第3戦"),
        };
        for (var i = 0; i + 1 < order.Length; i++)
        {
            Assert.Same(order[i], TournamentDepth.Best(new[] { order[i], order[i + 1] }));
            Assert.Same(order[i], TournamentDepth.Best(new[] { order[i + 1], order[i] }));
        }
    }

    [Fact]
    public void Best_TakesTheNewerOne_AndIgnoresTournamentsWeDidNotPlay()
    {
        var older = E(TournamentKind.Summer, "3回戦", year: 2);
        var newer = E(TournamentKind.Summer, "3回戦", year: 5);
        Assert.Same(newer, TournamentDepth.Best(new[] { older, newer, E(TournamentKind.Autumn, "", year: 6) }));
        Assert.Null(TournamentDepth.Best(new[] { E(TournamentKind.SummerKoshien, "") }));
        Assert.Null(TournamentDepth.Best(Array.Empty<TournamentHistoryEntry>()));
    }
}
