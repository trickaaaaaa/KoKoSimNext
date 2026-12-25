using KokoSim.Engine.Season;
using Xunit;

namespace KokoSim.Engine.Tests.Season;

/// <summary>
/// 素振り・シート打撃（新設・設計書03 §3.1・issue #2067）。主効果は、素振り＝スイングスピード（#2044）、
/// シート打撃＝積極性など（#2046）の隠し能力に入る（見える能力には入らない）。
/// </summary>
public sealed class SwingAndScrimmagePracticeTests
{
    private const int Ref = 300;

    private static DevelopingPlayer NewPlayer()
    {
        var p = new DevelopingPlayer();
        PitcherRoleResolver.SeedAptitudeForRole(p, false);
        foreach (var k in AbilityKinds.All)
        {
            p.SetLevel(k, 30);
            p.SetCap(k, 99);
        }
        return p;
    }

    [Fact]
    public void SwingPractice_GrowsContactSlightly_ButNotPower()
    {
        var p = NewPlayer();
        var c = new TrainingCoefficients();
        var stages = new GrowthStageTable();
        var alloc = new[] { new MenuAllocation(TrainingMenu.SwingPractice, Ref) };
        for (var i = 0; i < 24; i++)
            DevelopmentModel.TrainWeekPlan(p, alloc, Ref, 0, 1.0, stages, c);

        Assert.True(p.Exp(AbilityKind.Contact) > 0.0 || p.Level(AbilityKind.Contact) > 30,
            "素振りの副効果（ミート）が伸びていない");
        Assert.Equal(0, p.Level(AbilityKind.Power) - 30);
        Assert.Equal(0.0, p.Exp(AbilityKind.Power));
    }

    [Fact]
    public void SwingPractice_IsInBattingField()
        => Assert.Equal(TrainingField.Batting, TrainingFields.Of(TrainingMenu.SwingPractice));

    [Fact]
    public void ScrimmageBatting_IsInBattingField()
        => Assert.Equal(TrainingField.Batting, TrainingFields.Of(TrainingMenu.ScrimmageBatting));

    [Fact]
    public void ScrimmageBatting_HasNoVisibleAbilityEffect()
    {
        // シート打撃の経験は隠し能力（積極性(#2046)など・MatchGrowthModel.ApplyBattingExperience）に入る。
        // 見える能力の主効果・副効果は持たない。
        var eff = TrainingMenus.Effects(TrainingMenu.ScrimmageBatting);
        Assert.Null(eff.Main);
        Assert.Empty(eff.Subs);
    }

    [Fact]
    public void ScrimmageBatting_DoesNotCrash_AndGrowsNoCoreAbility()
    {
        var p = NewPlayer();
        var c = new TrainingCoefficients();
        var stages = new GrowthStageTable();
        var alloc = new[] { new MenuAllocation(TrainingMenu.ScrimmageBatting, Ref) };
        for (var i = 0; i < 12; i++)
            DevelopmentModel.TrainWeekPlan(p, alloc, Ref, 0, 1.0, stages, c);

        foreach (var k in AbilityKinds.All)
        {
            Assert.Equal(30, p.Level(k));
            Assert.Equal(0.0, p.Exp(k));
        }
    }

    [Fact]
    public void ScrimmageBatting_ExperienceIsThirtyPercentOfAPracticeGame()
    {
        // 基準の週をまるごとシート打撃に充てた週＝練習試合1試合の出場の3割（2026-12-05 オーナー決定）。時間に比例。
        var c = new TrainingCoefficients();
        Assert.Equal(0.3, c.ScrimmageBattingPracticeWeight);
        Assert.Equal(0.3, MatchGrowthModel.ScrimmageBattingAppearances(Ref, Ref, c), 12);
        Assert.Equal(0.15, MatchGrowthModel.ScrimmageBattingAppearances(Ref / 2, Ref, c), 12);
        Assert.Equal(0.0, MatchGrowthModel.ScrimmageBattingAppearances(0, Ref, c));
        Assert.Equal(0.0, MatchGrowthModel.ScrimmageBattingAppearances(Ref, 0, c));
    }

    [Fact]
    public void ScrimmageBatting_DoesNotGrowMatchOnlyAbilities()
    {
        // 精神力・走塁判断・捕手リードは「試合に出たこと」で伸びる能力（設計書02 §5.3a・Q8）。シート打撃では伸ばさない。
        var p = NewPlayer();
        p.Mental = 30;
        p.Lead = 30;
        var c = new TrainingCoefficients();
        var stages = new GrowthStageTable();
        var alloc = new[] { new MenuAllocation(TrainingMenu.ScrimmageBatting, Ref) };
        for (var i = 0; i < 12; i++)
            DevelopmentModel.TrainWeekPlan(p, alloc, Ref, 0, 1.0, stages, c);

        Assert.Equal(30, p.Mental);
        Assert.Equal(0.0, p.MentalExp);
        Assert.Equal(30, p.Lead);
        Assert.Equal(0.0, p.LeadExp);
        Assert.Equal(0.0, p.Exp(AbilityKind.Baserunning));
    }

    [Fact]
    public void BothNewMenus_AreExcludedFromAutoPresets()
    {
        // お任せ練習には入れない（弾道専用メニュー #1166 と同じ扱い・2026-12-05 オーナー決定）。
        foreach (TrainingPreset preset in System.Enum.GetValues(typeof(TrainingPreset)))
        {
            if (preset == TrainingPreset.Custom) continue;
            var grown = TrainingPresets.AbilitiesGrownBy(preset);
            // AbilitiesGrownBy は能力を見るだけなので、メニューそのものがプリセット表に無いことを
            // Resolve の配分から確かめる（新メニューへ分が割り当たらない）。
            var resolved = TrainingPresets.Resolve(new TrainingPlan { Preset = preset }, 300);
            Assert.DoesNotContain(resolved, a => a.Menu == TrainingMenu.SwingPractice);
            Assert.DoesNotContain(resolved, a => a.Menu == TrainingMenu.ScrimmageBatting);
        }
    }
}
