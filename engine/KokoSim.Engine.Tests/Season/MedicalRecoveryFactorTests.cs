using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Game;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>医務室の全治倍率が全段階・全経路（週次／試合中）に効く（issue #2485）。</summary>
public sealed class MedicalRecoveryFactorTests
{
    private static readonly double F = 0.9 * 0.9 * 0.9;

    private static int WeeksToHeal(DevelopingPlayer p, InjuryCoefficients c)
    {
        var weeks = 0;
        while (p.Injury != InjurySeverity.None)
        {
            InjuryModel.WeeklyRecover(p, c, InjuryCatalog.Default);
            weeks++;
            Assert.InRange(weeks, 0, 100);
        }
        return weeks;
    }

    private static DevelopingPlayer Severe(InjuryCoefficients c)
    {
        var p = new DevelopingPlayer { Id = 1, Name = "x" };
        InjuryModel.Apply(p, new InjuryDiagnosis(InjuryType.None, InjurySite.Knee, InjurySeverity.Severe,
            InjuryModel.RecoveryWeeks(InjurySeverity.Severe, c, 1.0)));
        return p;
    }

    [Fact]
    public void Weekly_AllStagesShortened()
    {
        var none = new InjuryCoefficients();
        var med = none with { MedicalRecoveryFactor = F };
        Assert.Equal(14, WeeksToHeal(Severe(none), none));
        // 重度6＋中度3＋軽度1＝10週。
        Assert.Equal(10, WeeksToHeal(Severe(med), med));
        Assert.Equal(10, InjuryModel.WeeksToFullRecovery(Severe(med), med));
    }

    [Fact]
    public void Match_Injury_UsesFactorAndMatchesActualRecovery()
    {
        var med = new InjuryCoefficients { MedicalRecoveryFactor = F };
        var dp = new DevelopingPlayer { Id = 7, Name = "受傷者" };
        var draw = new InjuryDraw(InjuryType.None, InjurySite.Knee, InjurySeverity.Severe, 1.0);
        var detail = new GameResult
        {
            AwayName = "A", HomeName = "H", AwayRuns = 0, HomeRuns = 0,
            InningsPlayed = 9, TotalPitches = 0, PitcherChanges = 0,
            Injuries = new[] { new MatchInjuryEvent(5, true, InjuryScene.HitByPitch, "A", "受傷者", 7, 3, draw, IsAway: true) },
        };
        var o = MatchInjuryLedger.Apply(detail, true, new[] { dp }, new Xoshiro256Random(1), med);
        Assert.Equal(10, Assert.Single(o).WeeksRemaining);
        Assert.Equal(10, WeeksToHeal(dp, med));
    }
}
