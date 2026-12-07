using System.Linq;
using KokoSim.Engine.Core;
using KokoSim.Engine.Match.Batting;
using KokoSim.Engine.Match.Pitching;
using KokoSim.Engine.Players;
using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Match.Batting;

/// <summary>
/// スイングスピード（打者の隠し能力・issue #2044・2026-12-07 オーナー決定）。効き先A＝満初速のパワーの項に倍率・
/// 効き先B＝速い球だけコンタクトの質を上げる（差し込まれない・遅い球は変えない）。素振りの主効果で伸び、上限は生成の打ち切りの上側。
/// </summary>
public sealed class SwingSpeedTests
{
    private static readonly BattingCoefficients C = new();

    private static BatterAttributes Batter(int swingSpeed, double power = 50)
        => BatterAttributes.LeagueAverage with
        {
            Power = power,
            Hidden = HiddenTraits.Empty.With(HiddenTraitCatalog.SwingSpeed.Id, swingSpeed),
        };

    [Fact]
    public void Average_ChangesNothing()
    {
        var avg = Batter(AbilityScale.AverageDisplay);
        Assert.Equal(0.0, SwingSpeed.EffectLv(avg, C.AbilityEffect));
        Assert.Equal(0.0, SwingSpeed.EffectLv(BatterAttributes.LeagueAverage, C.AbilityEffect));   // 持っていない打者
        Assert.Equal(1.0, SwingSpeed.ExitMultiplier(0.0, C));
        Assert.Equal(0.0, SwingSpeed.FastBallQualityShift(0.0, 150, C));
        foreach (var power in new[] { 30.0, 55.0, 60.0, 85.0 })
            Assert.Equal(ContactModel.MaxExitVelocityKmh(power, C), ContactModel.MaxExitVelocityKmh(power, C, 1.0));
    }

    [Fact]
    public void ExitMultiplier_ScalesThePowerTerm_NotTheIntercept_NorTheKink()
    {
        const double m = 1.1;
        // パワーの項だけが m 倍（切片は動かない）。
        foreach (var power in new[] { 40.0, 60.0, 80.0 })
        {
            var basePart = ContactModel.MaxExitVelocityKmh(power, C) - C.ExitVeloInterceptKmh;
            Assert.Equal(C.ExitVeloInterceptKmh + m * basePart, ContactModel.MaxExitVelocityKmh(power, C, m), 9);
        }
        // 強打者ほど効く（境目を超えた上乗せも m 倍）。
        var weak = ContactModel.MaxExitVelocityKmh(40, C, m) - ContactModel.MaxExitVelocityKmh(40, C);
        var strong = ContactModel.MaxExitVelocityKmh(80, C, m) - ContactModel.MaxExitVelocityKmh(80, C);
        Assert.True(strong > weak);
        // 境目は動かない: 境目より下では上乗せが0のまま（倍率を掛けても直線）。
        var below = ContactModel.MaxExitVelocityKmh(C.ExitVeloPowerBonusThreshold - 1, C, m) - C.ExitVeloInterceptKmh;
        Assert.Equal(m * (C.ExitVeloPowerBonusThreshold - 1) * C.ExitVeloPerPower, below, 9);
    }

    [Fact]
    public void FasterSwing_RaisesTheExitCeiling_AndCutsLateTimingOnFastBallsOnly()
    {
        var fast = SwingSpeed.EffectLv(Batter(76), C.AbilityEffect);
        var slow = SwingSpeed.EffectLv(Batter(24), C.AbilityEffect);
        Assert.True(fast > 0 && slow < 0);
        Assert.True(SwingSpeed.ExitMultiplier(fast, C) > 1.0);
        Assert.True(SwingSpeed.ExitMultiplier(slow, C) < 1.0);
        Assert.True(SwingSpeed.FastBallQualityShift(fast, 145, C) > 0.0);
        Assert.True(SwingSpeed.FastBallQualityShift(slow, 145, C) < 0.0);
        Assert.True(SwingSpeed.FastBallQualityShift(fast, 150, C) > SwingSpeed.FastBallQualityShift(fast, 135, C));   // 速いほど効く
    }

