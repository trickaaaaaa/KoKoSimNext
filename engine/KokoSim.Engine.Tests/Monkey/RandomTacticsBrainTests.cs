using KokoSim.Engine.Core;
using KokoSim.Engine.Debugging;
using KokoSim.Engine.Match.Game;
using Xunit;

namespace KokoSim.Engine.Tests.Monkey;

/// <summary>乱数采配（設計書26 §4）。合法な手だけで試合が最後まで終わり、不変条件を守り、同じシードは同じ結果になる。</summary>
public sealed class RandomTacticsBrainTests
{
    private static (GameResult Result, RandomTacticsBrain Away, RandomTacticsBrain Home) Play(
        ulong seed, double activity, double illegalRate, RandomMoves moves = RandomMoves.All)
    {
        var away = new RandomTacticsBrain(activity, illegalRate, moves);
        var home = new RandomTacticsBrain(activity, illegalRate, moves);
        var r = GameEngine.Play(MonkeyTestTeams.Make("A") with { Tactics = away },
            MonkeyTestTeams.Make("H") with { Tactics = home }, new GameContext(), new Xoshiro256Random(seed));
        return (r, away, home);
    }

    [Fact]
    public void LegalMoves_GamesFinishAndKeepInvariants_AndMoveThings()
    {
        var subs = 0;
        var changes = 0;
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var (r, away, home) = Play(seed, activity: 1.0, illegalRate: 0.0);
            Assert.Empty(MatchInvariants.Check(r, new GameContext()));
            Assert.Equal(0, away.IllegalMovesIssued + home.IllegalMovesIssued);
            subs += r.AwaySubstitutions + r.HomeSubstitutions;
            changes += r.PitchingChangeLog.Count;
        }
        Assert.True(subs > 20, $"代打・代走・守備固めがほとんど起きていない（{subs}）＝采配が効いていない");
        Assert.True(changes > 5, $"継投がほとんど起きていない（{changes}）");
    }

    [Fact]
    public void SameSeed_SameGame()
    {
        Assert.Equal(MatchInvariants.Canonical(Play(5, 0.7, 0.0).Result), MatchInvariants.Canonical(Play(5, 0.7, 0.0).Result));
        Assert.Equal(MatchInvariants.Canonical(Play(5, 0.7, 0.3).Result), MatchInvariants.Canonical(Play(5, 0.7, 0.3).Result));
    }

    [Fact]
    public void IllegalMode_IssuesIllegalMoves_AndGamesStillFinish()
    {
        var issued = 0;
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var (r, away, home) = Play(seed, activity: 1.0, illegalRate: 0.5);
            issued += away.IllegalMovesIssued + home.IllegalMovesIssued;
            Assert.True(r.InningsPlayed >= 1);
        }
        Assert.True(issued > 20, $"不正な手がほとんど出ていない（{issued}）");
    }

    [Fact]
    public void DisabledMoves_AreNeverIssued()
    {
        // 継投だけを残す＝代打・代走・守備固めは0。
        for (ulong seed = 1; seed <= 15; seed++)
        {
            var (r, _, _) = Play(seed, 1.0, 0.0, RandomMoves.PitchingChange);
            Assert.DoesNotContain(r.SubstitutionLog.SelectMany(e => e.Entries),
                en => en.Kind is SubstitutionEntryKind.PinchHit or SubstitutionEntryKind.PinchRun or SubstitutionEntryKind.DefensiveSub);
        }
    }
}
