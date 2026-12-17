using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Field;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// 練習試合で掴む（issue #2354・設計書03 §5.5）。好打・好投（大舞台と同じ目安）の出場者に小さな確率で起き、
/// 活躍の分野の能力2つが少し伸びる。精神力と調子は動かさない（大舞台の化けと分ける）。
/// </summary>
public sealed class PracticeGraspTests
{
    private static DevelopingPlayer Fielder(int id)
    {
        var p = new DevelopingPlayer { Id = id };
        PitcherRoleResolver.SeedAptitudeForRole(p, false);
        foreach (var k in AbilityKinds.All) { p.SetLevel(k, 40); p.SetCap(k, 99); }
        return p;
    }

    private static DevelopingPlayer Pitcher(int id)
    {
        var p = new DevelopingPlayer { Id = id };
        PitcherRoleResolver.SeedAptitudeForRole(p, true);
        foreach (var k in AbilityKinds.All) { p.SetLevel(k, 40); p.SetCap(k, 99); }
        return p;
    }

    private static GameResult Game(BattingLine[] batting, PitchingLine[] pitching) => new()
    {
        AwayName = "相手", HomeName = "自校", AwayRuns = 1, HomeRuns = 5,
        InningsPlayed = 9, TotalPitches = 250, PitcherChanges = 0,
        HomeBatting = batting, HomePitching = pitching,
    };

    private static GameResult HeroGame() => Game(
        new[]
        {
            new BattingLine(1, FieldPosition.CenterField, "英雄", 5, 5, 3, 1, 0, 0, 2, 0, 0, SourceId: 1),
            new BattingLine(2, FieldPosition.LeftField, "静か", 4, 4, 1, 0, 0, 0, 0, 0, 1, SourceId: 2),
        },
        new[] { new PitchingLine("エース", 27, 30, 4, 1, 8, 1, 110, SourceId: 3) });

    [Fact]
    public void OnlyStandoutLines_GrowTwoAbilitiesOfTheirDomain_WithoutMentalOrCondition()
    {
        var c = new GrowthEventCoefficients();
        var hero = Fielder(1); var quiet = Fielder(2); var ace = Pitcher(3);
        var mentalBefore = hero.Mental;
        var conditionBefore = hero.ConditionValue;

        var notices = GrowthEventModel.PracticeGrasp(HeroGame(), managerIsAway: false, new[] { hero, quiet, ace },
            prob: 1.0, new Xoshiro256Random(4), c);

        Assert.Equal(2, notices.Count);
        Assert.DoesNotContain(notices, n => n.Player == quiet);
        Assert.All(notices, n => Assert.Equal(GrowthEventType.PracticeGrasp, n.Type));
        var bat = notices.Single(n => n.Player == hero);
        Assert.Equal(GrowthDomain.Batting, bat.Domain);
        Assert.Equal(2, bat.Gains.Count);
        Assert.All(bat.Gains, g => Assert.Equal(c.PracticeGraspGain, g.Amount));
        Assert.Equal(GrowthDomain.Pitching, notices.Single(n => n.Player == ace).Domain);
        Assert.Equal(mentalBefore, hero.Mental);
        Assert.Equal(conditionBefore, hero.ConditionValue);
        Assert.Equal(0, bat.MentalGain);
    }

    [Fact]
    public void GainIsSmallerThanBigStage()
    {
        var c = new GrowthEventCoefficients();
        Assert.True(c.PracticeGraspGain < c.BigStageGain);
        Assert.True(c.PracticeGraspProb < c.BigStageProb(TournamentKind.Summer));
    }

    [Fact]
    public void ZeroProbability_NeverFires()
    {
        var c = new GrowthEventCoefficients();
        Assert.Empty(GrowthEventModel.PracticeGrasp(HeroGame(), false, new[] { Fielder(1), Fielder(2), Pitcher(3) },
            prob: 0.0, new Xoshiro256Random(1), c));
    }

    [Fact]
    public void Probability_RisesWithOpponentTier_AndNeverExceedsOne()
    {
        var c = new GrowthEventCoefficients();
        const double self = 55;   // D
        double P(double opp) => GrowthEventModel.PracticeGraspProb(self, opp, c);

        Assert.True(P(35) < P(45) && P(45) < P(55) && P(55) < P(65) && P(65) < P(75));
        Assert.Equal(c.PracticeGraspProb, P(55), 12);
        Assert.Equal(c.PracticeGraspProb * c.BigStageOppUpper2, P(95), 12);
        Assert.True(GrowthEventModel.PracticeGraspProb(self, 95, c with { PracticeGraspProb = 0.9 }) <= 1.0);
    }

    [Fact]
    public void SameSeed_SameResult()
    {
        var c = new GrowthEventCoefficients();
        int[] Run()
        {
            var hero = Fielder(1); var ace = Pitcher(3);
            GrowthEventModel.PracticeGrasp(HeroGame(), false, new[] { hero, Fielder(2), ace }, 0.5, new Xoshiro256Random(77), c);
            return AbilityKinds.All.Select(hero.Level).Concat(AbilityKinds.All.Select(ace.Level)).ToArray();
        }
        Assert.Equal(Run(), Run());
    }
}
