using KokoSim.Engine.Match.AtBat;
using KokoSim.Engine.Match.Game;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Game;

public sealed class LiveWinProbabilityTests
{
    private static double P(int away, int home, int inning, bool isTop, int outs = 0,
        bool b1 = false, bool b2 = false, bool b3 = false, double prior = 0.5)
        => LiveWinProbability.HomeWinProbability(away, home, inning, isTop, outs, b1, b2, b3, homePrior: prior);

    [Fact]
    public void GameStart_EqualsThePriorExactly()
    {
        Assert.Equal(0.5, P(0, 0, 1, true), 6);
        Assert.Equal(0.8, P(0, 0, 1, true, prior: 0.8), 6);
        Assert.Equal(0.3, P(0, 0, 1, true, prior: 0.3), 6);
    }

    [Fact]
    public void LateLead_IsDecisive_AndEarlyLead_IsNot()
    {
        Assert.True(P(0, 3, 8, false) > 0.9);
        var early = P(0, 3, 1, false);
        Assert.InRange(early, 0.6, 0.85);
    }

    [Fact]
    public void LastChanceDown_ByThreeWithTwoOutAndNobodyOn_IsAlmostLost()
        => Assert.True(P(3, 0, 9, false, outs: 2) < 0.02);

    [Fact]
    public void MoreHomeRuns_RaiseTheProbability()
    {
        Assert.True(P(2, 3, 6, true) > P(2, 2, 6, true));
        Assert.True(P(2, 2, 6, true) > P(2, 1, 6, true));
    }

    [Fact]
    public void RunnersHelpTheBattingSide_AndOutsHurtIt()
    {
        Assert.True(P(2, 2, 9, false, outs: 1, b2: true, b3: true) > P(2, 2, 9, false, outs: 1));
        Assert.True(P(2, 2, 9, true, outs: 1, b2: true, b3: true) < P(2, 2, 9, true, outs: 1));
        Assert.True(P(2, 2, 9, false, outs: 0) > P(2, 2, 9, false, outs: 2));
    }

    [Fact]
    public void ExtraInnings_StayInsideTheOpenInterval()
    {
        var p = P(4, 4, 11, true);
        Assert.InRange(p, 0.05, 0.95);
        Assert.True(P(4, 5, 11, false) > p);
    }

    [Fact]
    public void SameInputs_GiveTheSameAnswer()
        => Assert.Equal(P(1, 2, 5, false, 1, true), P(1, 2, 5, false, 1, true));

    [Fact]
    public void FromLastPlay_EmptyLog_IsGameStart()
        => Assert.Equal(0.5, LiveWinProbability.HomeWinProbability(null, 0, 0), 6);

    [Fact]
    public void FromLastPlay_ThirdOutOfTheTop_MovesToTheBottomOfTheSameInning()
    {
        var last = new PlayLogEntry(6, true, "打者", PlateAppearanceResult.InPlayOut, 0, OutsBefore: 2, OutsThisPa: 1);
        Assert.Equal(P(1, 3, 6, false), LiveWinProbability.HomeWinProbability(last, 1, 3), 9);
    }

    [Fact]
    public void FromLastPlay_ThirdOutOfTheBottom_MovesToTheTopOfTheNextInning()
    {
        var last = new PlayLogEntry(6, false, "打者", PlateAppearanceResult.Strikeout, 0, OutsBefore: 2, OutsThisPa: 1);
        Assert.Equal(P(1, 3, 7, true), LiveWinProbability.HomeWinProbability(last, 1, 3), 9);
    }

    [Fact]
    public void FromLastPlay_MidInning_KeepsOutsAndRunners()
    {
        var last = new PlayLogEntry(5, false, "打者", PlateAppearanceResult.Single, 0,
            OutsBefore: 1, BaseFirstAfter: true, BaseThirdAfter: true);
        Assert.Equal(P(2, 2, 5, false, 1, b1: true, b3: true), LiveWinProbability.HomeWinProbability(last, 2, 2), 9);
    }

    // #3009: 盗塁死で攻撃が終わると PlayLog が増えない。止まっている窓の場面（次の半回の頭）から出せること。
    [Fact]
    public void FromWindow_UsesTheWindowSituation_NotTheStaleLastPlay()
    {
        // 9回裏・同点・2死一塁の打席が残っているログ（盗塁死で終わった半回の前の最後の打席）
        var stale = new PlayLogEntry(9, false, "打者", PlateAppearanceResult.Walk, 0,
            OutsBefore: 2, BaseFirstAfter: true);
        var staleP = LiveWinProbability.HomeWinProbability(stale, 3, 3);
        // 窓＝10回表の頭（無死・走者なし）
        var window = new KokoSim.Engine.Match.Timeline.Playback.LiveAtBat
        {
            Inning = 10, IsTop = true, AwayScore = 3, HomeScore = 3, Outs = 0, BatterName = "打者", PitcherName = "投手",
        };
        var windowP = LiveWinProbability.HomeWinProbabilityAtWindow(window, 3, 3);
        Assert.Equal(P(3, 3, 10, true), windowP, 9);
        Assert.True(staleP > windowP + 0.05);
        // タイブレーク回の頭は無死一・二塁
        var tb = window with { BaseFirst = true, BaseSecond = true };
        Assert.Equal(LiveWinProbability.HomeWinProbability(3, 3, 10, true, 0, true, true, false, tieBreakStartInning: 10),
            LiveWinProbability.HomeWinProbabilityAtWindow(tb, 3, 3, tieBreakStartInning: 10), 9);
    }
}
