using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Nation.Tournaments;
using KokoSim.Engine.Players;
using Xunit;

namespace KokoSim.Engine.Tests.Nation;

/// <summary>
/// 引き分け再試合は初戦の翌日の扱い（設計書05 §1.3・issue #2989）。台帳へ記録する日は初戦の日のまま、引く側だけが1日ずれる。
/// </summary>
public sealed class TieReplayLedgerDayTests
{
    private static Player MakePitcher() => new()
    {
        Position = FieldPosition.Pitcher,
        UniformNumber = 1,
        Pitching = PitcherAttributes.LeagueAverage,
    };

    [Fact]
    public void LedgerDay_FirstGameIsMatchDay_ReplayIsNextDay()
    {
        var ledger = new TournamentPitchLedger();
        Assert.Equal(5, new TournamentMatchContext(2, 5, ledger).LedgerDay);
        Assert.Equal(6, new TournamentMatchContext(2, 5, ledger, TieReplay: 1).LedgerDay);
        Assert.Equal(6, new TournamentMatchContext(2, 5, ledger, TieReplay: 2).LedgerDay);
    }

    [Fact]
    public void Replay_SeesFirstGamePitches_AsPriorWeekCarryOverAndRest()
    {
        var ledger = new TournamentPitchLedger();
        var ace = MakePitcher();
        var key = PitcherLedgerKey.ForOpponent(7, 1);
        ledger.Record(key, 120, matchDay: 5);   // 初戦（延長15回）で120球
        System.Func<Player, PitcherLedgerKey> keyOf = _ => key;
        var coeff = new PitchRecoveryCoefficients();
        var roster = new[] { ace };

        var first = new TournamentMatchContext(2, 5, ledger);
        var replay = new TournamentMatchContext(2, 5, ledger, TieReplay: 1);

        // 持ち越し：初戦の時点では0、再試合では120
        var firstCarry = PriorWeekPitchLookup.ForMatch(first, 7, roster, keyOf, roster, keyOf).Away;
        Assert.Empty(firstCarry);
        var replayCarry = PriorWeekPitchLookup.ForMatch(replay, 7, roster, keyOf, roster, keyOf).Away;
        Assert.Equal(120, replayCarry[ace]);

        // 目安球数：再試合は初戦より下がる
        var firstRec = PitchRecoveryLookup.ForMatch(first, coeff, roster, keyOf, roster, keyOf).Away;
        var replayRec = PitchRecoveryLookup.ForMatch(replay, coeff, roster, keyOf, roster, keyOf).Away;
        Assert.True(replayRec[ace] < firstRec[ace]);
    }
}