    [Fact]
    public void FastBallQuality_SlowBallsAndTimingAreUntouched()
    {
        var quick = SwingSpeed.EffectLv(Batter(76), C.AbilityEffect);
        Assert.Equal(0.0, SwingSpeed.FastBallQualityShift(quick, C.SwingSpeedFastRefKmh, C));   // 基準ちょうど
        Assert.Equal(0.0, SwingSpeed.FastBallQualityShift(quick, 100, C));                      // 遅い球は #2047 と分ける

        // タイミングのズレ（打球方向）は変えない（当初案の効き先は使わない）。
        var features = default(PitchTrajectoryFeatures);
        var plan = new PitchPlan { Type = PitchType.Fastball, AimX = 0, AimY = 0.8, VelocityKmh = 145, Stuff = 50 };
        Assert.Equal(ContactModel.TimingOffsetMean(Batter(50), plan, features, C), ContactModel.TimingOffsetMean(Batter(76), plan, features, C));
    }

    /// <summary>極端な値の検査は、練習で届く上限（90）で止める＝実際には届かない表示99で当てない。</summary>
    [Fact]
    public void ExtremeHigh_IsTheTrainingMax()
    {
        var a = AbilityCatalog.Get(HiddenTraitCatalog.SwingSpeed.Id);
        Assert.Equal(AbilityScale.Phys(new TrainingCoefficients().HiddenSwingSpeedMaxLv), a.ExtremeHigh);
        Assert.Equal(AbilityCatalog.ExtremeLowLevel, a.ExtremeLow);
    }

    [Fact]
    public void FastballHitter_IsGone()
        => Assert.DoesNotContain("FastballHitter", System.Enum.GetNames(typeof(Skill)));

    [Fact]
    public void Generation_GivesEveryPlayerASwingSpeed_WithinTheClip()
    {
        var roster = ProspectGenerator.Intake(1, new RosterCoefficients(), new Xoshiro256Random(2044)).ToList();
        var clip = new RosterCoefficients().BatterSwingSpeedClipLv;
        var values = roster.Select(p =>
        {
            Assert.True(p.Hidden.Has(HiddenTraitCatalog.SwingSpeed.Id));
            return p.Hidden.Get(HiddenTraitCatalog.SwingSpeed);
        }).ToList();
        Assert.All(values, v => Assert.InRange(v, AbilityScale.AverageDisplay - clip, AbilityScale.AverageDisplay + clip));
        Assert.Contains(values, v => v != AbilityScale.AverageDisplay);
    }

    // ── 育ち方（素振りの主効果） ──

    private const int Ref = 300;

    private static DevelopingPlayer Fielder(int swingSpeed)
    {
        var p = new DevelopingPlayer { Name = "野手" };
        foreach (var k in AbilityKinds.All)
        {
            p.SetLevel(k, 50);
            p.SetCap(k, 99);
        }
        p.Hidden = p.Hidden.With(HiddenTraitCatalog.SwingSpeed.Id, swingSpeed);
        return p;
    }

    private static void Train(DevelopingPlayer p, TrainingMenu menu, int weeks)
    {
        var c = new TrainingCoefficients();
        var stages = new GrowthStageTable();
        var alloc = new[] { new MenuAllocation(menu, Ref) };
        for (var i = 0; i < weeks; i++)
            DevelopmentModel.TrainWeekPlan(p, alloc, Ref, 0, 1.0, stages, c);
    }

    [Fact]
    public void SwingPractice_GrowsSwingSpeed_OtherMenusDoNot()
    {
        var p = Fielder(50);
        var contact = p.Level(AbilityKind.Contact);
        Train(p, TrainingMenu.SwingPractice, 24);
        Assert.True(p.Hidden.Get(HiddenTraitCatalog.SwingSpeed) > 50, "素振りでスイングスピードが伸びていない");
        Assert.True(p.Level(AbilityKind.Contact) > contact, "副効果のミートが伸びていない");

        var q = Fielder(50);
        Train(q, TrainingMenu.PowerHitting, 24);
        Assert.Equal(50.0, q.Hidden.Get(HiddenTraitCatalog.SwingSpeed));
    }

    [Fact]
    public void SwingPractice_StopsAtTheMax()
    {
        var c = new TrainingCoefficients();
        var p = Fielder((int)c.HiddenSwingSpeedMaxLv - 1);
        Train(p, TrainingMenu.SwingPractice, 300);
        Assert.Equal(c.HiddenSwingSpeedMaxLv, p.Hidden.Get(HiddenTraitCatalog.SwingSpeed));
    }
}
