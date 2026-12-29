using System;
using System.Linq;
using KokoSim.Engine.Stats;
using Xunit;

namespace KokoSim.Engine.Tests.Stats;

/// <summary>公式戦の台帳から引く「自慢の試合」（記録の画面のカード・設計書06 §3.8）。</summary>
public sealed class MatchHighlightsTests
{
    private static MatchRecord M(int year, int own, int opponent) => new() { Year = year, OwnRuns = own, OpponentRuns = opponent };

    [Fact]
    public void HighestScoringWin_IgnoresLosses_ThenPrefersFewerRunsAllowed_ThenTheNewerOne()
    {
        var records = new[] { M(1, 15, 18), M(1, 11, 4), M(2, 11, 2), M(3, 11, 2), M(3, 11, 9), M(4, 0, 3) };
        Assert.Same(records[3], MatchHighlights.HighestScoringWin(records));
        Assert.Null(MatchHighlights.HighestScoringWin(new[] { M(1, 15, 18), M(1, 3, 3) }));
    }

    [Theory]
    [InlineData("", 0, -1)]
    [InlineData("LLD", 0, -1)]
    [InlineData("WLWWLW", 2, 3)]
    [InlineData("WWLWW", 2, 4)]        // 同じ長さなら新しいほう
    [InlineData("WWDWL", 3, 3)]        // 引き分けは切らないし、数えない
    [InlineData("WWWD", 3, 2)]         // 最後の試合は、引き分けでなく最後の勝ち
    public void LongestWinStreak_CountsWinsUntilALoss(string games, int length, int lastIndex)
    {
        var records = games.Select(c => c == 'W' ? M(1, 5, 1) : c == 'L' ? M(1, 1, 5) : M(1, 2, 2)).ToList();
        var (n, last) = MatchHighlights.LongestWinStreak(records);
        Assert.Equal(length, n);
        Assert.Same(lastIndex < 0 ? null : records[lastIndex], last);
    }

    [Fact]
    public void BestYear_CountsWinsPerYear_AndTakesTheNewerYearOnATie()
    {
        var records = new[] { M(1, 5, 1), M(1, 5, 1), M(1, 1, 5), M(2, 5, 1), M(3, 5, 1), M(3, 5, 1), M(4, 1, 5) };
        Assert.Equal((2028, 2), MatchHighlights.BestYear(records, r => 2025 + r.Year));
        Assert.Equal((0, 0), MatchHighlights.BestYear(new[] { M(4, 1, 5) }, r => r.Year));
        Assert.Equal((0, 0), MatchHighlights.BestYear(Array.Empty<MatchRecord>(), r => r.Year));
    }
}
