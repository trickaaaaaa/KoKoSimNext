using System.Collections.Generic;
using System.Linq;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Nation;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>練習試合のBチームを初めて開いたときのスタメン（issue #3662）。</summary>
public sealed class PracticeBTeamLineupTests
{
    private static readonly TeamStrengthCoefficients Coeff = new();

    private static List<DevelopingPlayer> Roster(int total, int benchIn)
    {
        var list = new List<DevelopingPlayer>();
        for (var i = 1; i <= total; i++)
        {
            var p = new DevelopingPlayer { Id = i, Name = $"部員{i}", Grade = 1 + i % 3, UniformNumber = i <= benchIn ? i : 0 };
            var pitcher = i % 5 == 0;
            PitcherRoleResolver.SeedAptitudeForRole(p, pitcher);
            // 5人に1人は投手の力、ほかは打つ力が高い。番号が大きいほど少し上手い（同じ力で並ばないように）。
            foreach (var k in new[] { AbilityKind.Velocity, AbilityKind.Control, AbilityKind.Stamina }) p.SetLevel(k, (pitcher ? 60 : 20) + i % 7);
            foreach (var k in new[] { AbilityKind.Contact, AbilityKind.Power }) p.SetLevel(k, (pitcher ? 20 : 50) + i % 7);
            list.Add(p);
        }
        return list;
    }

    private static List<DevelopingPlayer> Players(LineupMemory m, List<DevelopingPlayer> roster)
        => m.PlayerIds.Select(id => roster.Single(p => p.Id == id)).ToList();

    [Fact]
    public void EnoughUnregisteredPlayers_FillAllNineSlots()
    {
        var roster = Roster(total: 40, benchIn: 20);
        var m = PracticeBTeamLineup.Seed(roster, Coeff)!;

        Assert.True(m.IsWellFormed);
        Assert.Equal(9, m.PlayerIds.Distinct().Count());
        Assert.True(DefenseAssignment.CoversAllPositions(m.Positions, -1));
        Assert.All(Players(m, roster), p => Assert.Equal(0, p.UniformNumber));
        // 投げる力のある部員が投げ、ほかの8人は打つ力のある部員。
        for (var i = 0; i < 9; i++)
            Assert.Equal(m.Positions[i] == FieldPosition.Pitcher, m.PlayerIds[i] % 5 == 0);
    }

    [Fact]
    public void TooFewUnregisteredPlayers_AreAllUsed_AndTheRestComeFromTheBench()
    {
        var roster = Roster(total: 24, benchIn: 20);
        var m = PracticeBTeamLineup.Seed(roster, Coeff)!;

        Assert.Equal(4, Players(m, roster).Count(p => p.UniformNumber == 0));
        Assert.True(DefenseAssignment.CoversAllPositions(m.Positions, -1));
    }

    [Fact]
    public void InjuredPlayers_AreLeftOut_WhileHealthyOnesRemain()
    {
        var roster = Roster(total: 40, benchIn: 20);
        foreach (var p in roster.Where(p => p.Id > 24)) p.Injury = InjurySeverity.Minor;
        var m = PracticeBTeamLineup.Seed(roster, Coeff)!;
        Assert.All(Players(m, roster), p => Assert.Equal(InjurySeverity.None, p.Injury));
    }

    [Fact]
    public void FewerThanNineMembers_HasNoLineup()
        => Assert.Null(PracticeBTeamLineup.Seed(Roster(total: 8, benchIn: 8), Coeff));

    // 初期案も、覚えていたスタメンと同じ口（LineupRestorer）から画面へ入る。
    [Fact]
    public void Seed_RestoresAsIs_WhenEveryMemberIsEligible()
    {
        var roster = Roster(total: 40, benchIn: 20);
        var m = PracticeBTeamLineup.Seed(roster, Coeff)!;
        var all = Enumerable.Range(0, roster.Count).ToList();
        var r = LineupRestorer.Restore(m, roster, _ => true, all, all);
        Assert.True(r.Restored);
        Assert.Equal(m.PlayerIds, r.RosterIndices.Select(i => roster[i].Id));
        Assert.Equal(m.Positions, r.Positions);
    }
}
